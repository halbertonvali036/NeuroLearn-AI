using System.Text;
using Microsoft.EntityFrameworkCore;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

public sealed class DevelopmentSeed(LearningDb db, TemplateService templates, Documents documents, TimeProvider clock)
{
    public async Task Apply(User student, CancellationToken ct)
    {
        const string marker = "development.seed-v1";
        if (await db.Audit.AnyAsync(a => a.OwnerId == student.Id && a.Action == marker, ct)) return;
        foreach (var template in TemplateService.Templates) await templates.Copy(student.Id, template.Key, ct);
        var programming = await db.Subjects.SingleAsync(s => s.OwnerId == student.Id && s.Name == "Computer Science", ct);
        if (!await db.Documents.AnyAsync(d => d.OwnerId == student.Id && d.Name == "Development programming notes.txt", ct))
        {
            var content = Encoding.UTF8.GetBytes("Programming notes\n\nA variable names a value. A loop repeats a body while its rule holds. A recursive operation needs a base case.");
            await using var stream = new MemoryStream(content);
            await documents.Upload(student.Id, programming.Id, "Development programming notes.txt", content.Length, stream, ct);
        }
        await using var transaction = await db.LockOwner(student.Id, ct);
        if (await db.Audit.AnyAsync(a => a.OwnerId == student.Id && a.Action == marker, ct)) return;
        var deck = new Deck { OwnerId = student.Id, Name = "Development programming review" };
        var task = new StudyTask { OwnerId = student.Id, Title = "Review fictional programming notes", Kind = TaskKind.Study,
            Date = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), Minutes = 20, Priority = Priority.Medium };
        db.Decks.Add(deck);
        db.Cards.Add(new() { DeckId = deck.Id, Front = "What stops a recursive operation?", Back = "A base case." });
        db.Tasks.Add(task);
        db.Activity.Add(new() { OwnerId = student.Id, SourceId = Guid.NewGuid(), Kind = "study", Minutes = 15,
            SubjectId = programming.Id, Title = "Fictional study activity (development seed)", CreatedAt = clock.GetUtcNow().AddDays(-1) });
        db.Audit.Add(new() { OwnerId = student.Id, Action = marker });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
