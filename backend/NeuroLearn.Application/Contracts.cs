using System.ComponentModel.DataAnnotations;
using NeuroLearn.Domain;

namespace NeuroLearn.Application;

public sealed class RequestProblem(int status, string title, string? detail = null, string? code = null) : Exception(detail ?? title)
{
    public int Status { get; } = status;
    public string Title { get; } = title;
    /// <summary>Stable machine-readable reason, surfaced as the <c>code</c> problem-details extension so the
    /// frontend can react (for example, switch to the email-verification step) without parsing human text.</summary>
    public string? Code { get; } = code;
    public static RequestProblem Invalid(string detail) => new(400, "Invalid request", detail);
    public static RequestProblem Missing() => new(404, "Resource not found");
    public static RequestProblem Conflict(string detail) => new(409, "Operation conflicts with current state", detail);
}

public record RegisterRequest(
    [Required, EmailAddress, StringLength(254)] string Email,
    [Required, StringLength(128, MinimumLength = 12)] string Password,
    [Required, StringLength(40, MinimumLength = 2)] string Name,
    [RegularExpression("^(en|es|tr)$")] string Language = "en");
public record LoginRequest([Required, EmailAddress, StringLength(254)] string Email, [Required, StringLength(128)] string Password);
public record ForgotRequest([Required, EmailAddress, StringLength(254)] string Email);
public record ResetRequest([Required, EmailAddress, StringLength(254)] string Email, [Required, StringLength(2048)] string Token,
    [Required, StringLength(128, MinimumLength = 12)] string Password);
public record VerifyEmailRequest([Required, EmailAddress, StringLength(254)] string Email,
    [Required, RegularExpression("^[0-9]{6}$", ErrorMessage = "Enter the six-digit code.")] string Code,
    [Required, StringLength(128)] string Password);
public record GoogleSignInRequest([Required, StringLength(4096)] string Credential);
public record VerificationPendingDto(bool VerificationRequired, string Email, int ResendCooldownSeconds);
/// <summary>Public, unauthenticated feature-availability flags only - never a secret or a configuration value
/// itself. Lets the frontend adapt its auth UI (e.g. lead with Google when email delivery isn't configured)
/// without guessing or hardcoding environment assumptions.</summary>
public record AuthConfigDto(bool GoogleSignIn, bool EmailRegistration, bool PasswordRecovery);
public record ChangePasswordRequest([Required, StringLength(128)] string CurrentPassword,
    [Required, StringLength(128, MinimumLength = 12)] string NewPassword);
public record AccountDto(Guid UserId, string DisplayName, IReadOnlyList<string> Roles,
    bool HasAvatar = false, string? AvatarVersion = null, string Plan = "free");
public record TokenDto(string AccessToken, DateTimeOffset ExpiresAt, AccountDto Account);
public record ProfileDto([Required, StringLength(40, MinimumLength = 2)] string Name, [StringLength(120)] string Goal,
    string Email = "", DateTimeOffset CreatedAt = default, bool HasAvatar = false, string? AvatarVersion = null, string Plan = "free",
    [StringLength(500)] string? Biography = null, [StringLength(80)] string? EducationLevel = null);
public record PreferencesDto(
    [RegularExpression("light|dark|system")] string Theme = "light", [RegularExpression("en|es|tr")] string Language = "en",
    [Range(90, 130)] int Font = 100, bool Contrast = false, bool Motion = false, bool Spacing = false,
    bool Notifications = true, [StringLength(100)] string TimeZone = "UTC",
    bool StudyReminders = true, bool ExamReminders = true, bool PlanNotifications = true, bool Announcements = true,
    [Range(5, 180)] int PreferredStudyMinutes = 25, bool SidebarCompact = false);
public record SessionsSummaryDto(int ActiveCount);
public record ProfileSessionDto(Guid Id, bool Current, DateTimeOffset StartedAt, DateTimeOffset LastIssuedAt, DateTimeOffset ExpiresAt);

public record SubjectInput([Required, StringLength(45)] string Name, [StringLength(180)] string Description = "",
    [RegularExpression("violet|blue|rose|amber")] string Color = "violet");
public record SubjectDto(Guid Id, string Name, string Description, string Color, bool Archived);
public record TopicInput([Required, StringLength(55)] string Name);
public record ConceptInput([Required, StringLength(55)] string Name, [Required, StringLength(55)] string Topic,
    [Required, StringLength(1200)] string Summary, [MaxLength(24)] Guid[]? Prerequisites);
public record ConceptDto(Guid Id, Guid SubjectId, string Topic, string Name, string Summary,
    Guid[] Prerequisites, double? Mastery, string MasteryState, int EvidenceCount, string Confidence, bool PrerequisitesMet, string RecommendedAction);
public record LearningRecommendation(Guid ConceptId, Guid SubjectId, string Name, string Action, string Reason, double? Mastery);
public record Page<T>(IReadOnlyList<T> Items, int Offset, int Limit, int Total);

public record DocumentIntelligenceDto(string Status, string? Summary, IReadOnlyList<string> Keywords,
    IReadOnlyList<DocumentConceptSuggestion> Concepts, IReadOnlyList<string> PrerequisiteSuggestions, string? ErrorCode,
    int ChunksEmbedded, int ChunksTotal);
public record ConceptConfirmation([Required, StringLength(55)] string Name, [Required, StringLength(1200)] string Summary,
    [Required, StringLength(55)] string TopicName, string[]? PrerequisiteNames);
public record ConfirmConceptsInput([Required, MinLength(1), MaxLength(50)] ConceptConfirmation[] Items);
public record ConceptConfirmationResult(string Name, string Status, Guid? ConceptId);

public record QuestionInput(
    Guid ConceptId, Difficulty Difficulty, [Required, StringLength(500)] string Prompt,
    [MinLength(2), MaxLength(6)] string[] Options, [Range(0, 5)] int CorrectOption,
    [Required, StringLength(1200)] string Explanation, QuestionSourceReference? SourceReference = null);
/// <summary>
/// Only ever attached to a <see cref="PublicQuestion"/>'s answer after submission, never on the question itself -
/// surfacing it earlier would leak which questions are document-grounded before the student answers. ChunkId must
/// resolve to a chunk the question's generator actually retrieved; see <c>AssessmentService.AddQuestion</c> and
/// <c>QuizGenerationService</c> for the two places that enforce this, neither of which trusts a caller-supplied one blindly.
/// </summary>
public record QuestionSourceReference(Guid DocumentId, Guid ChunkId, [Required, StringLength(300)] string Quote);
public record QuizGenerationInput(Guid ConceptId, Difficulty Difficulty, Guid? DocumentId, [Range(1, 20)] int Count = 5);
public record QuizGenerationResultDto(PublicQuestion[] Created, int Generated, int Skipped);
public record FlashcardGenerationInput(Guid? ConceptId, Guid? DocumentId, [Range(1, 20)] int Count = 5);
public record GeneratedFlashcardDto(string Front, string Back, Guid? ConceptId, string? SourceReference);
public record FlashcardConfirmInput([Required, MinLength(1), MaxLength(20)] FlashcardConfirmItem[] Items);
public record FlashcardConfirmItem([Required, StringLength(180)] string Front, [Required, StringLength(350)] string Back,
    Guid? ConceptId, [StringLength(300)] string? SourceReference);
public record AssessmentInput(Guid SubjectId, Guid? ConceptId, [Required, StringLength(80)] string Title,
    AssessmentMode Mode, Difficulty Difficulty, [Range(1, 20)] int QuestionLimit = 5);
public record StartRequest(Guid SubjectId, Guid? ConceptId, Difficulty Difficulty, AssessmentMode Mode, Guid? AssessmentId = null);
public record PublicQuestion(Guid Id, Guid ConceptId, Guid SubjectId, Difficulty Difficulty, string Prompt, string[] Options);
public record StartResult(Guid SessionId, PublicQuestion Question, int Total);
public record AnswerRequest(Guid QuestionId, [Range(0, 5)] int OptionIndex, Guid SubmissionId);
public record AnswerDto(Guid QuestionId, Guid ConceptId, bool Correct);
public record ConceptPerformanceDto(Guid ConceptId, int Correct, int Total, int Score, double? Mastery);
public record AttemptDto(Guid Id, Guid SubjectId, AssessmentMode Mode, AnswerDto[] Answers, int Score,
    Dictionary<Guid, double> Mastery, DateTimeOffset At, ConceptPerformanceDto[] Performance);
public record AnswerResult(bool Correct, int CorrectOptionIndex, string Explanation, QuestionSourceReference? SourceReference,
    PublicQuestion? Next, AttemptDto? Result);

public record TaskInput(Guid? ConceptId, [Required, StringLength(90)] string Title, DateOnly Date, [Range(0, 1439)] int? StartMinute,
    [Range(0, 120)] int Minutes, TaskKind Kind, Priority Priority, bool Locked = false);
public record TaskDto(Guid Id, string Title, DateOnly Date, int Minutes, string Priority, bool Done, Guid? ConceptId,
    TaskKind Kind, bool Generated, bool Locked, int? StartMinute, string? Reason);
public record PlanRequest(DateOnly StartDate, [Range(1, 7)] int Days, [Range(15, 120)] int AvailableMinutesPerDay, bool Regenerate = false);
public record PlanResult(TaskDto[] Tasks, string[] Warnings, string TimeZone);
public record CompletionInput(bool Done);
public record AvailabilitySlot(DayOfWeek Day, [Range(0, 1439)] int FromMinute, [Range(1, 1440)] int UntilMinute);
public record StudyEntryDto(Guid Id, string Title, int Minutes, DateTimeOffset At, Guid? SubjectId, string Kind, string? Energy = null);

public sealed record EmailMessage(string To, string Subject, string Html, string Text);

/// <summary>
/// Transport for transactional email (verification codes and password-reset links). Implementations are
/// configured from the environment; when nothing is configured <see cref="IsConfigured"/> is false and
/// callers return an explicit 503 instead of silently dropping the message.
/// </summary>
public interface IEmailSender
{
    bool IsConfigured { get; }
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

public sealed record GoogleIdentity(string Subject, string Email, string? Name, bool EmailVerified, bool EmailAuthoritative);


public interface IGoogleIdentityValidator
{
    bool IsConfigured { get; }
    Task<GoogleIdentity> ValidateAsync(string credential, CancellationToken cancellationToken);
}

public interface IPrivateFiles
{
    Task StoreAsync(Guid key, Stream data, CancellationToken cancellationToken);
    Task<Stream> OpenAsync(Guid key, CancellationToken cancellationToken);
    Task DeleteAsync(Guid key, CancellationToken cancellationToken);
}

public record ExtractedSection(int Number, string Text);
public interface IDocumentTextExtractor
{
    Task<IReadOnlyList<ExtractedSection>> ExtractAsync(Stream content, string contentType, CancellationToken cancellationToken);
}
