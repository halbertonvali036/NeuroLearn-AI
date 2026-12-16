using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NeuroLearn.Domain;
using NpgsqlTypes;

namespace NeuroLearn.Infrastructure;

public interface IInboxSignal
{
    Task Changed(Guid owner, bool signInRequired);
}

public sealed class LearningDb(DbContextOptions<LearningDb> options, IInboxSignal? inbox = null) :
    IdentityDbContext<User, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<UserProfile> Profiles => Set<UserProfile>();
    public DbSet<UserPreferences> Preferences => Set<UserPreferences>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<EmailCode> EmailCodes => Set<EmailCode>();
    public DbSet<Subject> Subjects => Set<Subject>();
    public DbSet<Topic> Topics => Set<Topic>();
    public DbSet<Concept> Concepts => Set<Concept>();
    public DbSet<Prerequisite> Prerequisites => Set<Prerequisite>();
    public DbSet<Mastery> Mastery => Set<Mastery>();
    public DbSet<MasterySample> MasteryHistory => Set<MasterySample>();
    public DbSet<Question> Questions => Set<Question>();
    public DbSet<Assessment> Assessments => Set<Assessment>();
    public DbSet<Attempt> Attempts => Set<Attempt>();
    public DbSet<AssessmentAnswer> Answers => Set<AssessmentAnswer>();
    public DbSet<StudyTask> Tasks => Set<StudyTask>();
    public DbSet<LearningActivity> Activity => Set<LearningActivity>();
    public DbSet<LearningGoal> Goals => Set<LearningGoal>();
    public DbSet<StudyAvailability> Availability => Set<StudyAvailability>();
    public DbSet<Deck> Decks => Set<Deck>();
    public DbSet<Card> Cards => Set<Card>();
    public DbSet<CardReview> Reviews => Set<CardReview>();
    public DbSet<FocusSession> Focus => Set<FocusSession>();
    public DbSet<Notification> Notifications => Set<Notification>();
    private readonly Dictionary<Guid, bool> recipients = [];

    internal void Notify(Guid owner, string kind, string title, Guid eventId, Guid? room = null)
    {
        Notifications.Add(new Notification { OwnerId = owner, Kind = kind, Title = title,
            ClassroomId = room, DeduplicationKey = $"{kind}:{eventId:N}" });
        recipients[owner] = kind == "teacherApproved" || recipients.GetValueOrDefault(owner);
    }

    internal Task InboxChanged(Guid owner, bool signInRequired = false) =>
        inbox?.Changed(owner, signInRequired) ?? Task.CompletedTask;

    internal async Task CommitInbox(IDbContextTransaction transaction, CancellationToken ct)
    {
        await SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await Task.WhenAll(recipients.Select(pair => InboxChanged(pair.Key, pair.Value)));
        recipients.Clear();
    }
    public DbSet<AuditEvent> Audit => Set<AuditEvent>();
    public DbSet<LearningDocument> Documents => Set<LearningDocument>();
    public DbSet<DocumentSection> Sections => Set<DocumentSection>();
    public DbSet<DocumentChunk> Chunks => Set<DocumentChunk>();
    public DbSet<DocumentConcept> DocumentConcepts => Set<DocumentConcept>();
    public DbSet<DocumentJob> Jobs => Set<DocumentJob>();
    public DbSet<DocumentIntelligenceJob> IntelligenceJobs => Set<DocumentIntelligenceJob>();
    public DbSet<DocumentEmbeddingJob> EmbeddingJobs => Set<DocumentEmbeddingJob>();
    public DbSet<TutorConversation> Conversations => Set<TutorConversation>();
    public DbSet<TutorMessage> Messages => Set<TutorMessage>();
    public DbSet<AiRequest> AiRequests => Set<AiRequest>();
    public DbSet<Classroom> Classrooms => Set<Classroom>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<Assignment> Assignments => Set<Assignment>();
    public DbSet<Submission> Submissions => Set<Submission>();
    public DbSet<Announcement> Announcements => Set<Announcement>();
    public DbSet<Feedback> Feedback => Set<Feedback>();
    public DbSet<PlatformSetting> PlatformSettings => Set<PlatformSetting>();
    public DbSet<AdminAuditLog> AdminAudit => Set<AdminAuditLog>();
    public DbSet<TeacherApplication> TeacherApplications => Set<TeacherApplication>();
    public DbSet<FileBlob> FileBlobs => Set<FileBlob>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public Task<IDbContextTransaction> LockOwner(Guid owner, CancellationToken ct) =>
        BeginLockedTransaction(owner.ToString(), ct);

    internal Task LockTransaction(string key, CancellationToken ct) =>
        Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);

    public async Task<IDbContextTransaction> BeginLockedTransaction(string key, CancellationToken ct)
    {
        var transaction = await Database.BeginTransactionAsync(ct);
        try
        {
            await LockTransaction(key, ct);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.Entity<IdentityRole<Guid>>().HasData(
            new IdentityRole<Guid> { Id = Guid.Parse("63bb7508-ede6-48c7-92e1-ce5663969273"), Name = "Student", NormalizedName = "STUDENT", ConcurrencyStamp = "student-v1" },
            new IdentityRole<Guid> { Id = Guid.Parse("885f3fc2-3c29-436a-9236-32162a7ea5dc"), Name = "Teacher", NormalizedName = "TEACHER", ConcurrencyStamp = "teacher-v1" },
            new IdentityRole<Guid> { Id = Guid.Parse("b5109b8f-6aa7-4ee9-86ee-d091c944d3ce"), Name = "Administrator", NormalizedName = "ADMINISTRATOR", ConcurrencyStamp = "administrator-v1" },
            new IdentityRole<Guid> { Id = Guid.Parse("0c4d7f2a-8b1e-4b6a-9f3c-2a5d7e9c1b44"), Name = "SuperAdmin", NormalizedName = "SUPERADMIN", ConcurrencyStamp = "superadmin-v1" });
        b.Entity<User>().HasIndex(u => u.NormalizedEmail).IsUnique();
        b.Entity<UserProfile>().HasKey(x => x.UserId);
        b.Entity<UserProfile>().HasOne<User>().WithOne().HasForeignKey<UserProfile>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<UserPreferences>().HasKey(x => x.UserId);
        b.Entity<UserPreferences>().HasOne<User>().WithOne().HasForeignKey<UserPreferences>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        Own<RefreshToken>(); Own<EmailCode>(); Own<Subject>(); Own<Mastery>(); Own<MasterySample>(); Own<Assessment>(); Own<Attempt>();
        Own<StudyTask>(); Own<LearningActivity>(); Own<LearningGoal>(); Own<StudyAvailability>(); Own<Deck>(); Own<CardReview>();
        Own<FocusSession>(); Own<Notification>(); Own<AuditEvent>(); Own<LearningDocument>(); Own<TutorConversation>();
        Own<AiRequest>(); Own<Classroom>(); Own<TeacherApplication>();

        b.Entity<RefreshToken>().HasIndex(x => x.Hash).IsUnique();
        b.Entity<RefreshToken>().HasIndex(x => new { x.OwnerId, x.Family, x.ExpiresAt });
        b.Entity<EmailCode>().HasIndex(x => new { x.OwnerId, x.Purpose }).IsUnique();
        b.Entity<Subject>().HasIndex(x => new { x.OwnerId, x.Name }).IsUnique();
        b.Entity<Topic>().HasOne<Subject>().WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Topic>().HasIndex(x => new { x.SubjectId, x.Name }).IsUnique();
        b.Entity<Concept>().HasOne<Topic>().WithMany().HasForeignKey(x => x.TopicId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Concept>().HasIndex(x => new { x.TopicId, x.Name }).IsUnique();
        b.Entity<Prerequisite>().HasKey(x => new { x.ConceptId, x.RequiredId });
        b.Entity<Prerequisite>().ToTable(t => t.HasCheckConstraint("CK_Prerequisite_NoSelf", "\"ConceptId\" <> \"RequiredId\""));
        b.Entity<Prerequisite>().HasOne<Concept>().WithMany().HasForeignKey(x => x.ConceptId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Prerequisite>().HasOne<Concept>().WithMany().HasForeignKey(x => x.RequiredId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Mastery>().HasOne<Concept>().WithMany().HasForeignKey(x => x.ConceptId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Mastery>().HasIndex(x => new { x.OwnerId, x.ConceptId }).IsUnique();
        b.Entity<Mastery>().ToTable(t => t.HasCheckConstraint("CK_Mastery_Range", "\"Score\" BETWEEN 0 AND 100 AND \"Evidence\" >= 1"));
        b.Entity<MasterySample>().HasOne<Concept>().WithMany().HasForeignKey(x => x.ConceptId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<MasterySample>().HasOne<Attempt>().WithMany().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<MasterySample>().HasIndex(x => new { x.OwnerId, x.ConceptId, x.CreatedAt });
        b.Entity<Question>().HasOne<Concept>().WithMany().HasForeignKey(x => x.ConceptId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<QuestionOption>().HasKey(x => new { x.QuestionId, x.Position });
        b.Entity<Question>().HasMany(x => x.Options).WithOne().HasForeignKey(x => x.QuestionId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Assessment>().HasOne<Subject>().WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Assessment>().HasOne<Concept>().WithMany().HasForeignKey(x => x.ConceptId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Attempt>().HasOne<Subject>().WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Attempt>().HasOne<Assessment>().WithMany().HasForeignKey(x => x.AssessmentId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Attempt>().HasOne<Concept>().WithMany().HasForeignKey(x => x.ConceptId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Attempt>().Property(x => x.MasterySnapshot).HasColumnType("jsonb");
        b.Entity<Attempt>().HasIndex(x => new { x.OwnerId, x.CompletedAt });
        b.Entity<Attempt>().HasMany(x => x.Answers).WithOne().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AssessmentAnswer>().HasIndex(x => new { x.AttemptId, x.QuestionId }).IsUnique();
        b.Entity<AssessmentAnswer>().HasIndex(x => new { x.AttemptId, x.SubmissionId }).IsUnique();
        b.Entity<AssessmentAnswer>().HasIndex(x => new { x.AttemptId, x.Sequence }).IsUnique();

        b.Entity<StudyTask>().HasOne<Concept>().WithMany().HasForeignKey(x => x.ConceptId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<StudyTask>().HasIndex(x => new { x.OwnerId, x.Date, x.StartMinute });
        b.Entity<LearningActivity>().HasIndex(x => new { x.OwnerId, x.Kind, x.SourceId }).IsUnique();
        b.Entity<LearningActivity>().HasIndex(x => new { x.OwnerId, x.CreatedAt });
        b.Entity<LearningActivity>().HasOne<Subject>().WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<StudyAvailability>().HasIndex(x => new { x.OwnerId, x.Day, x.FromMinute }).IsUnique();
        b.Entity<Card>().HasOne<Deck>().WithMany().HasForeignKey(x => x.DeckId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Card>().HasOne<Concept>().WithMany().HasForeignKey(x => x.ConceptId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Card>().HasIndex(x => new { x.DeckId, x.NextReview });
        b.Entity<CardReview>().HasOne<Card>().WithMany().HasForeignKey(x => x.CardId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<CardReview>().HasIndex(x => new { x.OwnerId, x.SubmissionId }).IsUnique();
        b.Entity<FocusSession>().HasIndex(x => new { x.OwnerId, x.CreatedAt });
        b.Entity<FocusSession>().HasIndex(x => x.OwnerId).IsUnique().HasFilter("\"Status\" IN (0, 1)");
        b.Entity<Notification>().HasIndex(x => new { x.OwnerId, x.DeduplicationKey }).IsUnique();
        b.Entity<Notification>().HasIndex(x => new { x.OwnerId, x.ReadAt });

        b.Entity<LearningDocument>().HasOne<Subject>().WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<LearningDocument>().HasIndex(x => x.StorageKey).IsUnique();
        b.Entity<DocumentSection>().HasOne<LearningDocument>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<DocumentSection>().HasIndex(x => new { x.DocumentId, x.Number }).IsUnique();
        b.Entity<DocumentChunk>().HasOne<DocumentSection>().WithMany().HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<DocumentChunk>().HasIndex(x => new { x.SectionId, x.Position }).IsUnique();
        b.Entity<DocumentConcept>().HasKey(x => new { x.DocumentId, x.ConceptId });
        b.Entity<DocumentConcept>().HasOne<LearningDocument>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<DocumentConcept>().HasOne<Concept>().WithMany().HasForeignKey(x => x.ConceptId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<DocumentJob>().HasOne<LearningDocument>().WithOne().HasForeignKey<DocumentJob>(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<DocumentJob>().HasIndex(x => x.ClaimedUntil);
        b.Entity<DocumentIntelligenceJob>().HasOne<LearningDocument>().WithOne().HasForeignKey<DocumentIntelligenceJob>(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<DocumentIntelligenceJob>().HasIndex(x => x.ClaimedUntil);
        b.Entity<DocumentEmbeddingJob>().HasOne<LearningDocument>().WithOne().HasForeignKey<DocumentEmbeddingJob>(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<DocumentEmbeddingJob>().HasIndex(x => x.ClaimedUntil);
        // 'simple' tokenizes multilingual content (en/es/tr) without language-specific stemming
        // rather than privileging one language's stemmer. Shadow property (not a Domain CLR property) because
        // NpgsqlTsVector is an Npgsql-specific type and Domain must stay free of infrastructure dependencies.
        b.Entity<DocumentChunk>().Property<NpgsqlTsVector>("SearchVector").HasComputedColumnSql("to_tsvector('simple', \"Text\")", stored: true);
        b.Entity<DocumentChunk>().HasIndex("SearchVector").HasMethod("GIN");
        b.Entity<TutorMessage>().HasOne<TutorConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<TutorMessage>().HasIndex(x => new { x.ConversationId, x.CreatedAt });
        b.Entity<TutorMessage>().HasOne<Concept>().WithMany().HasForeignKey(x => x.ConceptId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<TutorMessage>().HasOne<LearningDocument>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Membership>().HasOne<Classroom>().WithMany().HasForeignKey(x => x.ClassroomId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Membership>().HasOne<User>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Membership>().HasIndex(x => new { x.ClassroomId, x.StudentId }).IsUnique();
        b.Entity<Assignment>().HasOne<Classroom>().WithMany().HasForeignKey(x => x.ClassroomId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Assignment>().HasOne<Assessment>().WithMany().HasForeignKey(x => x.AssessmentId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Submission>().HasOne<Assignment>().WithMany().HasForeignKey(x => x.AssignmentId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Submission>().HasOne<User>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Submission>().HasOne<Attempt>().WithMany().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Submission>().HasIndex(x => new { x.AssignmentId, x.StudentId }).IsUnique();

        b.Entity<Announcement>().HasIndex(x => new { x.Status, x.PublishedAt });
        b.Entity<Announcement>().HasIndex(x => x.CreatedAt);
        b.Entity<Feedback>().HasIndex(x => new { x.Status, x.CreatedAt });
        b.Entity<Feedback>().HasIndex(x => x.OwnerId);
        b.Entity<PlatformSetting>().HasKey(x => x.Key);
        b.Entity<AdminAuditLog>().HasKey(x => x.Id);
        b.Entity<AdminAuditLog>().HasIndex(x => x.CreatedAt);
        b.Entity<AdminAuditLog>().HasIndex(x => new { x.ActorId, x.CreatedAt });
        b.Entity<AdminAuditLog>().HasIndex(x => new { x.Action, x.CreatedAt });
        b.Entity<AdminAuditLog>().HasIndex(x => new { x.TargetType, x.TargetId });
        // Login recency is derived from the per-owner audit stream; make that aggregate and the admin audit page
        // sorted by time use an index instead of a full scan.
        b.Entity<AuditEvent>().HasIndex(x => x.CreatedAt);
        return;

        void Own<T>() where T : OwnedRecord
        {
            b.Entity<T>().HasOne<User>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
        }
    }
}
