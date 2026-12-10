using Microsoft.Extensions.Options;
using NeuroLearn.Application;

namespace NeuroLearn.Infrastructure;

public sealed class UnavailableTutor(IOptions<AiProviderOptions> options) : ITutorService
{
    public Task<AiResponse> ReplyAsync(Guid userId, Guid conversationId, AiPrompt prompt, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var title = string.IsNullOrWhiteSpace(options.Value.Provider)
            ? "AI tutor provider is not configured"
            : "The configured AI tutor adapter is unavailable";
        throw new RequestProblem(503, title, "No inference was performed and the prompt was not stored.");
    }
}
