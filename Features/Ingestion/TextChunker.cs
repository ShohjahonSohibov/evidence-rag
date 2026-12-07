using System.Text.RegularExpressions;

namespace EvidenceRag.Features.Ingestion;

public sealed class TextChunker
{
    private const int TargetWords = 150;
    private const int OverlapWords = 28;
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    public IReadOnlyList<string> Split(string content)
    {
        var words = Whitespace.Split(content.Trim())
            .Where(word => !string.IsNullOrWhiteSpace(word))
            .ToArray();

        if (words.Length == 0)
        {
            return [];
        }

        var chunks = new List<string>();
        var start = 0;

        while (start < words.Length)
        {
            var length = Math.Min(TargetWords, words.Length - start);
            chunks.Add(string.Join(' ', words, start, length));

            if (start + length >= words.Length)
            {
                break;
            }

            start += TargetWords - OverlapWords;
        }

        return chunks;
    }
}
