namespace NeuroLearn.Domain;

public record Evidence(bool Correct, Difficulty Difficulty);
public record MasteryValue(double Score, int Count)
{
    public string State => Count == 0 ? "notAssessed" : Score < 50 ? "needsPractice" :
        Score < 70 ? "developing" : Score < 85 ? "proficient" : "mastered";
    public string Confidence => Count < 3 ? "limited" : Count < 8 ? "moderate" : "strong";
}

public static class LearningEngine
{
    public static int Score(IEnumerable<bool> answers)
    {
        var values = answers.ToArray();
        return values.Length == 0 ? 0 : (int)Math.Round(100d * values.Count(x => x) / values.Length, MidpointRounding.AwayFromZero);
    }

    public static MasteryValue Update(MasteryValue previous, IReadOnlyCollection<Evidence> answers, AssessmentMode mode)
    {
        if (answers.Count == 0) return previous;
        static double Weight(Difficulty difficulty) => difficulty switch { Difficulty.Intro => 0.8, Difficulty.Challenge => 1.25, _ => 1 };
        var observed = 100 * answers.Sum(answer => answer.Correct ? Weight(answer.Difficulty) : 0) / answers.Sum(answer => Weight(answer.Difficulty));
        var recent = mode == AssessmentMode.Diagnostic ? 0.60 : 0.45;
        var score = previous.Count == 0 ? observed : previous.Score * (1 - recent) + observed * recent;
        return new(Math.Round(score, 2), previous.Count + answers.Count);
    }

    public static Difficulty Adjust(Difficulty initial, IReadOnlyList<Evidence> answers)
    {
        if (answers.Count < 2 || answers[^1].Correct != answers[^2].Correct) return initial;
        return (Difficulty)Math.Clamp((int)initial + (answers[^1].Correct ? 1 : -1), 0, 2);
    }

    public static bool IsBlocked(Guid conceptId, IReadOnlyDictionary<Guid, Guid[]> parents, IReadOnlyDictionary<Guid, MasteryValue> mastery) =>
        parents.GetValueOrDefault(conceptId, []).Any(id => !mastery.TryGetValue(id, out var value) || value.Count == 0 || value.Score < 70);

    public static Question? Next(
        IEnumerable<Question> bank, Difficulty target, IReadOnlyList<AssessmentAnswer> answers,
        IReadOnlyDictionary<Guid, Guid[]> parents, IReadOnlyDictionary<Guid, MasteryValue> mastery)
    {
        var used = answers.Select(a => a.QuestionId).ToHashSet();
        var counts = answers.GroupBy(a => a.ConceptId).ToDictionary(g => g.Key, g => g.Count());
        return bank.Where(q => !used.Contains(q.Id))
            .OrderBy(q => IsBlocked(q.ConceptId, parents, mastery))
            .ThenBy(q => counts.GetValueOrDefault(q.ConceptId))
            .ThenBy(q => Math.Abs((int)q.Difficulty - (int)target))
            .ThenBy(q => mastery.TryGetValue(q.ConceptId, out var value) && value.Count > 0 ? value.Score : 55d)
            .ThenBy(q => q.Id)
            .FirstOrDefault();
    }

    public static IReadOnlyList<Guid> Path(IEnumerable<Guid> concepts, IReadOnlyDictionary<Guid, Guid[]> parents)
    {
        var ordered = new List<Guid>();
        var visiting = new HashSet<Guid>();
        var visited = new HashSet<Guid>();
        void Visit(Guid id)
        {
            if (visited.Contains(id)) return;
            if (!visiting.Add(id)) throw new ArgumentException("Concept prerequisites must be acyclic.");
            foreach (var required in parents.GetValueOrDefault(id, [])) Visit(required);
            visiting.Remove(id);
            visited.Add(id);
            ordered.Add(id);
        }
        foreach (var concept in concepts) Visit(concept);
        return ordered;
    }
}
