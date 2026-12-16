using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

public record DeckInput([Required, StringLength(65)] string Name);
public record CardInput([Required, StringLength(180)] string Front, [Required, StringLength(350)] string Back,
    Guid? ConceptId = null, [StringLength(300)] string? SourceReference = null);
public record ReviewInput(ReviewRating Rating, Guid SubmissionId);
public record CardDto(Guid Id, string Front, string Back, DateTimeOffset NextReview, int Interval, int Repetitions, double Ease,
    Guid? ConceptId, string? SourceReference);
public record DeckDto(Guid Id, string Name, CardDto[] Cards);
public record FocusInput([Range(1, 90)] int Minutes, [RegularExpression("Low|Steady|High")] string? Energy);
public record FocusTransition(FocusStatus Status);
public record FocusDto(Guid Id, int PlannedMinutes, int ActiveSeconds, FocusStatus Status, DateTimeOffset? RunningSince,
    DateTimeOffset At, DateTimeOffset? FinishedAt, string? Energy);
public record GoalInput([Required, StringLength(120)] string Title, [Range(5, 180)] int? DailyMinutes, bool Completed = false);

public sealed class Productivity(LearningDb db, PlannerService planner, CurriculumService curriculum, TimeProvider clock)
{
    public async Task<DeckDto[]> Decks(Guid owner, CancellationToken ct)
    {
        var decks = await db.Decks.AsNoTracking().Where(d => d.OwnerId == owner).OrderBy(d => d.Name).ThenBy(d => d.Id).Take(30).ToListAsync(ct);
        var keys = decks.Select(d => d.Id).ToArray();
        var cards = (await db.Cards.AsNoTracking().Where(c => keys.Contains(c.DeckId)).OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).ToListAsync(ct)).ToLookup(c => c.DeckId);
        return decks.Select(d => new DeckDto(d.Id, d.Name, cards[d.Id].Select(CardDtoFor).ToArray())).ToArray();
    }

    public async Task<DeckDto> SaveDeck(Guid owner, Guid? id, DeckInput input, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var deck = id.HasValue ? await RequireDeck(owner, id.Value, ct) : new Deck { OwnerId = owner };
        if (!id.HasValue)
        {
            if (await db.Decks.CountAsync(d => d.OwnerId == owner, ct) >= 30) throw RequestProblem.Conflict("Deck limit reached.");
            db.Decks.Add(deck);
        }
        deck.Name = CurriculumService.Required(input.Name, 65);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(deck.Id, deck.Name, []);
    }

    public async Task DeleteDeck(Guid owner, Guid id, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        db.Decks.Remove(await RequireDeck(owner, id, ct));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<CardDto> SaveCard(Guid owner, Guid deckId, Guid? id, CardInput input, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        await RequireDeck(owner, deckId, ct);
        if (input.ConceptId is { } conceptId && !await curriculum.OwnedConcepts(owner).AnyAsync(c => c.Id == conceptId, ct))
            throw RequestProblem.Invalid("The concept does not belong to this account.");
        var card = id.HasValue ? await RequireCard(deckId, id.Value, ct) : new Card { DeckId = deckId, NextReview = clock.GetUtcNow() };
        if (!id.HasValue)
        {
            if (await db.Cards.CountAsync(c => c.DeckId == deckId, ct) >= 150) throw RequestProblem.Conflict("Card limit reached.");
            db.Cards.Add(card);
        }
        card.Front = CurriculumService.Required(input.Front, 180);
        card.Back = CurriculumService.Required(input.Back, 350);
        card.ConceptId = input.ConceptId;
        card.SourceReference = string.IsNullOrWhiteSpace(input.SourceReference) ? null : input.SourceReference.Trim();
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return CardDtoFor(card);
    }

    public async Task DeleteCard(Guid owner, Guid deckId, Guid id, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        await RequireDeck(owner, deckId, ct);
        db.Cards.Remove(await RequireCard(deckId, id, ct));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<CardDto[]> Due(Guid owner, Guid deckId, CancellationToken ct)
    {
        await RequireDeck(owner, deckId, ct);
        var now = clock.GetUtcNow();
        return (await db.Cards.AsNoTracking().Where(c => c.DeckId == deckId && c.NextReview <= now)
            .OrderBy(c => c.NextReview).ThenBy(c => c.Id).Take(100).ToArrayAsync(ct)).Select(CardDtoFor).ToArray();
    }

    public async Task<CardDto> Review(Guid owner, Guid deck, Guid id, ReviewInput input, CancellationToken ct)
    {
        if (input.SubmissionId == Guid.Empty || !Enum.IsDefined(input.Rating)) throw RequestProblem.Invalid("Supply a review rating and submission ID.");
        await using var transaction = await db.LockOwner(owner, ct);
        await RequireDeck(owner, deck, ct);
        var card = await RequireCard(deck, id, ct);
        var existing = await db.Reviews.AsNoTracking().SingleOrDefaultAsync(r => r.OwnerId == owner && r.SubmissionId == input.SubmissionId, ct);
        if (existing is not null)
        {
            if (existing.CardId != id || existing.Rating != input.Rating) throw RequestProblem.Conflict("Submission ID is already used.");
            return new(id, card.Front, card.Back, existing.NextReview, existing.IntervalDays, existing.Repetitions, existing.Ease,
                card.ConceptId, card.SourceReference);
        }
        var time = clock.GetUtcNow();
        var now = time.AddTicks(-(time.Ticks % 10));
        if (card.NextReview > now) throw RequestProblem.Conflict("This card is not due yet.");
        var schedule = StudyEngine.Rate(card.IntervalDays, card.Ease, card.Repetitions, input.Rating, now);
        card.IntervalDays = schedule.IntervalDays; card.Repetitions = schedule.Repetitions; card.Ease = schedule.Ease;
        card.LastReview = now; card.NextReview = schedule.NextReview;
        db.Reviews.Add(new() { OwnerId = owner, CardId = id, SubmissionId = input.SubmissionId, Rating = input.Rating, IntervalDays = card.IntervalDays,
            Repetitions = card.Repetitions, Ease = card.Ease, NextReview = card.NextReview, CreatedAt = now });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return CardDtoFor(card);
    }

    public async Task<object> ReviewHistory(Guid owner, int offset, int limit, CancellationToken ct)
    {
        var query = db.Reviews.AsNoTracking().Where(r => r.OwnerId == owner);
        return new
        {
            Total = await query.CountAsync(ct),
            Items = await query.OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id).Skip(offset).Take(limit)
                .Select(r => new { r.Id, r.CardId, r.Rating, r.IntervalDays, r.NextReview, At = r.CreatedAt }).ToArrayAsync(ct),
            Offset = offset, Limit = limit
        };
    }

    public async Task<FocusDto> StartFocus(Guid owner, FocusInput input, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        if (await db.Focus.AnyAsync(f => f.OwnerId == owner && (f.Status == FocusStatus.Running || f.Status == FocusStatus.Paused), ct))
            throw RequestProblem.Conflict("Complete or cancel the active focus session first.");
        var now = clock.GetUtcNow();
        var session = new FocusSession { OwnerId = owner, CreatedAt = now, RunningSince = now, PlannedMinutes = input.Minutes, Energy = input.Energy };
        db.Focus.Add(session);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return FocusDtoFor(session);
    }

    public async Task<FocusDto> Transition(Guid owner, Guid id, FocusStatus status, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var session = await db.Focus.SingleOrDefaultAsync(f => f.Id == id && f.OwnerId == owner, ct) ?? throw RequestProblem.Missing();
        if (session.Status == status) return FocusDtoFor(session);
        var now = clock.GetUtcNow();
        if (!StudyEngine.Transition(session, status, now)) throw RequestProblem.Conflict("This focus session cannot change to that state yet.");
        if (status == FocusStatus.Completed)
            db.Activity.Add(new() { OwnerId = owner, SourceId = id, Title = "Pomodoro focus session", Kind = "focus", Minutes = session.PlannedMinutes, CreatedAt = now });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return FocusDtoFor(session);
    }

    public async Task<object> FocusHistory(Guid owner, CancellationToken ct)
    {
        var zone = await planner.UserTimeZone(owner, ct);
        var today = PlannerService.LocalDay(clock.GetUtcNow(), zone);
        var cutoff = WorkspaceService.LocalStart(today.AddDays(-6), zone);
        var todayStart = WorkspaceService.LocalStart(today, zone);
        var query = db.Focus.AsNoTracking().Where(f => f.OwnerId == owner);
        return new
        {
            Sessions = (await query.OrderByDescending(f => f.CreatedAt).Take(100).ToListAsync(ct)).Select(FocusDtoFor),
            TodayMinutes = await query.Where(f => f.Status == FocusStatus.Completed && f.FinishedAt >= todayStart).SumAsync(f => f.PlannedMinutes, ct),
            WeekMinutes = await query.Where(f => f.Status == FocusStatus.Completed && f.FinishedAt >= cutoff).SumAsync(f => f.PlannedMinutes, ct)
        };
    }

    public async Task<object> Goals(Guid owner, CancellationToken ct) =>
        await db.Goals.AsNoTracking().Where(g => g.OwnerId == owner).OrderByDescending(g => g.CreatedAt).Take(30)
            .Select(g => new { g.Id, g.Title, g.DailyMinutes, g.Completed }).ToArrayAsync(ct);

    public async Task<object> SaveGoal(Guid owner, Guid? id, GoalInput input, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var goal = id.HasValue ? await db.Goals.SingleOrDefaultAsync(g => g.OwnerId == owner && g.Id == id, ct) ?? throw RequestProblem.Missing() : new LearningGoal { OwnerId = owner };
        if (!id.HasValue)
        {
            if (await db.Goals.CountAsync(g => g.OwnerId == owner, ct) >= 30) throw RequestProblem.Conflict("Learning goal limit reached.");
            db.Goals.Add(goal);
        }
        goal.Title = CurriculumService.Required(input.Title, 120); goal.DailyMinutes = input.DailyMinutes; goal.Completed = input.Completed;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new { goal.Id, goal.Title, goal.DailyMinutes, goal.Completed };
    }

    private async Task<Deck> RequireDeck(Guid owner, Guid id, CancellationToken ct) =>
        await db.Decks.SingleOrDefaultAsync(d => d.OwnerId == owner && d.Id == id, ct) ?? throw RequestProblem.Missing();
    private async Task<Card> RequireCard(Guid deck, Guid id, CancellationToken ct) =>
        await db.Cards.SingleOrDefaultAsync(c => c.DeckId == deck && c.Id == id, ct) ?? throw RequestProblem.Missing();
    private static CardDto CardDtoFor(Card card) => new(card.Id, card.Front, card.Back, card.NextReview, card.IntervalDays, card.Repetitions, card.Ease,
        card.ConceptId, card.SourceReference);
    private static FocusDto FocusDtoFor(FocusSession f) => new(f.Id, f.PlannedMinutes, f.ActiveSeconds, f.Status, f.RunningSince, f.CreatedAt, f.FinishedAt, f.Energy);
}

public sealed class Notifications(LearningDb db, PlannerService planner, TimeProvider clock)
{
    public async Task<object> List(Guid owner, int offset, int limit, CancellationToken ct)
    {
        var enabled = await db.Preferences.AsNoTracking().AnyAsync(p => p.UserId == owner && p.Notifications, ct);
        if (enabled) await DueReminders(owner, ct);
        var query = db.Notifications.AsNoTracking().Where(n => n.OwnerId == owner);
        return new
        {
            Items = await query.OrderByDescending(n => n.CreatedAt).ThenBy(n => n.Id).Skip(offset).Take(limit)
                .Select(n => new { n.Id, n.Kind, n.Title, n.ClassroomId, n.ReadAt, At = n.CreatedAt }).ToArrayAsync(ct),
            Unread = await query.CountAsync(n => n.ReadAt == null, ct), Total = await query.CountAsync(ct), Offset = offset, Limit = limit
        };
    }

    public async Task MarkRead(Guid owner, Guid? id, CancellationToken ct)
    {
        var query = db.Notifications.Where(n => n.OwnerId == owner && (!id.HasValue || n.Id == id));
        if (id.HasValue && !await query.AnyAsync(ct)) throw RequestProblem.Missing();
        if (await query.Where(n => n.ReadAt == null).ExecuteUpdateAsync(update => update.SetProperty(n => n.ReadAt, clock.GetUtcNow()), ct) > 0)
            await db.InboxChanged(owner);
    }

    private async Task DueReminders(Guid owner, CancellationToken ct)
    {
        var today = PlannerService.LocalDay(clock.GetUtcNow(), await planner.UserTimeZone(owner, ct));
        var until = today.AddDays(2);
        await using var transaction = await db.LockOwner(owner, ct);
        var due = await db.Tasks.AsNoTracking().Where(t => t.OwnerId == owner && t.CompletedAt == null &&
                (t.Kind == TaskKind.Study && t.Date == today || t.Kind == TaskKind.Deadline && t.Date >= today && t.Date <= until))
            .OrderBy(t => t.Date).Take(50).Select(t => new { t.Id, t.Date, t.Kind, t.Title }).ToArrayAsync(ct);
        var keys = due.Select(t => $"reminder:{t.Id:N}:{t.Date:yyyy-MM-dd}").ToArray();
        var existing = await db.Notifications.Where(n => n.OwnerId == owner && keys.Contains(n.DeduplicationKey)).Select(n => n.DeduplicationKey).ToListAsync(ct);
        db.Notifications.AddRange(due.Zip(keys).Where(t => !existing.Contains(t.Second)).Select(t => new Notification
        {
            OwnerId = owner, DeduplicationKey = t.Second, Title = t.First.Title, Kind = t.First.Kind == TaskKind.Deadline ? "deadline" : "study"
        }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
