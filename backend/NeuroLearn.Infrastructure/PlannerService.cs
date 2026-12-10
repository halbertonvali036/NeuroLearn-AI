using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

public sealed class PlannerService(LearningDb db, CurriculumService curriculum, TimeProvider clock)
{
    public async Task<TaskDto[]> List(Guid owner, DateOnly start, DateOnly end, CancellationToken ct)
    {
        if (end < start || end.DayNumber - start.DayNumber > 120) throw RequestProblem.Invalid("Select a date range of up to 121 days.");
        return (await db.Tasks.AsNoTracking().Where(t => t.OwnerId == owner && t.Date >= start && t.Date <= end)
            .OrderBy(t => t.Date).ThenBy(t => t.StartMinute).ThenBy(t => t.Id).Take(1000).ToListAsync(ct)).Select(ToDto).ToArray();
    }

    public async Task<TaskDto> Save(Guid owner, Guid? id, TaskInput input, CancellationToken ct)
    {
        ValidateDate(input.Date);
        if (!Enum.IsDefined(input.Kind) || !Enum.IsDefined(input.Priority) ||
            (input.Kind == TaskKind.Deadline ? input.Minutes != 0 : input.Minutes is < 1 or > 120) ||
            input.StartMinute.HasValue && input.StartMinute + input.Minutes > 1440)
            throw RequestProblem.Invalid("Invalid task type, priority or duration.");
        await using var transaction = await db.LockOwner(owner, ct);
        if (input.ConceptId is { } cid && !await curriculum.OwnedConcepts(owner).AnyAsync(c => c.Id == cid, ct))
            throw RequestProblem.Missing();
        if (input.StartMinute is { } start && input.Kind != TaskKind.Deadline && await db.Tasks.AnyAsync(t =>
            t.OwnerId == owner && t.Id != id && t.Date == input.Date && t.Kind != TaskKind.Deadline && t.StartMinute != null &&
            t.StartMinute < start + input.Minutes && t.StartMinute + t.Minutes > start, ct))
            throw RequestProblem.Conflict("The task overlaps an existing study commitment.");
        var row = id.HasValue ? await Require(owner, id.Value, ct) : new StudyTask { OwnerId = owner };
        if (!id.HasValue)
        {
            if (await db.Tasks.CountAsync(t => t.OwnerId == owner && t.Date == input.Date, ct) >= 25)
                throw RequestProblem.Conflict("Daily task limit reached.");
            db.Tasks.Add(row);
        }
        if (row.CompletedAt.HasValue) throw RequestProblem.Conflict("Undo completion before changing this task.");
        row.Title = CurriculumService.Required(input.Title, 90);
        row.ConceptId = input.ConceptId;
        row.Date = input.Date;
        row.Minutes = input.Minutes;
        row.StartMinute = input.StartMinute;
        row.Priority = input.Priority;
        row.Kind = input.Kind;
        row.Locked = input.Locked;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToDto(row);
    }

    public async Task<TaskDto> SetCompletion(Guid owner, Guid id, bool done, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var task = await Require(owner, id, ct);
        if (done != task.CompletedAt.HasValue)
        {
            var now = clock.GetUtcNow();
            task.CompletedAt = done ? now : null;
            if (task.Kind == TaskKind.Study)
            {
                if (done)
                {
                    var subject = await (from c in db.Concepts join t in db.Topics on c.TopicId equals t.Id
                        where c.Id == task.ConceptId select (Guid?)t.SubjectId).SingleOrDefaultAsync(ct);
                    db.Activity.Add(new() { OwnerId = owner, SourceId = id, Title = task.Title, Kind = "study", Minutes = task.Minutes, SubjectId = subject, CreatedAt = now });
                }
                else await db.Activity.Where(a => a.OwnerId == owner && a.SourceId == id && a.Kind == "study").ExecuteDeleteAsync(ct);
            }
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return ToDto(task);
    }

    public async Task Delete(Guid owner, Guid id, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var task = await Require(owner, id, ct);
        if (task.CompletedAt.HasValue) throw RequestProblem.Conflict("Undo completion before deleting this task.");
        db.Tasks.Remove(task);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<PlanResult> Generate(Guid owner, PlanRequest request, CancellationToken ct)
    {
        ValidateDate(request.StartDate);
        if (request.Days is < 1 or > 7 || request.AvailableMinutesPerDay is < 15 or > 120)
            throw RequestProblem.Invalid("Plan for 1–7 days and 15–120 minutes per day.");
        await using var transaction = await db.LockOwner(owner, ct);
        var timeZone = await UserTimeZone(owner, ct);
        var today = LocalDay(clock.GetUtcNow(), timeZone);
        if (request.StartDate < today) throw RequestProblem.Invalid("Generate a plan for today or a future date in your time zone.");
        var end = request.StartDate.AddDays(request.Days - 1);
        var booked = await db.Tasks.Where(t => t.OwnerId == owner && t.Date >= request.StartDate && t.Date <= end).ToListAsync(ct);
        if (request.Regenerate)
        {
            var replace = booked.Where(t => t.Generated && !t.Locked && !t.CompletedAt.HasValue).ToArray();
            db.Tasks.RemoveRange(replace);
            booked.RemoveAll(t => replace.Contains(t));
        }
        var upcoming = await db.Tasks.AsNoTracking().Where(t =>
            t.OwnerId == owner && t.Kind == TaskKind.Deadline && t.Date >= request.StartDate && t.ConceptId != null && t.CompletedAt == null)
            .OrderBy(t => t.Date).Take(1000).ToListAsync(ct);
        var deadlineByConcept = upcoming.GroupBy(t => t.ConceptId!.Value).ToDictionary(g => g.Key, g => g.Min(t => t.Date));
        var availability = (await Availability(owner, ct)).GroupBy(a => a.Day)
            .ToDictionary(g => g.Key, g => g.Select(a => new StudyWindow(a.FromMinute, a.UntilMinute)).ToArray());
        if (request.StartDate == today)
        {
            var local = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), timeZone);
            var currentMinute = local.Hour * 60 + local.Minute + 1;
            var fallback = availability.Count == 0;
            if (fallback)
                foreach (var day in Enum.GetValues<DayOfWeek>()) availability[day] = [new(960, 1260)];
            availability[today.DayOfWeek] = availability.GetValueOrDefault(today.DayOfWeek, [])
                .Where(a => a.Until > currentMinute).Select(a => new StudyWindow(Math.Max(a.From, currentMinute), a.Until)).ToArray();
            // Weekday keys can occur only once in a plan of at most seven days.
        }
        var catalog = await curriculum.Catalog(owner, null, ct);
        var weak = catalog.Where(c => c.Mastery is < 70).ToDictionary(c => c.Id);
        var path = LearningEngine.Path(weak.Keys.OrderBy(id => deadlineByConcept.GetValueOrDefault(id, DateOnly.MaxValue))
            .ThenBy(id => weak[id].Mastery).ThenBy(id => id), catalog.ToDictionary(c => c.Id, c => c.Prerequisites));
        var candidates = path.Where(weak.ContainsKey).Select(id => new StudyCandidate(id, weak[id].Name, weak[id].Mastery!.Value,
            deadlineByConcept.TryGetValue(id, out var date) ? date : null)).ToArray();
        var plan = StudyEngine.Generate(request.StartDate, request.Days, request.AvailableMinutesPerDay, candidates, booked, availability);
        var generated = plan.Slots.Select(slot => new StudyTask
        {
            OwnerId = owner, ConceptId = slot.ConceptId, Date = slot.Date, StartMinute = slot.Start, Minutes = slot.Minutes,
            Kind = slot.Kind, Priority = slot.Kind == TaskKind.Break ? Priority.Low : Priority.High, Title = slot.Title,
            Reason = slot.Reason, Generated = true
        }).ToArray();
        db.Tasks.AddRange(generated);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(generated.Select(ToDto).ToArray(), plan.Warnings.ToArray(), timeZone.Id);
    }

    public Task<AvailabilitySlot[]> Availability(Guid owner, CancellationToken ct) => db.Availability.AsNoTracking()
        .Where(a => a.OwnerId == owner).OrderBy(a => a.Day).ThenBy(a => a.FromMinute)
        .Select(a => new AvailabilitySlot(a.Day, a.FromMinute, a.UntilMinute)).ToArrayAsync(ct);

    public async Task<AvailabilitySlot[]> SaveAvailability(Guid owner, AvailabilitySlot[] input, CancellationToken ct)
    {
        if (input.Length > 28 || input.Any(a => a is null || !Enum.IsDefined(a.Day) || a.FromMinute < 0 || a.UntilMinute > 1440 || a.UntilMinute <= a.FromMinute))
            throw RequestProblem.Invalid("Use valid availability windows within the calendar day.");
        foreach (var day in input.GroupBy(a => a.Day))
        {
            var end = 0;
            foreach (var window in day.OrderBy(a => a.FromMinute))
            {
                if (window.FromMinute < end) throw RequestProblem.Invalid("Availability windows cannot overlap.");
                end = window.UntilMinute;
            }
        }
        await using var transaction = await db.LockOwner(owner, ct);
        await db.Availability.Where(a => a.OwnerId == owner).ExecuteDeleteAsync(ct);
        db.Availability.AddRange(input.Select(a => new StudyAvailability { OwnerId = owner, Day = a.Day, FromMinute = a.FromMinute, UntilMinute = a.UntilMinute }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await Availability(owner, ct);
    }

    public async Task<TimeZoneInfo> UserTimeZone(Guid owner, CancellationToken ct)
    {
        var name = await db.Preferences.AsNoTracking().Where(p => p.UserId == owner).Select(p => p.TimeZone).SingleOrDefaultAsync(ct);
        return FindTimeZone(name ?? "UTC");
    }

    public static TimeZoneInfo FindTimeZone(string name) =>
        (name == "UTC" || TimeZoneInfo.TryConvertIanaIdToWindowsId(name, out _)) && TimeZoneInfo.TryFindSystemTimeZoneById(name, out var zone)
            ? zone : throw RequestProblem.Invalid("Unknown time zone. Use an IANA identifier such as Asia/Baku.");
    public static DateOnly LocalDay(DateTimeOffset timestamp, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timestamp, zone).DateTime);

    private Task<StudyTask> Require(Guid owner, Guid id, CancellationToken ct) => RequireCore(owner, id, ct);
    private async Task<StudyTask> RequireCore(Guid owner, Guid id, CancellationToken ct) =>
        await db.Tasks.SingleOrDefaultAsync(t => t.OwnerId == owner && t.Id == id, ct) ?? throw RequestProblem.Missing();
    private static void ValidateDate(DateOnly date)
    {
        if (date.Year is < 2000 or > 2100) throw RequestProblem.Invalid("Date falls outside the supported calendar range.");
    }
    public static TaskDto ToDto(StudyTask t) => new(t.Id, t.Title, t.Date, t.Minutes, t.Priority.ToString(), t.CompletedAt.HasValue,
        t.ConceptId, t.Kind, t.Generated, t.Locked, t.StartMinute, t.Reason);
}
