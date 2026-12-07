using System.Text.Json;
using EvidenceRag.Features.Ingestion;
using EvidenceRag.Features.Retrieval;

namespace EvidenceRag.Infrastructure;

public sealed class KnowledgeBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly string _dataPath;
    private readonly string _seedPath;
    private readonly TextChunker _chunker;
    private readonly IEmbeddingProvider _embeddingProvider;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<KnowledgeDocument> _documents = [];
    private readonly List<KnowledgeChunk> _chunks = [];

    public KnowledgeBase(
        IWebHostEnvironment environment,
        TextChunker chunker,
        IEmbeddingProvider embeddingProvider)
    {
        _dataPath = Path.Combine(environment.ContentRootPath, "data", "knowledge-base.json");
        _seedPath = Path.Combine(environment.ContentRootPath, "data", "seed-documents.json");
        _chunker = chunker;
        _embeddingProvider = embeddingProvider;
    }

    public IReadOnlyList<KnowledgeDocument> Documents => _documents;
    public IReadOnlyList<KnowledgeChunk> Chunks => _chunks;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_dataPath)!);
        var sourcePath = File.Exists(_dataPath) ? _dataPath : _seedPath;
        var json = await File.ReadAllTextAsync(sourcePath, cancellationToken);
        var documents = JsonSerializer.Deserialize<List<KnowledgeDocument>>(json, JsonOptions) ?? [];

        _documents.Clear();
        _documents.AddRange(documents);
        await RebuildChunksAsync(cancellationToken);
    }

    public async Task<KnowledgeDocument> AddAsync(IngestRequest request, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var document = new KnowledgeDocument(
                Guid.NewGuid(),
                request.Title.Trim(),
                string.IsNullOrWhiteSpace(request.Source) ? "User supplied" : request.Source.Trim(),
                request.Content.Trim(),
                DateTimeOffset.UtcNow);

            _documents.Add(document);
            await AddChunksAsync(document, cancellationToken);
            await PersistAsync(cancellationToken);
            return document;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task RebuildChunksAsync(CancellationToken cancellationToken)
    {
        _chunks.Clear();
        foreach (var document in _documents)
        {
            await AddChunksAsync(document, cancellationToken);
        }
    }

    private async Task AddChunksAsync(KnowledgeDocument document, CancellationToken cancellationToken)
    {
        var pieces = _chunker.Split(document.Content);
        for (var position = 0; position < pieces.Count; position++)
        {
            var vector = await _embeddingProvider.EmbedAsync(pieces[position], cancellationToken);
            _chunks.Add(new KnowledgeChunk(
                Guid.NewGuid(),
                document.Id,
                document.Title,
                document.Source,
                pieces[position],
                position,
                vector));
        }
    }

    private async Task PersistAsync(CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(_documents, JsonOptions);
        await File.WriteAllTextAsync(_dataPath, json, cancellationToken);
    }
}
