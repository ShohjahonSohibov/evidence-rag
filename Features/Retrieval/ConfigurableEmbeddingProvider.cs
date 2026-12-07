using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EvidenceRag.Features.Retrieval;

public sealed class ConfigurableEmbeddingProvider : IEmbeddingProvider
{
    private const int LocalDimensions = 384;
    private static readonly Regex Tokens = new(@"[\p{L}\p{N}]+", RegexOptions.Compiled);
    private readonly HttpClient _httpClient;
    private readonly string? _apiKey;
    private readonly string _baseUrl;
    private readonly string _model;

    public ConfigurableEmbeddingProvider(IHttpClientFactory httpClientFactory)
    {
        _httpClient = httpClientFactory.CreateClient();
        _apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        _baseUrl = (Environment.GetEnvironmentVariable("OPENAI_BASE_URL") ?? "https://api.openai.com/v1").TrimEnd('/');
        _model = Environment.GetEnvironmentVariable("OPENAI_EMBEDDING_MODEL") ?? "text-embedding-3-small";
    }

    public string Name => string.IsNullOrWhiteSpace(_apiKey)
        ? "Local feature hashing (offline)"
        : _model;

    public async Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            return EmbedLocally(text);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/embeddings");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        request.Content = JsonContent.Create(new { model = _model, input = text });

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        return json.RootElement.GetProperty("data")[0].GetProperty("embedding")
            .EnumerateArray()
            .Select(value => value.GetSingle())
            .ToArray();
    }

    private static float[] EmbedLocally(string text)
    {
        var vector = new float[LocalDimensions];
        var tokens = Tokens.Matches(text.ToLowerInvariant())
            .Select(match => match.Value)
            .ToArray();

        for (var index = 0; index < tokens.Length; index++)
        {
            AddFeature(vector, tokens[index], 1f);
            if (index + 1 < tokens.Length)
            {
                AddFeature(vector, $"{tokens[index]}::{tokens[index + 1]}", 0.6f);
            }
        }

        var norm = MathF.Sqrt(vector.Sum(value => value * value));
        if (norm > 0)
        {
            for (var index = 0; index < vector.Length; index++)
            {
                vector[index] /= norm;
            }
        }

        return vector;
    }

    private static void AddFeature(float[] vector, string feature, float weight)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(feature));
        var bucket = (int)(BitConverter.ToUInt32(hash, 0) % vector.Length);
        var sign = (hash[4] & 1) == 0 ? 1f : -1f;
        vector[bucket] += weight * sign;
    }
}
