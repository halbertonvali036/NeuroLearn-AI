using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

public record TemplateInfo(string Key, string Name, string Description, string Color);

public sealed class TemplateService(LearningDb db)
{
    public static IReadOnlyList<TemplateInfo> Templates { get; } =
    [
        new("cs", "Computer Science", "Programming foundations and algorithmic thinking", "violet"),
        new("math", "Mathematics", "Algebra and quantitative reasoning", "blue"),
        new("english", "English", "Close reading and persuasive writing", "rose"),
        new("physics", "Physics", "Forces, motion and energy", "amber")
    ];

    public async Task<SubjectDto> Copy(Guid owner, string key, CancellationToken ct)
    {
        var template = Templates.SingleOrDefault(t => t.Key == key) ?? throw RequestProblem.Missing();
        await using var transaction = await db.LockOwner(owner, ct);
        var existing = await db.Subjects.AsNoTracking().SingleOrDefaultAsync(s => s.OwnerId == owner && s.Name == template.Name, ct);
        if (existing is not null) return CurriculumService.ToDto(existing);
        if (await db.Subjects.CountAsync(s => s.OwnerId == owner, ct) >= 40)
            throw RequestProblem.Conflict("Subject limit reached.");
        var subject = new Subject { OwnerId = owner, Name = template.Name, Description = template.Description, Color = template.Color };
        var topic = new Topic { SubjectId = subject.Id, Name = key == "cs" ? "Programming basics" : "Foundations" };
        db.Subjects.Add(subject);
        db.Topics.Add(topic);
        var specs = key switch
        {
            "cs" => new[] { ("Variables", "A variable gives a value a name."), ("Loops", "A loop repeats steps until its rule ends."), ("Recursion", "A recursive operation solves a smaller version of itself and stops at a base case.") },
            "math" => [("Linear equations", "Apply the same operation to both sides to keep the equation balanced."), ("Quadratic functions", "A degree-two function graphs as a parabola.")],
            "english" => [("Thesis statements", "A thesis states a central arguable claim."), ("Textual evidence", "Specific excerpts can support a reading of a text.")],
            _ => [("Newton’s laws", "Net force is mass times acceleration."), ("Conservation of energy", "The total energy of an isolated system stays constant.")]
        };
        var concepts = specs.Select(spec => new Concept { TopicId = topic.Id, Name = spec.Item1, Summary = spec.Item2 }).ToArray();
        db.Concepts.AddRange(concepts);
        db.Prerequisites.AddRange(concepts.Skip(1).Select((concept, i) => new Prerequisite { ConceptId = concept.Id, RequiredId = concepts[i].Id }));
        switch (key)
        {
            case "cs":
                Add(0, Difficulty.Standard, "If x = 4 and you execute x = x + 2, what is x now?", ["4", "6", "2"], 1, "The old value 4 plus 2 gives 6.");
                Add(1, Difficulty.Intro, "How many iterations does a loop run over [2, 4, 6]?", ["2", "4", "3"], 2, "There is one iteration per item.");
                Add(1, Difficulty.Standard, "A counter starts at 0. While it is less than 3, add 1. What is the final value?", ["2", "3", "4"], 1, "At 3 the condition becomes false.");
                Add(1, Difficulty.Challenge, "An outer loop runs 3 times. Its inner loop runs 4 times each time. How many inner iterations occur?", ["7", "12", "16"], 1, "Three repetitions of four produce twelve iterations.");
                Add(2, Difficulty.Intro, "What makes a recursive function stop calling itself?", ["Base case", "An array", "A longer name"], 0, "The base case returns without another recursive call.");
                Add(2, Difficulty.Standard, "If f(0) = 1 and f(n) = n × f(n − 1), what is f(3)?", ["3", "9", "6"], 2, "The expansion is 3 × 2 × 1 × 1.");
                break;
            case "math":
                Add(0, Difficulty.Intro, "Solve x + 5 = 9.", ["4", "9", "14"], 0, "Subtract 5 from both sides.");
                Add(1, Difficulty.Standard, "What shape is the graph of y = x²?", ["Line", "Parabola", "Circle"], 1, "A degree-two polynomial graphs as a parabola.");
                break;
            case "english":
                Add(0, Difficulty.Intro, "Which belongs in a thesis statement?", ["Page number", "An arguable claim", "List of sources"], 1, "A thesis makes an arguable central claim.");
                Add(1, Difficulty.Standard, "What should follow a quotation in an analytical paragraph?", ["An explanation of how it supports the claim", "An unrelated quotation", "A title"], 0, "Analysis explains the connection between evidence and argument.");
                break;
            default:
                Add(0, Difficulty.Standard, "What is the acceleration of an object whose net force is zero?", ["It doubles", "It is zero", "It equals velocity"], 1, "Acceleration equals net force divided by mass.");
                Add(1, Difficulty.Intro, "As a ball falls without air resistance, potential energy becomes what?", ["Electric charge", "Mass", "Kinetic energy"], 2, "The ball speeds up, converting potential energy into kinetic energy.");
                break;
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return CurriculumService.ToDto(subject);

        void Add(int index, Difficulty difficulty, string prompt, string[] labels, int correct, string explanation)
        {
            db.Questions.Add(new Question { ConceptId = concepts[index].Id, Difficulty = difficulty, Prompt = prompt,
                CorrectOption = correct, Explanation = explanation, Options = labels.Select((label, position) => new QuestionOption { Text = label, Position = position }).ToList() });
        }
    }
}
