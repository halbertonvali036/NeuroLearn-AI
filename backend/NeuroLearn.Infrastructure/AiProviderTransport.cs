using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuroLearn.Application;

namespace NeuroLearn.Infrastructure;

internal static class AiFreeModels
{
    // Groq and Gemini also require free-tier accounts: their APIs do not expose a per-call price cap.
    internal static bool Allowed(string provider, string model, bool embedding) => provider switch
    {
        "groq" => !embedding && model is AiOrchestrator.GroqDefaultModel or "openai/gpt-oss-20b"
            or "llama-3.1-8b-instant" or "llama-3.3-70b-versatile",
        "openrouter" => !embedding && (model == "openrouter/free" ||
            model.Length is > 5 and <= 160 && model.EndsWith(":free", StringComparison.Ordinal)
            && model[..^5].All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '_' or '.')),
        "gemini" => embedding ? model == "gemini-embedding-001"
            : model is AiOrchestrator.GeminiDefaultModel or "gemini-2.5-flash-lite",
        _ => false
    };

    internal static void Require(string provider, string model, bool embedding = false)
    {
        if (!Allowed(provider, model, embedding))
            throw new AiProviderException(AiErrorKind.InvalidRequest, "Model is not eligible for free inference.");
    }
}

internal static class AiProviderTransport
{
    private static CancellationTokenSource Deadline(AiSettings settings, CancellationToken caller)
    {
        caller.ThrowIfCancellationRequested();
        var source = CancellationTokenSource.CreateLinkedTokenSource(caller);
        source.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(settings.TimeoutSeconds, 1, 120)));
        return source;
    }

    private static async Task<T> Read<T>(Func<Task<T>> action, CancellationToken caller)
    {
        try { return await action(); }
        catch (OperationCanceledException) when (!caller.IsCancellationRequested)
        {
            throw new AiProviderException(AiErrorKind.Timeout, "AI provider timed out.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException)
        {
            caller.ThrowIfCancellationRequested();
            throw InvalidResponse();
        }
    }

    private static async Task<HttpResponseMessage> Send(HttpClient http, HttpRequestMessage request,
        CancellationToken deadline, CancellationToken caller)
    {
        var response = await Read(() => http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline), caller);
        if (response.IsSuccessStatusCode) return response;
        var status = (int)response.StatusCode;
        response.Dispose();
        caller.ThrowIfCancellationRequested();
        throw Failure(status);
    }

    private static AiProviderException Failure(int status) => new(status switch
    {
        401 or 403 => AiErrorKind.Unauthorized,
        408 or 504 => AiErrorKind.Timeout,
        429 => AiErrorKind.RateLimited,
        >= 400 and < 500 => AiErrorKind.InvalidRequest,
        _ => AiErrorKind.ProviderUnavailable
    }, $"AI provider returned status {status}.");

    private static AiProviderException InvalidResponse() =>
        new(AiErrorKind.ProviderUnavailable, "Incomplete or invalid AI response.");

    internal static int? Tokens(JsonNode? usage, string name) =>
        usage is JsonObject obj && obj[name] is JsonValue value && value.TryGetValue<int>(out var n) && n >= 0 ? n : null;

    private static string? Text(JsonNode? node, string name) =>
        node is JsonObject obj && obj[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static JsonObject Validate(JsonNode? json)
    {
        if (json is not JsonObject obj) throw InvalidResponse();
        if (obj["error"] is JsonObject error && error["code"] is JsonValue code && code.TryGetValue<int>(out var status))
            throw Failure(status);
        if (obj["error"] is not null) throw InvalidResponse();
        return obj;
    }

    internal static async Task<JsonObject> Json(HttpClient http, HttpRequestMessage request, AiSettings settings,
        CancellationToken caller)
    {
        using var deadline = Deadline(settings, caller);
        using var response = await Send(http, request, deadline.Token, caller);
        using var stream = await Read(() => response.Content.ReadAsStreamAsync(deadline.Token), caller);
        return Validate(await Read(() => JsonNode.ParseAsync(stream, cancellationToken: deadline.Token), caller));
    }

    internal static async IAsyncEnumerable<AiStreamChunk> Stream(HttpClient http, HttpRequestMessage request,
        AiSettings settings, bool gemini, [EnumeratorCancellation] CancellationToken caller)
    {
        using var deadline = Deadline(settings, caller);
        using var response = await Send(http, request, deadline.Token, caller);
        using var stream = await Read(() => response.Content.ReadAsStreamAsync(deadline.Token), caller);
        using var reader = new StreamReader(stream);
        var content = false;
        var finished = false;
        int? input = null, output = null;
        while (await Read(() => reader.ReadLineAsync(deadline.Token).AsTask(), caller) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var payload = line[5..].Trim();
            if (!gemini && payload == "[DONE]") { finished = true; break; }
            JsonObject json;
            try { json = Validate(JsonNode.Parse(payload)); }
            catch (JsonException) { throw InvalidResponse(); }
            var choices = json[gemini ? "candidates" : "choices"] as JsonArray;
            var choice = choices is { Count: > 0 } ? choices[0] as JsonObject : null;
            if (choice?["error"] is not null) throw InvalidResponse();
            var usage = gemini ? json["usageMetadata"] : json["usage"] ?? (json["x_groq"] as JsonObject)?["usage"];
            input = Tokens(usage, gemini ? "promptTokenCount" : "prompt_tokens") ?? input;
            output = Tokens(usage, gemini ? "candidatesTokenCount" : "completion_tokens") ?? output;
            var delta = gemini ? GeminiText(choice) : Text(choice?["delta"], "content");
            var finish = Text(choice, gemini ? "finishReason" : "finish_reason");
            if (finish is "error" or "content_filter" or "SAFETY") throw InvalidResponse();
            finished |= finish is not null;
            if (!string.IsNullOrEmpty(delta))
            {
                content = true;
                yield return new(delta, false, input, output);
            }
            // OpenAI-compatible APIs may send usage *after* finish_reason.
            if (gemini && finished) break;
        }
        caller.ThrowIfCancellationRequested();
        if (!finished || !content) throw InvalidResponse();
        yield return new("", true, input, output);
    }

    internal static string GeminiText(JsonObject? candidate) =>
        (candidate?["content"] as JsonObject)?["parts"] is JsonArray parts
            ? string.Concat(parts.OfType<JsonObject>().Where(p => p["thought"] is null ||
                p["thought"] is JsonValue v && v.TryGetValue<bool>(out var thought) && !thought)
                .Select(p => Text(p, "text")))
            : "";

    internal static async Task<AiResponse> Chat(HttpClient http, HttpRequestMessage request, AiSettings settings,
        CancellationToken caller)
    {
        var json = await Json(http, request, settings, caller);
        var text = json["choices"] is JsonArray { Count: > 0 } choices
            ? Text((choices[0] as JsonObject)?["message"], "content") : null;
        if (string.IsNullOrWhiteSpace(text)) throw InvalidResponse();
        var usage = json["usage"];
        return new(text, Tokens(usage, "prompt_tokens"), Tokens(usage, "completion_tokens"));
    }
}
