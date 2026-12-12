using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;
using NeuroLearn.Domain;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("NeuroLearn.Tests")]

namespace NeuroLearn.Infrastructure;

public record DocumentDto(Guid Id, Guid SubjectId, string Name, string ContentType, long Size, DocumentStatus Status,
    string? ErrorCode, DateTimeOffset UpdatedAt);

public sealed class Documents(LearningDb db, CurriculumService curriculum, IPrivateFiles files, TimeProvider clock)
{
    public const int MaxBytes = 5 * 1024 * 1024;

    public async Task<DocumentDto> Upload(Guid owner, Guid subject, string rawName, long length, Stream stream, CancellationToken ct)
    {
        if (length is < 1 or > MaxBytes || !stream.CanSeek) throw RequestProblem.Invalid("Upload one nonempty PDF or UTF-8 text file up to 5 MB.");
        var name = Path.GetFileName(rawName.Replace('\\', '/')).Trim();
        if (name.Length is < 1 or > 120 || name.Any(char.IsControl)) throw RequestProblem.Invalid("Use a file name of at most 120 characters.");
        var extension = Path.GetExtension(name).ToLowerInvariant();
        var type = extension switch { ".pdf" => "application/pdf", ".txt" => "text/plain", _ => throw RequestProblem.Invalid("Only PDF and UTF-8 text files are accepted.") };
        await CheckType(stream, type, ct);
        stream.Position = 0;
        await using var transaction = await db.LockOwner(owner, ct);
        await curriculum.RequireSubject(owner, subject, ct);
        if (await db.Documents.CountAsync(d => d.OwnerId == owner, ct) >= 40 ||
            (await db.Documents.Where(d => d.OwnerId == owner).SumAsync(d => d.Size, ct)) + length > 50L * 1024 * 1024)
            throw RequestProblem.Conflict("Private storage limit reached. Delete unused documents first.");
        var key = Guid.NewGuid();
        var row = new LearningDocument { OwnerId = owner, SubjectId = subject, Name = name, StorageKey = key.ToString("N"),
            ContentType = type, Size = length, Status = DocumentStatus.Uploaded, UpdatedAt = clock.GetUtcNow() };
        await files.StoreAsync(key, stream, ct);
        try
        {
            db.Documents.Add(row);
            await db.SaveChangesAsync(ct);
            db.Jobs.Add(new DocumentJob { DocumentId = row.Id });
            row.Status = DocumentStatus.Pending;
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            files.Delete(key);
            throw;
        }
        await transaction.CommitAsync(ct);
        return ToDto(row);
    }

    public async Task<Page<DocumentDto>> List(Guid owner, Guid? subject, int offset, int limit, CancellationToken ct)
    {
        if (subject.HasValue) await curriculum.RequireSubject(owner, subject.Value, ct, true);
        var query = db.Documents.AsNoTracking().Where(d => d.OwnerId == owner && (!subject.HasValue || d.SubjectId == subject));
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(d => d.CreatedAt).ThenBy(d => d.Id).Skip(offset).Take(limit)
            .Select(d => new DocumentDto(d.Id, d.SubjectId, d.Name, d.ContentType, d.Size, d.Status, d.ErrorCode, d.UpdatedAt)).ToArrayAsync(ct);
        return new(items, offset, limit, total);
    }

    public async Task<DocumentDto> Get(Guid owner, Guid id, CancellationToken ct) => ToDto(await Require(owner, id, ct));

    public async Task<(Stream Stream, string ContentType, string Name)> Content(Guid owner, Guid id, CancellationToken ct)
    {
        var doc = await Require(owner, id, ct);
        try { return (files.Open(Guid.Parse(doc.StorageKey)), doc.ContentType, doc.Name); }
        catch (FileNotFoundException) { throw RequestProblem.Missing(); }
    }

    public async Task<Page<ExtractedSection>> Sections(Guid owner, Guid id, int offset, int limit, CancellationToken ct)
    {
        var doc = await Require(owner, id, ct);
        if (doc.Status != DocumentStatus.Completed) throw RequestProblem.Conflict("Extracted sections are not available for this document.");
        var query = db.Sections.AsNoTracking().Where(s => s.DocumentId == id);
        return new(await query.OrderBy(s => s.Number).Skip(offset).Take(limit).Select(s => new ExtractedSection(s.Number, s.Text)).ToArrayAsync(ct),
            offset, limit, await query.CountAsync(ct));
    }

    public async Task<DocumentDto> Retry(Guid owner, Guid id, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var doc = await Require(owner, id, ct);
        if (doc.Status != DocumentStatus.Failed) throw RequestProblem.Conflict("Only a failed extraction can be retried.");
        var job = await db.Jobs.SingleAsync(j => j.DocumentId == id, ct);
        if (job.Attempts >= 6) throw RequestProblem.Conflict("Retry limit reached. Replace the document with a supported file.");
        job.ClaimedUntil = null;
        job.ClaimId = null;
        doc.Status = DocumentStatus.Pending;
        doc.ErrorCode = null;
        doc.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToDto(doc);
    }

    public async Task Delete(Guid owner, Guid id, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var doc = await Require(owner, id, ct);
        db.Documents.Remove(doc);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        files.Delete(Guid.Parse(doc.StorageKey));
    }

    public async Task<DocumentIntelligenceDto> Intelligence(Guid owner, Guid id, CancellationToken ct) => await ToIntelligenceDto(await Require(owner, id, ct), ct);

    public async Task<DocumentIntelligenceDto> IntelligenceRetry(Guid owner, Guid id, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var doc = await Require(owner, id, ct);
        if (doc.IntelligenceStatus != DocumentIntelligenceStatus.Failed) throw RequestProblem.Conflict("Only a failed analysis can be retried.");
        var job = await db.IntelligenceJobs.SingleAsync(j => j.DocumentId == id, ct);
        if (job.Attempts >= 6) throw RequestProblem.Conflict("Retry limit reached.");
        job.ClaimedUntil = null;
        job.ClaimId = null;
        doc.IntelligenceStatus = DocumentIntelligenceStatus.Pending;
        doc.IntelligenceErrorCode = null;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await ToIntelligenceDto(doc, ct);
    }

    /// <summary>
    /// Materializes student-confirmed concept suggestions into the real curriculum via <c>CurriculumService.SaveConcept</c>
    /// (which already owns topic-creation, duplicate-name rejection, and prerequisite-cycle validation — this method
    /// never duplicates that logic). Idempotent: confirming the same suggestion twice reuses the existing concept and
    /// never creates a duplicate <see cref="DocumentConcept"/> link. Processes items sequentially so a later item can
    /// reference an earlier item's newly-created concept as a prerequisite by name.
    /// </summary>
    public async Task<ConceptConfirmationResult[]> ConfirmConcepts(Guid owner, Guid id, ConfirmConceptsInput input, CancellationToken ct)
    {
        var doc = await Require(owner, id, ct);
        await curriculum.RequireWritable(owner, doc.SubjectId, ct);
        var catalog = await curriculum.Catalog(owner, doc.SubjectId, ct);
        var byTopicAndName = catalog.ToDictionary(c => (c.Topic, c.Name), c => c.Id);
        var byName = new Dictionary<string, Guid>();
        foreach (var c in catalog) byName[c.Name] = c.Id; // subject-wide name lookup for prerequisite resolution; last-topic-wins on a name collision across topics, which is an acceptable rare edge case here.

        var results = new List<ConceptConfirmationResult>();
        foreach (var item in input.Items)
        {
            var name = CurriculumService.Required(item.Name, 55);
            var topicName = CurriculumService.Required(item.TopicName, 55);
            var summary = CurriculumService.Required(item.Summary, 1200);
            var key = (topicName, name);

            var created = false;
            if (!byTopicAndName.TryGetValue(key, out var conceptId))
            {
                var prereqIds = (item.PrerequisiteNames ?? [])
                    .Select(n => n.Trim()).Where(n => n.Length > 0 && byName.ContainsKey(n))
                    .Select(n => byName[n]).Distinct().ToArray();
                try
                {
                    var saved = await curriculum.SaveConcept(owner, doc.SubjectId, null, new ConceptInput(name, topicName, summary, prereqIds), ct);
                    conceptId = saved.Id;
                    created = true;
                }
                catch (RequestProblem problem) when (problem.Status == 409)
                {
                    // Someone else confirmed the same suggestion concurrently (or this is a stale re-submit) —
                    // re-check instead of failing the whole batch over one already-resolved item.
                    var refreshed = await curriculum.Catalog(owner, doc.SubjectId, ct);
                    var match = refreshed.FirstOrDefault(c => c.Topic == topicName && c.Name == name);
                    if (match is null) { results.Add(new ConceptConfirmationResult(name, "skipped_conflict", null)); continue; }
                    conceptId = match.Id;
                }
                byTopicAndName[key] = conceptId;
                byName[name] = conceptId;
            }

            var alreadyLinked = await db.DocumentConcepts.AnyAsync(dc => dc.DocumentId == id && dc.ConceptId == conceptId, ct);
            if (!alreadyLinked)
            {
                db.DocumentConcepts.Add(new DocumentConcept { DocumentId = id, ConceptId = conceptId });
                await db.SaveChangesAsync(ct);
            }
            results.Add(new ConceptConfirmationResult(name, created ? "created" : alreadyLinked ? "already_linked" : "linked_existing", conceptId));
        }
        return results.ToArray();
    }

    private async Task<DocumentIntelligenceDto> ToIntelligenceDto(LearningDocument d, CancellationToken ct)
    {
        var chunkQuery = from chunk in db.Chunks.AsNoTracking()
            join section in db.Sections.AsNoTracking() on chunk.SectionId equals section.Id
            where section.DocumentId == d.Id
            select chunk.Embedding;
        var total = await chunkQuery.CountAsync(ct);
        var embedded = await chunkQuery.CountAsync(e => e != null, ct);
        return new(
            d.IntelligenceStatus.ToString(), d.Summary, DocumentIntelligenceJson.DeserializeStrings(d.KeywordsJson),
            DocumentIntelligenceJson.DeserializeConcepts(d.SuggestedConceptsJson), DocumentIntelligenceJson.DeserializeStrings(d.SuggestedPrerequisitesJson),
            d.IntelligenceErrorCode, embedded, total);
    }

    private async Task<LearningDocument> Require(Guid owner, Guid id, CancellationToken ct) =>
        await db.Documents.SingleOrDefaultAsync(d => d.Id == id && d.OwnerId == owner, ct) ?? throw RequestProblem.Missing();

    internal static DocumentDto ToDto(LearningDocument d) => new(d.Id, d.SubjectId, d.Name, d.ContentType, d.Size, d.Status, d.ErrorCode, d.UpdatedAt);

    private static async Task CheckType(Stream data, string type, CancellationToken ct)
    {
        if (type == "application/pdf")
        {
            var header = new byte[5];
            var length = await data.ReadAtLeastAsync(header, header.Length, false, ct);
            if (length != 5 || !header.AsSpan().SequenceEqual("%PDF-"u8)) throw RequestProblem.Invalid("The file has an invalid PDF signature.");
        }
        else
        {
            try
            {
                using var reader = new StreamReader(data, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                var buffer = new char[8192];
                int read;
                while ((read = await reader.ReadAsync(buffer.AsMemory(), ct)) > 0)
                    if (buffer.AsSpan(0, read).Contains('\0')) throw RequestProblem.Invalid("Plain text cannot contain binary data.");
            }
            catch (DecoderFallbackException) { throw RequestProblem.Invalid("Text documents must be UTF-8 encoded."); }
        }
    }
}

public sealed class UnsupportedDocument(string code) : Exception(code)
{
    public string Code { get; } = code;
}

public sealed class DocumentTextExtractor : IDocumentTextExtractor
{
    public async Task<IReadOnlyList<ExtractedSection>> ExtractAsync(Stream content, string contentType, CancellationToken ct)
    {
        const int maxText = 300_000;
        const int maxSection = 16_000;
        var sections = new List<ExtractedSection>();
        var total = 0;
        if (contentType == "text/plain")
        {
            using var reader = new StreamReader(content, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            var buffer = new char[maxSection];
            int length;
            while ((length = await reader.ReadBlockAsync(buffer.AsMemory(), ct)) > 0) Add(new string(buffer, 0, length));
        }
        else
        {
            using var document = PdfDocument.Open(content);
            if (document.NumberOfPages > 120) throw new UnsupportedDocument("page_limit");
            foreach (var page in document.GetPages())
            {
                ct.ThrowIfCancellationRequested();
                var text = ContentOrderTextExtractor.GetText(page);
                for (var start = 0; start < text.Length; start += maxSection)
                    Add(text.Substring(start, Math.Min(maxSection, text.Length - start)));
            }
        }
        if (sections.Count == 0) throw new UnsupportedDocument("no_extractable_text");
        return sections;

        void Add(string text)
        {
            total += text.Length;
            if (total > maxText) throw new UnsupportedDocument("text_limit");
            text = text.Trim().TrimStart('\uFEFF').Replace("\0", "");
            if (!string.IsNullOrWhiteSpace(text)) sections.Add(new(sections.Count + 1, text));
        }
    }
}

public sealed class DocumentWorker(IServiceScopeFactory scopes, ILogger<DocumentWorker> logger, TimeProvider clock) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await RunOne(stoppingToken)) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error) { logger.LogWarning("Document worker iteration failed ({ErrorType}).", error.GetType().Name); }
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }

    private async Task<bool> RunOne(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        var now = clock.GetUtcNow();
        var claim = Guid.NewGuid();
        Guid documentId;
        Guid owner;
        string key;
        string type;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            var jobs = await db.Jobs.FromSqlInterpolated($"""
                SELECT j.* FROM "Jobs" j JOIN "Documents" d ON d."Id" = j."DocumentId"
                WHERE d."Status" = {(int)DocumentStatus.Pending}
                    OR (d."Status" = {(int)DocumentStatus.Processing} AND j."ClaimedUntil" <= {now})
                ORDER BY j."CreatedAt" LIMIT 1 FOR UPDATE OF j SKIP LOCKED
                """).ToListAsync(ct);
            var job = jobs.SingleOrDefault();
            if (job is null) return false;
            var doc = await db.Documents.SingleAsync(d => d.Id == job.DocumentId, ct);
            if (doc.Status == DocumentStatus.Processing && job.Attempts >= 6)
            {
                doc.Status = DocumentStatus.Failed;
                doc.ErrorCode = "job_interrupted";
                doc.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return true;
            }
            doc.Status = DocumentStatus.Processing;
            doc.UpdatedAt = now;
            job.ClaimId = claim;
            job.ClaimedUntil = now.AddMinutes(3);
            job.Attempts++;
            documentId = doc.Id; owner = doc.OwnerId; key = doc.StorageKey; type = doc.ContentType;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        db.ChangeTracker.Clear();
        IReadOnlyList<ExtractedSection> sections = [];
        string? errorCode = null;
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(45));
            await using var input = scope.ServiceProvider.GetRequiredService<IPrivateFiles>().Open(Guid.Parse(key));
            sections = await scope.ServiceProvider.GetRequiredService<IDocumentTextExtractor>().ExtractAsync(input, type, deadline.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (UnsupportedDocument error) { errorCode = error.Code; }
        catch (OperationCanceledException) { errorCode = "extraction_timeout"; }
        catch (Exception error)
        {
            logger.LogWarning("Document extraction failed ({ErrorType}).", error.GetType().Name);
            errorCode = "unsupported_or_invalid";
        }
        await using var finish = await db.LockOwner(owner, ct);
        var active = await db.Jobs.SingleOrDefaultAsync(j => j.DocumentId == documentId && j.ClaimId == claim, ct);
        var row = active is null ? null : await db.Documents.SingleOrDefaultAsync(d => d.Id == documentId, ct);
        if (row is null) return true;
        row.Status = errorCode is null ? DocumentStatus.Completed : DocumentStatus.Failed;
        row.ErrorCode = errorCode;
        row.UpdatedAt = clock.GetUtcNow();
        active!.ClaimedUntil = null;
        active.ClaimId = null;
        foreach (var section in sections)
        {
            var item = new DocumentSection { DocumentId = documentId, Number = section.Number, Text = section.Text };
            db.Sections.Add(item);
            for (var i = 0; i < section.Text.Length; i += 1600)
                db.Chunks.Add(new() { SectionId = item.Id, Position = i / 1600, Text = section.Text.Substring(i, Math.Min(1600, section.Text.Length - i)) });
        }
        if (errorCode is null && await db.Preferences.AnyAsync(p => p.UserId == owner && p.Notifications, ct))
        {
            var dedup = $"document:{documentId}";
            if (!await db.Notifications.AnyAsync(n => n.OwnerId == owner && n.DeduplicationKey == dedup, ct))
                db.Notifications.Add(new() { OwnerId = owner, DeduplicationKey = dedup, Kind = "document", Title = "Your document text is ready." });
        }
        if (errorCode is null)
        {
            // Chain straight into intelligence analysis once text is ready — no separate user action needed to kick it off.
            db.IntelligenceJobs.Add(new DocumentIntelligenceJob { DocumentId = documentId });
            row.IntelligenceStatus = DocumentIntelligenceStatus.Pending;
            // Same trigger point starts embedding backfill — a separate job/worker since it's resumable across
            // many claim cycles (a document can have far more chunks than fit in one claimed batch), unlike the
            // single-shot intelligence analysis above.
            db.EmbeddingJobs.Add(new DocumentEmbeddingJob { DocumentId = documentId });
        }
        await db.SaveChangesAsync(ct);
        await finish.CommitAsync(ct);
        return true;
    }
}

internal static class DocumentIntelligenceJson
{
    public static string? SerializeStrings(IReadOnlyList<string> items) => items.Count == 0 ? null : JsonSerializer.Serialize(items);
    public static string[] DeserializeStrings(string? json) => json is null ? [] : JsonSerializer.Deserialize<string[]>(json) ?? [];
    public static string? SerializeConcepts(IReadOnlyList<DocumentConceptSuggestion> items) => items.Count == 0 ? null : JsonSerializer.Serialize(items);
    public static DocumentConceptSuggestion[] DeserializeConcepts(string? json) => json is null ? [] : JsonSerializer.Deserialize<DocumentConceptSuggestion[]>(json) ?? [];
}

/// <summary>
/// Claim-based processor for <see cref="DocumentIntelligenceJob"/>, mirroring <see cref="DocumentWorker"/>'s
/// FOR UPDATE SKIP LOCKED pattern exactly. Runs after text extraction completes; never retries when the AI
/// provider simply isn't configured (that's not a transient failure, so burning the retry budget is pointless).
/// </summary>
public sealed class DocumentIntelligenceWorker(IServiceScopeFactory scopes, ILogger<DocumentIntelligenceWorker> logger, TimeProvider clock) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await RunOne(stoppingToken)) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error) { logger.LogWarning("Document intelligence worker iteration failed ({ErrorType}).", error.GetType().Name); }
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }

    private async Task<bool> RunOne(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        var now = clock.GetUtcNow();
        var claim = Guid.NewGuid();
        Guid documentId;
        Guid owner;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            var jobs = await db.IntelligenceJobs.FromSqlInterpolated($"""
                SELECT j.* FROM "IntelligenceJobs" j JOIN "Documents" d ON d."Id" = j."DocumentId"
                WHERE d."IntelligenceStatus" = {(int)DocumentIntelligenceStatus.Pending}
                    OR (d."IntelligenceStatus" = {(int)DocumentIntelligenceStatus.Processing} AND j."ClaimedUntil" <= {now})
                ORDER BY j."CreatedAt" LIMIT 1 FOR UPDATE OF j SKIP LOCKED
                """).ToListAsync(ct);
            var job = jobs.SingleOrDefault();
            if (job is null) return false;
            var doc = await db.Documents.SingleAsync(d => d.Id == job.DocumentId, ct);
            if (doc.IntelligenceStatus == DocumentIntelligenceStatus.Processing && job.Attempts >= 6)
            {
                doc.IntelligenceStatus = DocumentIntelligenceStatus.Failed;
                doc.IntelligenceErrorCode = "job_interrupted";
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return true;
            }
            doc.IntelligenceStatus = DocumentIntelligenceStatus.Processing;
            job.ClaimId = claim;
            job.ClaimedUntil = now.AddMinutes(3);
            job.Attempts++;
            documentId = doc.Id; owner = doc.OwnerId;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        db.ChangeTracker.Clear();

        DocumentIntelligenceResult? result = null;
        string? errorCode = null;
        var unavailable = false;
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(45));
            result = await scope.ServiceProvider.GetRequiredService<IDocumentIntelligenceService>().AnalyzeAsync(owner, documentId, deadline.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (AiProviderException error) when (error.Kind == AiErrorKind.ProviderUnavailable) { unavailable = true; }
        catch (OperationCanceledException) { errorCode = "analysis_timeout"; }
        catch (Exception error)
        {
            logger.LogWarning("Document intelligence analysis failed ({ErrorType}).", error.GetType().Name);
            errorCode = "analysis_failed";
        }

        await using var finish = await db.LockOwner(owner, ct);
        var active = await db.IntelligenceJobs.SingleOrDefaultAsync(j => j.DocumentId == documentId && j.ClaimId == claim, ct);
        var row = active is null ? null : await db.Documents.SingleOrDefaultAsync(d => d.Id == documentId, ct);
        if (row is null) return true;
        if (unavailable)
        {
            // Not configured isn't transient — retrying burns the claim budget for nothing, so this is terminal immediately.
            row.IntelligenceStatus = DocumentIntelligenceStatus.Unavailable;
        }
        else
        {
            row.IntelligenceStatus = errorCode is null ? DocumentIntelligenceStatus.Completed : DocumentIntelligenceStatus.Failed;
            row.IntelligenceErrorCode = errorCode;
            if (errorCode is null && result is not null)
            {
                row.Summary = result.Summary.Length > 0 ? result.Summary : null;
                row.KeywordsJson = DocumentIntelligenceJson.SerializeStrings(result.Keywords);
                row.SuggestedConceptsJson = DocumentIntelligenceJson.SerializeConcepts(result.Concepts);
                row.SuggestedPrerequisitesJson = DocumentIntelligenceJson.SerializeStrings(result.PrerequisiteSuggestions);
            }
        }
        active!.ClaimedUntil = null;
        active.ClaimId = null;
        await db.SaveChangesAsync(ct);
        await finish.CommitAsync(ct);
        return true;
    }
}

/// <summary>
/// Claim-based embedding backfill, resumable across many claim cycles (unlike the single-shot intelligence
/// worker) since a document can have far more chunks than fit in one batch. A job is claimable exactly while its
/// document still has at least one chunk with <c>Embedding IS NULL</c> — there is no separate completion flag,
/// completion is simply "no chunks left to embed." Not configured isn't a failure: the claim is released
/// immediately without spending a retry attempt, so it starts working the moment a key is added. A batch that
/// makes zero progress (every call in it failed) counts as one attempt; a batch with at least one success resets
/// the attempt counter, since slow-but-working isn't the same as stuck. After 6 attempts with no progress the job
/// is parked (<c>ClaimedUntil</c> pushed to <see cref="DateTimeOffset.MaxValue"/>) rather than endlessly retried.
/// </summary>
public sealed class DocumentEmbeddingWorker(IServiceScopeFactory scopes, ILogger<DocumentEmbeddingWorker> logger, TimeProvider clock) : BackgroundService
{
    internal const int BatchSize = 20;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await RunOne(stoppingToken)) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error) { logger.LogWarning("Document embedding worker iteration failed ({ErrorType}).", error.GetType().Name); }
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }

    // internal (not private): exercised directly by HybridDocumentContextProviderTests to test one claim cycle
    // at a time without running the full BackgroundService loop.
    internal async Task<bool> RunOne(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        var now = clock.GetUtcNow();
        var claim = Guid.NewGuid();
        Guid documentId;
        Guid owner;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            var jobs = await db.EmbeddingJobs.FromSqlInterpolated($"""
                SELECT j.* FROM "EmbeddingJobs" j
                WHERE EXISTS (
                    SELECT 1 FROM "Chunks" c JOIN "Sections" s ON s."Id" = c."SectionId"
                    WHERE s."DocumentId" = j."DocumentId" AND c."Embedding" IS NULL
                )
                AND (j."ClaimedUntil" IS NULL OR j."ClaimedUntil" <= {now})
                ORDER BY j."CreatedAt" LIMIT 1 FOR UPDATE OF j SKIP LOCKED
                """).ToListAsync(ct);
            var job = jobs.SingleOrDefault();
            if (job is null) return false;
            var doc = await db.Documents.SingleAsync(d => d.Id == job.DocumentId, ct);
            documentId = doc.Id; owner = doc.OwnerId;
            job.ClaimId = claim;
            job.ClaimedUntil = now.AddMinutes(3);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        db.ChangeTracker.Clear();

        var orchestrator = scope.ServiceProvider.GetRequiredService<IAiOrchestrator>();
        var optionsValue = scope.ServiceProvider.GetRequiredService<IOptions<AiProviderOptions>>().Value;
        var madeProgress = false;
        var attempted = false;

        if (orchestrator.IsConfigured)
        {
            attempted = true;
            var batch = await (from chunk in db.Chunks
                join section in db.Sections on chunk.SectionId equals section.Id
                where section.DocumentId == documentId && chunk.Embedding == null
                orderby chunk.CreatedAt
                select chunk).Take(BatchSize).ToListAsync(ct);

            // Checked once per claimed batch (cached per connection string by PgvectorSupport) rather than per
            // chunk - the answer cannot change mid-batch.
            var pgvectorAvailable = await PgvectorSupport.IsAvailableAsync(db, ct);

            foreach (var chunk in batch)
            {
                try
                {
                    var vector = await orchestrator.EmbedAsync(owner, chunk.Text, ct);
                    chunk.Embedding = vector;
                    chunk.EmbeddingModel = optionsValue.EmbeddingModel ?? "gemini-embedding-001";
                    madeProgress = true;
                    // The column is a fixed vector(768) (see AddPgvectorEmbeddingColumn / GeminiProvider.EmbeddingDimensions)
                    // - defensively skip the pgvector write rather than let a width mismatch (a misconfigured
                    // provider, a future model change, anything) throw and discard the real[] write that already
                    // succeeded above. real[] has no width constraint and stays the source of truth regardless.
                    if (pgvectorAvailable && vector.Length == GeminiProvider.EmbeddingDimensions)
                    {
                        // EmbeddingVector lives outside the EF model (see the AddPgvectorEmbeddingColumn migration)
                        // so it isn't flushed by the SaveChangesAsync below - write it directly. Formatted as
                        // pgvector's plain-text input syntax ("[0.1,0.2,...]"), not a bound CLR vector type, to
                        // avoid adding a new NuGet dependency for one call site.
                        var literal = "[" + string.Join(',', vector.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture))) + "]";
                        await db.Database.ExecuteSqlInterpolatedAsync(
                            $"""UPDATE "Chunks" SET "EmbeddingVector" = {literal}::vector WHERE "Id" = {chunk.Id}""", ct);
                    }
                    else if (pgvectorAvailable)
                    {
                        logger.LogWarning("Embedding vector width {Actual} does not match the configured column width {Expected}; EmbeddingVector left unset for this chunk.",
                            vector.Length, GeminiProvider.EmbeddingDimensions);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (AiProviderException error)
                {
                    logger.LogWarning("Chunk embedding failed ({Kind}); it remains unembedded for a future attempt.", error.Kind);
                }
            }
        }

        await using var finish = await db.LockOwner(owner, ct);
        var active = await db.EmbeddingJobs.SingleOrDefaultAsync(j => j.DocumentId == documentId && j.ClaimId == claim, ct);
        if (active is null) return true;

        if (!attempted)
        {
            // Unconfigured: release immediately without spending an attempt, so this starts working the instant a
            // key is added rather than waiting out a parked retry budget.
            active.ClaimedUntil = null;
            active.ClaimId = null;
        }
        else if (madeProgress)
        {
            active.Attempts = 0;
            active.ClaimedUntil = null;
            active.ClaimId = null;
        }
        else
        {
            active.Attempts++;
            active.ClaimedUntil = active.Attempts >= 6 ? DateTimeOffset.MaxValue : null;
            active.ClaimId = null;
        }
        await db.SaveChangesAsync(ct);
        await finish.CommitAsync(ct);
        return true;
    }
}
