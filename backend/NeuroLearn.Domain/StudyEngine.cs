namespace NeuroLearn.Domain;

public record StudyCandidate(Guid ConceptId, string Name, double Score, DateOnly? Deadline);
public record StudyWindow(int From, int Until);
public record PlanSlot(Guid? ConceptId, string Title, DateOnly Date, int Start, int Minutes, TaskKind Kind, string Reason);
public record PlanOutput(IReadOnlyList<PlanSlot> Slots, IReadOnlyList<string> Warnings);

public static class StudyEngine
{
    public static PlanOutput Generate(DateOnly start, int days, int dailyMinutes,
        IReadOnlyList<StudyCandidate> candidates, IReadOnlyList<StudyTask> commitments,
        IReadOnlyDictionary<DayOfWeek, StudyWindow[]> availability)
    {
        var result = new List<PlanSlot>();
        var warnings = new List<string>();
        var scheduled = commitments.Where(t => !t.CompletedAt.HasValue && t.Date >= start && t.ConceptId.HasValue)
            .Select(t => t.ConceptId!.Value).ToHashSet();
        var queue = new Queue<StudyCandidate>(candidates.Where(c => !scheduled.Contains(c.ConceptId)));
        for (var offset = 0; offset < days; offset++)
        {
            var date = start.AddDays(offset);
            var existing = commitments.Where(t => t.Date == date && t.Kind != TaskKind.Deadline).ToArray();
            var available = dailyMinutes - existing.Sum(t => t.Minutes);
            if (available < 0) warnings.Add($"Existing commitments exceed the budget on {date:yyyy-MM-dd}.");
            var windows = availability.Count == 0 ? [new StudyWindow(16 * 60, 21 * 60)] : availability.GetValueOrDefault(date.DayOfWeek, []);
            var fixedSlots = existing.Where(t => t.StartMinute.HasValue)
                .Select(t => new StudyWindow(t.StartMinute!.Value, t.StartMinute!.Value + t.Minutes)).ToArray();
            var blocks = 0;
            foreach (var window in windows)
            {
                var cursor = window.From;
                while (queue.TryPeek(out var candidate) && blocks < 3)
                {
                    var breakMinutes = blocks > 0 ? 5 : 0;
                    var studyMinutes = Math.Min(25, available - breakMinutes);
                    if (studyMinutes < 15 || cursor + breakMinutes + studyMinutes > window.Until) break;
                    var conflict = fixedSlots.FirstOrDefault(slot => slot.From < cursor + breakMinutes + studyMinutes && slot.Until > cursor);
                    if (conflict is not null)
                    {
                        cursor = conflict.Until;
                        continue;
                    }
                    if (breakMinutes > 0)
                    {
                        result.Add(new(null, "Take a short break", date, cursor, breakMinutes, TaskKind.Break, "Break between focused study blocks."));
                        cursor += breakMinutes;
                    }
                    var missedDeadline = candidate.Deadline is { } deadline && date > deadline;
                    if (missedDeadline) warnings.Add($"No study slot before the deadline for {candidate.Name}.");
                    result.Add(new(candidate.ConceptId, $"Practice {candidate.Name}", date, cursor, studyMinutes, TaskKind.Study,
                        $"Recent assessment evidence suggests practice would help ({Math.Round(candidate.Score)}% mastery)."));
                    queue.Dequeue();
                    cursor += studyMinutes;
                    available -= breakMinutes + studyMinutes;
                    blocks++;
                }
            }
        }
        if (queue.Count > 0) warnings.Add($"{queue.Count} recommendation(s) did not fit in the selected dates and workload.");
        return new(result, warnings);
    }

    public static CardSchedule Rate(int interval, double ease, int repetitions, ReviewRating rating, DateTimeOffset now)
    {
        return rating switch
        {
            ReviewRating.Again => new(0, Math.Max(1.3, ease - 0.2), 0, now.AddMinutes(10)),
            ReviewRating.Hard => Days(Math.Max(1, (int)Math.Ceiling(interval * 1.2)), Math.Max(1.3, ease - 0.15)),
            ReviewRating.Good => Days(interval == 0 ? 2 : (int)Math.Ceiling(interval * ease), ease),
            ReviewRating.Easy => Days(interval == 0 ? 4 : (int)Math.Ceiling(interval * (ease + 0.35)), Math.Min(3.5, ease + 0.15)),
            _ => throw new ArgumentException("Unknown review rating.")
        };
        CardSchedule Days(int days, double nextEase) => new(Math.Min(days, 365), Math.Round(nextEase, 2), repetitions + 1, now.AddDays(Math.Min(days, 365)));
    }

    public static bool Transition(FocusSession session, FocusStatus target, DateTimeOffset now)
    {
        var valid = (session.Status, target) switch
        {
            (FocusStatus.Running, FocusStatus.Paused or FocusStatus.Completed or FocusStatus.Cancelled) => true,
            (FocusStatus.Paused, FocusStatus.Running or FocusStatus.Completed or FocusStatus.Cancelled) => true,
            _ => false
        };
        if (!valid || now < session.CreatedAt || session.RunningSince > now) return false;
        var active = session.ActiveSeconds + (session.RunningSince is { } since ? (int)Math.Min(5400, (now - since).TotalSeconds) : 0);
        if (target == FocusStatus.Completed && active < session.PlannedMinutes * 60) return false;
        session.ActiveSeconds = Math.Min(active, session.PlannedMinutes * 60);
        session.Status = target;
        session.RunningSince = target == FocusStatus.Running ? now : null;
        session.FinishedAt = target is FocusStatus.Completed or FocusStatus.Cancelled ? now : null;
        return true;
    }
}

public record CardSchedule(int IntervalDays, double Ease, int Repetitions, DateTimeOffset NextReview);
