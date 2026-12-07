namespace EvidenceRag.Infrastructure;

public sealed record KnowledgeDocument(
    Guid Id,
    string Title,
    string Source,
    string Content,
    DateTimeOffset AddedAt);

public sealed record KnowledgeChunk(
    Guid Id,
    Guid DocumentId,
    string Title,
    string Source,
    string Text,
    int Position,
    float[] Vector);
