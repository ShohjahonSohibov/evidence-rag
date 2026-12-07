namespace EvidenceRag.Features.Retrieval;

public interface IEmbeddingProvider
{
    string Name { get; }
    Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default);
}
