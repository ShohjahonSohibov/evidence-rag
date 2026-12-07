using EvidenceRag.Features.Generation;
using EvidenceRag.Features.Ingestion;
using EvidenceRag.Features.Retrieval;
using EvidenceRag.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpClient();
builder.Services.AddSingleton<TextChunker>();
builder.Services.AddSingleton<IEmbeddingProvider, ConfigurableEmbeddingProvider>();
builder.Services.AddSingleton<KnowledgeBase>();
builder.Services.AddSingleton<HybridRetriever>();
builder.Services.AddSingleton<AnswerGenerator>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

var knowledgeBase = app.Services.GetRequiredService<KnowledgeBase>();
await knowledgeBase.InitializeAsync();

app.MapGet("/api/status", (KnowledgeBase store, IEmbeddingProvider embeddings) =>
    Results.Ok(new
    {
        status = "ready",
        documents = store.Documents.Count,
        chunks = store.Chunks.Count,
        embeddingProvider = embeddings.Name,
        generationProvider = string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENAI_API_KEY"))
            ? "Evidence synthesis (offline)"
            : Environment.GetEnvironmentVariable("OPENAI_CHAT_MODEL") ?? "gpt-4.1-mini"
    }));

app.MapGet("/api/documents", (KnowledgeBase store) =>
    Results.Ok(store.Documents
        .OrderByDescending(document => document.AddedAt)
        .Select(document => new
        {
            document.Id,
            document.Title,
            document.Source,
            document.AddedAt,
            characters = document.Content.Length,
            chunks = store.Chunks.Count(chunk => chunk.DocumentId == document.Id)
        })));

app.MapPost("/api/documents", async (IngestRequest request, KnowledgeBase store, CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Content))
    {
        return Results.BadRequest(new { error = "Title and content are required." });
    }

    if (request.Content.Length < 80)
    {
        return Results.BadRequest(new { error = "Content must contain at least 80 characters." });
    }

    var document = await store.AddAsync(request, cancellationToken);
    return Results.Created($"/api/documents/{document.Id}", new
    {
        document.Id,
        document.Title,
        chunks = store.Chunks.Count(chunk => chunk.DocumentId == document.Id)
    });
});

app.MapPost("/api/ask", async (
    AskRequest request,
    HybridRetriever retriever,
    AnswerGenerator generator,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.Question))
    {
        return Results.BadRequest(new { error = "A question is required." });
    }

    var startedAt = DateTimeOffset.UtcNow;
    var matches = await retriever.SearchAsync(request.Question, Math.Clamp(request.TopK ?? 5, 2, 8), cancellationToken);
    var generated = await generator.GenerateAsync(request.Question, matches, cancellationToken);

    return Results.Ok(new AskResponse(
        request.Question,
        generated.Answer,
        generated.Mode,
        matches.Select((match, index) => new Citation(
            index + 1,
            match.Chunk.Title,
            match.Chunk.Source,
            match.Chunk.Text,
            Math.Round(match.FinalScore, 4))).ToArray(),
        matches.Select((match, index) => new RetrievalStep(
            index + 1,
            match.Chunk.Title,
            Math.Round(match.DenseScore, 4),
            Math.Round(match.KeywordScore, 4),
            Math.Round(match.FusionScore, 4),
            Math.Round(match.FinalScore, 4))).ToArray(),
        (long)(DateTimeOffset.UtcNow - startedAt).TotalMilliseconds));
});

app.MapFallbackToFile("index.html");

app.Run();

public sealed record IngestRequest(string Title, string? Source, string Content);
public sealed record AskRequest(string Question, int? TopK);
public sealed record AskResponse(
    string Question,
    string Answer,
    string GeneratedBy,
    IReadOnlyList<Citation> Citations,
    IReadOnlyList<RetrievalStep> RetrievalTrace,
    long DurationMs);
public sealed record Citation(int Index, string Title, string Source, string Passage, double Score);
public sealed record RetrievalStep(
    int Rank,
    string Title,
    double DenseScore,
    double KeywordScore,
    double FusionScore,
    double FinalScore);
