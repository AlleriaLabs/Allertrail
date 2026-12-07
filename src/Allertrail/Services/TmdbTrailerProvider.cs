using System.Net.Http.Headers;
using System.Text.Json;

namespace Allertrail.Services;

/// <summary>
/// Discovers movie and TV trailer references through TMDb.
/// TMDb returns hosted video references; it does not provide downloadable video files.
/// </summary>
public sealed class TmdbTrailerProvider(HttpClient httpClient)
{
    private const string BaseAddress = "https://api.themoviedb.org/3/";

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
            if (string.IsNullOrWhiteSpace(site) || string.IsNullOrWhiteSpace(key)
                || !string.Equals(type, "Trailer", StringComparison.OrdinalIgnoreCase))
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
                Name = GetString(item, "name") ?? "Trailer",
                Site = site,
                Key = key,
                Url = url,
                Language = GetString(item, "iso_639_1"),
                Official = GetBooleanString(item, "official"),
                Size = null
            });
        }

        return candidates
            .OrderByDescending(candidate => string.Equals(candidate.Official, "true", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(candidate => candidate.Name.Contains("1080", StringComparison.OrdinalIgnoreCase))
            .ToArray();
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