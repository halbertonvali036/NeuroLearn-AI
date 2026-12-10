namespace NeuroLearn.Application;

public record AiSettings(string Provider, string Model, int TimeoutSeconds, int MaxRetries);
public sealed class AiProviderOptions
{
    public string? Provider { get; set; }
    public string? Model { get; set; }
    public string? ApiKey { get; set; }
    public int TimeoutSeconds { get; set; } = 30;
    public int MaxRetries { get; set; } = 1;
}
public record AiSource(Guid Id, string Text);
public record AiPrompt(string Instruction, string UserText, IReadOnlyList<AiSource> UntrustedSources, string SchemaName);
public record AiResponse(string Json, int? InputTokens, int? OutputTokens);

public interface IAiProvider
{
    string Name { get; }
    Task<AiResponse> GenerateAsync(AiSettings settings, AiPrompt prompt, CancellationToken cancellationToken);
}
public interface ITutorService
{
    Task<AiResponse> ReplyAsync(Guid userId, Guid conversationId, AiPrompt prompt, CancellationToken cancellationToken);
}
public interface IDocumentIntelligenceService
{
    Task<IReadOnlyList<Guid>> ExtractConceptsAsync(Guid ownerId, Guid documentId, CancellationToken cancellationToken);
}
public interface IEmbeddingService
{
    Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken);
}
public interface IVectorSearch
{
    Task<IReadOnlyList<AiSource>> SearchAsync(Guid ownerId, Guid documentId, float[] vector, int limit, CancellationToken cancellationToken);
}
public interface IQuizGenerationService
{
    Task<IReadOnlyList<QuestionInput>> GenerateAsync(Guid ownerId, Guid documentId, CancellationToken cancellationToken);
}
public interface IFlashcardGenerationService
{
    Task<IReadOnlyList<GeneratedFlashcard>> GenerateAsync(Guid ownerId, Guid documentId, CancellationToken cancellationToken);
}
public record GeneratedFlashcard(string Front, string Back);
public interface ILearningRecommendationService
{
    Task<IReadOnlyList<LearningRecommendation>> GetAsync(Guid ownerId, Guid? subjectId, CancellationToken cancellationToken);
}
