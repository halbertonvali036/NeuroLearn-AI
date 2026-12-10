namespace NeuroLearn.Domain;

public abstract class Record
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public abstract class OwnedRecord : Record
{
    public Guid OwnerId { get; set; }
}

public sealed class Subject : OwnedRecord
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Color { get; set; } = "violet";
    public DateTimeOffset? ArchivedAt { get; set; }
    public bool ReadOnly { get; set; }
}

public sealed class Topic : Record
{
    public Guid SubjectId { get; set; }
    public string Name { get; set; } = "";
}

public sealed class Concept : Record
{
    public Guid TopicId { get; set; }
    public string Name { get; set; } = "";
    public string Summary { get; set; } = "";
}

public sealed class Prerequisite
{
    public Guid ConceptId { get; set; }
    public Guid RequiredId { get; set; }
}

public sealed class Mastery : OwnedRecord
{
    public Guid ConceptId { get; set; }
    public double Score { get; set; }
    public int Evidence { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class MasterySample : OwnedRecord
{
    public Guid ConceptId { get; set; }
    public Guid AttemptId { get; set; }
    public double Score { get; set; }
    public int Evidence { get; set; }
}

public enum Difficulty { Intro, Standard, Challenge }
public enum AssessmentMode { Diagnostic, Practice }

public sealed class Question : Record
{
    public Guid ConceptId { get; set; }
    public string Prompt { get; set; } = "";
    public string Explanation { get; set; } = "";
    public Difficulty Difficulty { get; set; }
    public int CorrectOption { get; set; }
    public List<QuestionOption> Options { get; set; } = [];
}

public sealed class QuestionOption
{
    public Guid QuestionId { get; set; }
    public int Position { get; set; }
    public string Text { get; set; } = "";
}

public sealed class Assessment : OwnedRecord
{
    public Guid SubjectId { get; set; }
    public Guid? ConceptId { get; set; }
    public string Title { get; set; } = "";
    public AssessmentMode Mode { get; set; }
    public Difficulty Difficulty { get; set; }
    public int QuestionLimit { get; set; }
}

public sealed class Attempt : OwnedRecord
{
    public Guid? AssessmentId { get; set; }
    public Guid SubjectId { get; set; }
    public Guid? ConceptId { get; set; }
    public AssessmentMode Mode { get; set; }
    public Difficulty Difficulty { get; set; }
    public int Total { get; set; }
    public Guid? CurrentQuestionId { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public int? Score { get; set; }
    public string MasterySnapshot { get; set; } = "{}";
    public List<AssessmentAnswer> Answers { get; set; } = [];
}

public sealed class AssessmentAnswer : Record
{
    public Guid AttemptId { get; set; }
    public Guid QuestionId { get; set; }
    public Guid ConceptId { get; set; }
    public Guid SubmissionId { get; set; }
    public Guid? NextQuestionId { get; set; }
    public int Sequence { get; set; }
    public int OptionIndex { get; set; }
    public int CorrectOptionIndex { get; set; }
    public string Explanation { get; set; } = "";
    public bool Correct { get; set; }
    public Difficulty Difficulty { get; set; }
}
