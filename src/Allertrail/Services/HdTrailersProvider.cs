using System.Net;
using System.Text.RegularExpressions;

namespace Allertrail.Services;

/// <summary>
/// Finds direct downloadable trailer files linked from HD-Trailers.net movie pages.
/// It follows the site's published resolution links and never extracts hosted playback streams.
/// </summary>
public sealed class HdTrailersProvider(HttpClient httpClient)
{
    private const string BaseUrl = "https://www.hd-trailers.net";
    private static readonly Regex AnchorRegex = new(
        "<a\\b(?<attributes>[^>]*)>(?<body>.*?)</a>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex HrefRegex = new(
        "\\bhref\\s*=\\s*[\"'](?<href>[^\"']+)[\"']",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex HeadingRegex = new(
        "<h1\\b[^>]*>(?<title>.*?)</h1>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex TagRegex = new("<.*?>", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly string[] VideoExtensions =
        [".mp4", ".m4v", ".mkv", ".webm", ".mov", ".wmv", ".asf"];

    public async Task<HdTrailersSearchResult> FindAsync(
        string expectedTitle,
        string preferredQuality,
        string fallbackQuality,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(expectedTitle))
            return new([], "EmptyTitle");

        var normalizedExpected = Normalize(expectedTitle);
        var firstLetter = normalizedExpected.FirstOrDefault();
        if (!char.IsLetterOrDigit(firstLetter))
            return new([], "UnsupportedTitle");

        var pageHeaders = new Dictionary<string, string>
        {
            ["User-Agent"] = "Mozilla/5.0 (compatible; Allertrail/0.4; +https://github.com/AlleriaLabs/Allertrail)"
        };

        var indexUrl = $"{BaseUrl}/library/{char.ToLowerInvariant(firstLetter)}/";
        using var indexRequest = new HttpRequestMessage(HttpMethod.Get, indexUrl);
        foreach (var header in pageHeaders) indexRequest.Headers.TryAddWithoutValidation(header.Key, header.Value);
        using var indexResponse = await httpClient.SendAsync(indexRequest, cancellationToken).ConfigureAwait(false);
        if (!indexResponse.IsSuccessStatusCode)
            return new([], "LibraryIndexUnavailable");

        var indexHtml = await indexResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var moviePages = ParseAnchors(indexHtml)
            .Where(anchor => anchor.Href.StartsWith("/movie/", StringComparison.OrdinalIgnoreCase))
            .Where(anchor => Normalize(anchor.Text) == normalizedExpected)
            .Select(anchor => new Uri(new Uri(BaseUrl), anchor.Href))
            .Distinct()
            .Take(3)
            .ToList();

        if (moviePages.Count == 0)
        {
            var slug = string.Join('-', normalizedExpected.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            moviePages.Add(new Uri($"{BaseUrl}/movie/{Uri.EscapeDataString(slug)}/"));
        }

        var preferred = NormalizeQuality(preferredQuality, "1080p");
        var fallback = NormalizeQuality(fallbackQuality, "720p");
        var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            [preferred] = 0
        };
        if (!rank.ContainsKey(fallback)) rank[fallback] = 1;
        if (!rank.ContainsKey("1080p")) rank["1080p"] = 2;
        if (!rank.ContainsKey("720p")) rank["720p"] = 3;
        if (!rank.ContainsKey("480p")) rank["480p"] = 4;

        foreach (var moviePage in moviePages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var pageRequest = new HttpRequestMessage(HttpMethod.Get, moviePage);
            foreach (var header in pageHeaders) pageRequest.Headers.TryAddWithoutValidation(header.Key, header.Value);
            using var pageResponse = await httpClient.SendAsync(pageRequest, cancellationToken).ConfigureAwait(false);
            if (!pageResponse.IsSuccessStatusCode) continue;

            var html = await pageResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var heading = HeadingRegex.Match(html);
            if (!heading.Success || Normalize(WebUtility.HtmlDecode(TagRegex.Replace(heading.Groups["title"].Value, " ")))
                != normalizedExpected)
                continue;

            var candidates = ParseAnchors(html)
                .Select(anchor => new { anchor.Text, anchor.Href })
                .Where(anchor => rank.ContainsKey(anchor.Text.Trim()))
                .Select(anchor =>
                {
                    if (!Uri.TryCreate(moviePage, anchor.Href, out var uri)) return null;
                    var extension = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
                    if (uri.Scheme != Uri.UriSchemeHttps || !VideoExtensions.Contains(extension, StringComparer.Ordinal))
                        return null;
                    return new HdTrailersCandidate(anchor.Text.Trim(), uri.AbsoluteUri);
                })
                .Where(candidate => candidate is not null)
                .Cast<HdTrailersCandidate>()
                .GroupBy(candidate => candidate.Quality, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .OrderBy(candidate => rank.GetValueOrDefault(candidate.Quality, 99))
                .ToList();

            if (candidates.Count > 0)
                return new(candidates, "Matched");
        }

        return new([], "NoDirectDownloadLinks");
    }

    private static IEnumerable<(string Text, string Href)> ParseAnchors(string html)
    {
        foreach (Match match in AnchorRegex.Matches(html))
        {
            var href = HrefRegex.Match(match.Groups["attributes"].Value);
            if (!href.Success) continue;
            var body = TagRegex.Replace(match.Groups["body"].Value, " ");
            var text = WebUtility.HtmlDecode(body).Trim();
            if (text.Length == 0) continue;
            yield return (text, WebUtility.HtmlDecode(href.Groups["href"].Value));
        }
    }

    private static string Normalize(string value)
        => string.Join(' ', new string(value.ToLowerInvariant()
            .Select(character => char.IsLetterOrDigit(character) ? character : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static string NormalizeQuality(string? value, string defaultValue)
        => value is "1080p" or "720p" ? value : defaultValue;
}

public sealed record HdTrailersCandidate(string Quality, string Url);
public sealed record HdTrailersSearchResult(IReadOnlyList<HdTrailersCandidate> Candidates, string Status);
