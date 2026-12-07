using System.Net.Http.Headers;
using System.Text.Json;

namespace Allertrail.Services;

/// <summary>
/// Discovers and ranks TMDb-hosted trailer references.
/// TMDb returns hosted video references; it does not provide downloadable video files.
/// </summary>
public sealed class TmdbTrailerProvider(HttpClient httpClient)
{
    private const string BaseAddress = "https://api.themoviedb.org/3/";

    private static readonly string[] LowValuePhrases =
    [
        "get tickets",
        "buy tickets",
        "in theaters",
        "in cinemas",
        "available on",
        "available november",
        "available december",
        "available january",
        "available february",
        "available march",
        "available april",
        "available may",
        "available june",
        "available july",
        "available august",
        "available september",
        "available october",
        "blu-ray",
        "blu ray",
        "combo pack",
        "hd digital",
        "home entertainment",
        "now on digital",
        "now playing",
        "promotion reel",
        "sneak peek",
        "behind the scenes",
        "making of",
        "featurette",
        "clip",
        "teaser clip",
        "tv spot",
        "commercial",
        "recap",
        "reaction"
    ];

    public async Task<IReadOnlyList<TrailerCandidate>> FindMovieTrailersAsync(
        int tmdbId, string apiKey, CancellationToken cancellationToken = default)
        => await FindAsync($"movie/{tmdbId}/videos", apiKey, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<TrailerCandidate>> FindSeriesTrailersAsync(
        int tmdbId, string apiKey, CancellationToken cancellationToken = default)
        => await FindAsync($"tv/{tmdbId}/videos", apiKey, cancellationToken).ConfigureAwait(false);

    private async Task<IReadOnlyList<TrailerCandidate>> FindAsync(
        string endpoint, string apiKey, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);

        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"{BaseAddress}{endpoint}?language=en-US");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        using var response = await httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!document.RootElement.TryGetProperty("results", out var results)
            || results.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var candidates = new List<TrailerCandidate>();
        foreach (var item in results.EnumerateArray())
        {
            var site = GetString(item, "site");
            var key = GetString(item, "key");
            var type = GetString(item, "type");
            var name = GetString(item, "name") ?? "Trailer";

            if (string.IsNullOrWhiteSpace(site) || string.IsNullOrWhiteSpace(key)
                || !string.Equals(type, "Trailer", StringComparison.OrdinalIgnoreCase)
                || IsLowValuePromotion(name))
            {
                continue;
            }

            var url = site.Equals("YouTube", StringComparison.OrdinalIgnoreCase)
                ? $"https://www.youtube.com/watch?v={Uri.EscapeDataString(key)}"
                : site.Equals("Vimeo", StringComparison.OrdinalIgnoreCase)
                    ? $"https://vimeo.com/{Uri.EscapeDataString(key)}"
                    : string.Empty;

            if (url.Length == 0)
            {
                continue;
            }

            candidates.Add(new TrailerCandidate
            {
                Name = name,
                Site = site,
                Key = key,
                Url = url,
                Language = GetString(item, "iso_639_1"),
                Official = GetBooleanString(item, "official"),
                Size = null
            });
        }

        // Keep one entry per hosted video and consistently place confirmed official
        // trailers ahead of unconfirmed uploads. TMDb's size field is not a resolution.
        return candidates
            .GroupBy(candidate => candidate.Url, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderByDescending(candidate => string.Equals(candidate.Official, "true", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(candidate => TrailerNameScore(candidate.Name))
            .ThenBy(candidate => candidate.Name, StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToArray();
    }

    private static bool IsLowValuePromotion(string name)
    {
        var normalized = name.Trim().ToLowerInvariant();
        return LowValuePhrases.Any(phrase => normalized.Contains(phrase, StringComparison.Ordinal));
    }

    private static int TrailerNameScore(string name)
    {
        var normalized = name.ToLowerInvariant();
        var score = 0;
        if (normalized.Contains("final trailer", StringComparison.Ordinal)) score += 50;
        if (normalized.Contains("official trailer", StringComparison.Ordinal)) score += 40;
        if (normalized.Contains("trailer 2", StringComparison.Ordinal)) score += 30;
        if (normalized.Contains("trailer", StringComparison.Ordinal)) score += 20;
        if (normalized.Contains("teaser", StringComparison.Ordinal)) score += 5;
        if (normalized.Contains("fhd", StringComparison.Ordinal) || normalized.Contains("1080", StringComparison.Ordinal)) score += 2;
        return score;
    }

    private static string? GetString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string? GetBooleanString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean().ToString().ToLowerInvariant()
            : null;
}