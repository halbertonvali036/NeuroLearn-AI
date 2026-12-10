using NeuroLearn.Domain;
using Xunit;

namespace NeuroLearn.Tests;

public sealed class LearningTests
{
    [Fact]
    public void ScoreIsDerivedFromCorrectAnswers() => Assert.Equal(67, LearningEngine.Score([true, false, true]));

    [Fact]
    public void MissingEvidenceIsNotAWeaknessAndFirstEvidenceIsWeighted()
    {
        var empty = new MasteryValue(0, 0);
        Assert.Equal("notAssessed", empty.State);
        Assert.Equal(empty, LearningEngine.Update(empty, [], AssessmentMode.Diagnostic));
        var first = LearningEngine.Update(empty, [new(true, Difficulty.Intro), new(false, Difficulty.Challenge)], AssessmentMode.Diagnostic);
        Assert.Equal(39.02, first.Score);
        Assert.Equal(2, first.Count);
        Assert.Equal("needsPractice", first.State);
        var updated = LearningEngine.Update(first, [new(true, Difficulty.Standard)], AssessmentMode.Practice);
        Assert.Equal(66.46, updated.Score);
        Assert.Equal("developing", updated.State);
        Assert.Equal("moderate", updated.Confidence);
    }

    [Fact]
    public void AdaptiveTargetRequiresTwoConsistentAnswers()
    {
        Assert.Equal(Difficulty.Standard, LearningEngine.Adjust(Difficulty.Standard, [new(true, Difficulty.Standard)]));
        Assert.Equal(Difficulty.Challenge, LearningEngine.Adjust(Difficulty.Standard, [new(true, Difficulty.Standard), new(true, Difficulty.Standard)]));
        Assert.Equal(Difficulty.Intro, LearningEngine.Adjust(Difficulty.Standard, [new(false, Difficulty.Standard), new(false, Difficulty.Standard)]));
        Assert.Equal(Difficulty.Standard, LearningEngine.Adjust(Difficulty.Standard, [new(true, Difficulty.Standard), new(false, Difficulty.Standard)]));
    }

    [Fact]
    public void SelectionFavorsPrerequisitesAndDoesNotRepeatQuestions()
    {
        var parent = Guid.NewGuid();
        var child = Guid.NewGuid();
        var graph = new Dictionary<Guid, Guid[]> { [child] = [parent] };
        var first = new Question { Difficulty = Difficulty.Intro, ConceptId = parent };
        var second = new Question { Difficulty = Difficulty.Standard, ConceptId = child };
        var bank = new[] { first, second };
        Assert.Equal(first.Id, LearningEngine.Next(bank, Difficulty.Standard, [], graph, new Dictionary<Guid, MasteryValue>())?.Id);
        Assert.Equal(second.Id, LearningEngine.Next(bank, Difficulty.Standard,
            [new() { QuestionId = first.Id, ConceptId = parent }], graph, new Dictionary<Guid, MasteryValue>())?.Id);
    }

    [Fact]
    public void PathPrioritizesPrerequisitesAndRejectsCycles()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        Assert.Equal([first, second], LearningEngine.Path([second], new Dictionary<Guid, Guid[]> { [second] = [first] }));
        Assert.Throws<ArgumentException>(() => LearningEngine.Path([first], new Dictionary<Guid, Guid[]> { [first] = [second], [second] = [first] }));
        Assert.Throws<ArgumentException>(() => LearningEngine.Path([first], new Dictionary<Guid, Guid[]> { [first] = [first] }));
    }

    [Fact]
    public void PlanRespectsOverlapsAndBreakBudget()
    {
        var date = new DateOnly(2026, 12, 14);
        var candidates = Enumerable.Range(0, 3).Select(i => new StudyCandidate(Guid.NewGuid(), $"Concept {i}", 35, null)).ToArray();
        var fixedTask = new StudyTask { Date = date, Minutes = 20, StartMinute = 16 * 60, Locked = true };
        var plan = StudyEngine.Generate(date, 1, 75, candidates, [fixedTask], new Dictionary<DayOfWeek, StudyWindow[]>());
        Assert.Equal([TaskKind.Study, TaskKind.Break, TaskKind.Study], plan.Slots.Select(x => x.Kind));
        Assert.Equal(980, plan.Slots[0].Start);
        Assert.Equal(75, plan.Slots.Sum(x => x.Minutes) + fixedTask.Minutes);
        Assert.Single(plan.Warnings);
    }

    [Fact]
    public void SpacedRepetitionIsDeterministicAndAgainIsDueInTenMinutes()
    {
        var now = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        var again = StudyEngine.Rate(8, 2.5, 5, ReviewRating.Again, now);
        Assert.Equal(0, again.Repetitions);
        Assert.Equal(now.AddMinutes(10), again.NextReview);
        Assert.Equal(20, StudyEngine.Rate(8, 2.5, 5, ReviewRating.Good, now).IntervalDays);
    }

    [Fact]
    public void FocusOnlyAcceptsValidTransitionsAndDoesNotCountPausedTime()
    {
        var now = DateTimeOffset.UtcNow;
        var focus = new FocusSession { PlannedMinutes = 1, CreatedAt = now, RunningSince = now };
        Assert.False(StudyEngine.Transition(focus, FocusStatus.Completed, now.AddSeconds(10)));
        Assert.True(StudyEngine.Transition(focus, FocusStatus.Paused, now.AddSeconds(30)));
        Assert.True(StudyEngine.Transition(focus, FocusStatus.Running, now.AddMinutes(20)));
        Assert.True(StudyEngine.Transition(focus, FocusStatus.Completed, now.AddMinutes(20).AddSeconds(30)));
        Assert.Equal(60, focus.ActiveSeconds);
        Assert.False(StudyEngine.Transition(focus, FocusStatus.Completed, now.AddHours(1)));
    }
}
