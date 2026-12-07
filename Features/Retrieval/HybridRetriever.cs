using System.Text.RegularExpressions;
using EvidenceRag.Infrastructure;

namespace EvidenceRag.Features.Retrieval;

public sealed record RetrievalMatch(
    KnowledgeChunk Chunk,
    double DenseScore,
    double KeywordScore,
    double FusionScore,
    double FinalScore);

public sealed class HybridRetriever
{
    private static readonly Regex Tokens = new(@"[\p{L}\p{N}]+", RegexOptions.Compiled);
    private readonly KnowledgeBase _knowledgeBase;
    private readonly IEmbeddingProvider _embeddingProvider;

    public HybridRetriever(KnowledgeBase knowledgeBase, IEmbeddingProvider embeddingProvider)
    {
        _knowledgeBase = knowledgeBase;
        _embeddingProvider = embeddingProvider;
    }

    public async Task<IReadOnlyList<RetrievalMatch>> SearchAsync(
        string query,
        int topK,
        CancellationToken cancellationToken = default)
    {
        var chunks = _knowledgeBase.Chunks;
        if (chunks.Count == 0)
        {
            return [];
        }

        var queryVector = await _embeddingProvider.EmbedAsync(query, cancellationToken);
        var queryTerms = Tokenize(query).Distinct().ToArray();

        var raw = chunks.Select(chunk => new
        {
            Chunk = chunk,
            Dense = Cosine(queryVector, chunk.Vector),
            Keyword = KeywordScore(queryTerms, chunk.Text, chunks)
        }).ToArray();

        var denseRanks = raw.OrderByDescending(item => item.Dense)
            .Select((item, index) => (item.Chunk.Id, Rank: index + 1))
            .ToDictionary(item => item.Id, item => item.Rank);
        var keywordRanks = raw.OrderByDescending(item => item.Keyword)
            .Select((item, index) => (item.Chunk.Id, Rank: index + 1))
            .ToDictionary(item => item.Id, item => item.Rank);

        return raw.Select(item =>
            {
                var rrf = 1d / (60 + denseRanks[item.Chunk.Id]) + 1d / (60 + keywordRanks[item.Chunk.Id]);
                var fusion = rrf / (2d / 61d);
                var coverage = QueryCoverage(queryTerms, item.Chunk.Text);
                var final = 0.55 * fusion + 0.25 * Math.Max(0, item.Dense) + 0.20 * coverage;
                return new RetrievalMatch(item.Chunk, item.Dense, item.Keyword, fusion, final);
            })
            .OrderByDescending(match => match.FinalScore)
            .Take(topK)
            .ToArray();
    }

    private static double KeywordScore(
        IReadOnlyCollection<string> queryTerms,
        string content,
        IReadOnlyList<KnowledgeChunk> corpus)
    {
        var documentTerms = Tokenize(content).ToArray();
        if (documentTerms.Length == 0 || queryTerms.Count == 0)
        {
            return 0;
        }

        var score = 0d;
        foreach (var term in queryTerms)
        {
            var frequency = documentTerms.Count(candidate => candidate == term);
            if (frequency == 0)
            {
                continue;
            }

            var containingDocuments = corpus.Count(chunk => Tokenize(chunk.Text).Contains(term));
            var inverseDocumentFrequency = Math.Log(1 + (corpus.Count - containingDocuments + 0.5) / (containingDocuments + 0.5));
            score += inverseDocumentFrequency * frequency / (frequency + 1.2);
        }

        return score;
    }

    private static double QueryCoverage(IEnumerable<string> queryTerms, string content)
    {
        var terms = queryTerms.ToArray();
        if (terms.Length == 0)
        {
            return 0;
        }

        var documentTerms = Tokenize(content).ToHashSet();
        return terms.Count(documentTerms.Contains) / (double)terms.Length;
    }

    private static IEnumerable<string> Tokenize(string value) =>
        Tokens.Matches(value.ToLowerInvariant())
            .Select(match => match.Value)
            .Where(token => token.Length > 2);

    private static double Cosine(IReadOnlyList<float> left, IReadOnlyList<float> right)
    {
        if (left.Count != right.Count)
        {
            return 0;
        }

        double dot = 0;
        double leftNorm = 0;
        double rightNorm = 0;
        for (var index = 0; index < left.Count; index++)
        {
            dot += left[index] * right[index];
            leftNorm += left[index] * left[index];
            rightNorm += right[index] * right[index];
        }

        return leftNorm == 0 || rightNorm == 0
            ? 0
            : dot / (Math.Sqrt(leftNorm) * Math.Sqrt(rightNorm));
    }
}
