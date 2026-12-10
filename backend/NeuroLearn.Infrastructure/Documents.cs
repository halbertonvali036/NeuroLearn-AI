using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NeuroLearn.Application;
using NeuroLearn.Domain;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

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
        await db.SaveChangesAsync(ct);
        await finish.CommitAsync(ct);
        return true;
    }
}
