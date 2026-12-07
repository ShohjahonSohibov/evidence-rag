using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using EvidenceRag.Features.Retrieval;

namespace EvidenceRag.Features.Generation;

public sealed record GeneratedAnswer(string Answer, string Mode);

public sealed class AnswerGenerator
{
    private static readonly Regex Sentences = new(@"(?<=[.!?])\s+", RegexOptions.Compiled);
    private readonly HttpClient _httpClient;
    private readonly string? _apiKey;
    private readonly string _baseUrl;
    private readonly string _model;

    public AnswerGenerator(IHttpClientFactory httpClientFactory)
    {
        _httpClient = httpClientFactory.CreateClient();
        _apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        _baseUrl = (Environment.GetEnvironmentVariable("OPENAI_BASE_URL") ?? "https://api.openai.com/v1").TrimEnd('/');
        _model = Environment.GetEnvironmentVariable("OPENAI_CHAT_MODEL") ?? "gpt-4.1-mini";
    }

    public async Task<GeneratedAnswer> GenerateAsync(
        string question,
        IReadOnlyList<RetrievalMatch> matches,
        CancellationToken cancellationToken = default)
    {
        if (matches.Count == 0)
        {
            return new GeneratedAnswer("I could not find evidence in the knowledge base.", "Abstained");
        }

        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            return GenerateOffline(question, matches);
        }

        var evidence = string.Join("\n\n", matches.Select((match, index) =>
            $"[{index + 1}] {match.Chunk.Title}\n{match.Chunk.Text}"));
        var prompt = $"""
            Question: {question}

            Evidence:
            {evidence}

            Answer only from the evidence. Cite every factual claim with [number].
            If the evidence is insufficient, say exactly what cannot be established.
            Keep the answer concise and useful to an engineer.
            """;

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/chat/completions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        request.Content = JsonContent.Create(new
        {
            model = _model,
            temperature = 0.1,
            messages = new object[]
            {
                new { role = "system", content = "You are an evidence-first engineering knowledge assistant. Never use facts outside the supplied evidence." },
                new { role = "user", content = prompt }
            }
        });

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var answer = json.RootElement.GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString();

        return new GeneratedAnswer(answer ?? "The model returned an empty answer.", _model);
    }

    private static GeneratedAnswer GenerateOffline(string question, IReadOnlyList<RetrievalMatch> matches)
    {
        var queryTerms = Regex.Matches(question.ToLowerInvariant(), @"[\p{L}\p{N}]+")
            .Select(match => match.Value)
            .Where(term => term.Length > 3)
            .ToHashSet();

        var sentences = Sentences.Split(matches[0].Chunk.Text)
            .Select(sentence => sentence.Trim())
            .Where(sentence => sentence.Length > 35)
            .ToArray();
        var scores = sentences
            .Select(sentence => queryTerms.Count(term => sentence.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        if (sentences.Length == 0 || scores.Max() == 0)
        {
            return new GeneratedAnswer(
                "I found potentially related passages, but not enough direct evidence to answer confidently. Review the sources below.",
                "Evidence synthesis (offline)");
        }

        var anchor = Array.IndexOf(scores, scores.Max());
        var start = Math.Max(0, anchor - 1);
        var answer = string.Join(" ", sentences
            .Skip(start)
            .Take(3)
            .Select(sentence => $"{sentence} [1]"));
        return new GeneratedAnswer(answer, "Evidence synthesis (offline)");
    }
}
