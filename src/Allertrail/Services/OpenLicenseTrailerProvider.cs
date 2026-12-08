using System.Text.Json;

namespace Allertrail.Services;

/// <summary>
/// Finds downloadable trailer files in Internet Archive records only when the record
/// declares a recognized open license or public-domain status.
/// </summary>
public sealed class OpenLicenseTrailerProvider(HttpClient httpClient)
{
    private static readonly HashSet<string> AllowedLicenses = new(StringComparer.OrdinalIgnoreCase)
    {
        "https://creativecommons.org/publicdomain/zero/1.0/",
        "https://creativecommons.org/licenses/by/4.0/",
        "http://creativecommons.org/licenses/by/4.0/",
        "https://creativecommons.org/licenses/by/3.0/",
        "http://creativecommons.org/licenses/by/3.0/",
        "https://creativecommons.org/licenses/by-sa/4.0/",
        "http://creativecommons.org/licenses/by-sa/4.0/",
        "https://creativecommons.org/licenses/by-sa/3.0/",
        "http://creativecommons.org/licenses/by-sa/3.0/",
        "http://creativecommons.org/publicdomain/mark/1.0/"
    };

    private static readonly string[] Extensions = [".mp4", ".m4v", ".mkv", ".webm"];

    public async Task<OpenLicenseTrailerSearchResult> FindAsync(
        string expectedTitle, int? expectedYear, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(expectedTitle))
            return new(null, "EmptyTitle");

        var query = Uri.EscapeDataString($"title:\"{expectedTitle}\" AND mediatype:movies");
        var searchUrl = $"https://archive.org/advancedsearch.php?q={query}&fl[]=identifier,title,year,licenseurl&rows=25&page=1&output=json";
        using var searchResponse = await httpClient.GetAsync(searchUrl, cancellationToken).ConfigureAwait(false);
        if (!searchResponse.IsSuccessStatusCode)
            return new(null, "SearchFailed");

        await using var searchStream = await searchResponse.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var searchDoc = await JsonDocument.ParseAsync(searchStream, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!searchDoc.RootElement.TryGetProperty("response", out var response)
            || !response.TryGetProperty("docs", out var docs)
            || docs.ValueKind != JsonValueKind.Array)
            return new(null, "SearchFailed");

        var records = docs.EnumerateArray().ToList();
        if (records.Count == 0) return new(null, "NoArchiveRecords");

        var exactMatches = records.Where(record =>
        {
            var title = GetString(record, "title");
            return !string.IsNullOrWhiteSpace(title) && ExactTitleMatch(expectedTitle, title);
        }).ToList();
        if (exactMatches.Count == 0) return new(null, "NoExactTitleMatch");

        var yearCompatible = exactMatches.Where(record =>
        {
            var recordYear = GetInt(record, "year");
            return !expectedYear.HasValue || !recordYear.HasValue
                || Math.Abs(expectedYear.Value - recordYear.Value) <= 1;
        }).ToList();
        if (yearCompatible.Count == 0) return new(null, "YearMismatch");

        var sawApprovedLicense = false;
        var sawMetadataFailure = false;
        foreach (var record in yearCompatible)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var identifier = GetString(record, "identifier");
            var title = GetString(record, "title");
            if (string.IsNullOrWhiteSpace(identifier) || string.IsNullOrWhiteSpace(title)) continue;

            var metadataUrl = $"https://archive.org/metadata/{Uri.EscapeDataString(identifier)}";
            using var metadataResponse = await httpClient.GetAsync(metadataUrl, cancellationToken).ConfigureAwait(false);
            if (!metadataResponse.IsSuccessStatusCode)
            {
                sawMetadataFailure = true;
                continue;
            }

            await using var metadataStream = await metadataResponse.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var metadata = await JsonDocument.ParseAsync(metadataStream, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!metadata.RootElement.TryGetProperty("metadata", out var metadataFields))
            {
                sawMetadataFailure = true;
                continue;
            }

            var license = GetString(metadataFields, "licenseurl") ?? GetString(record, "licenseurl");
            if (string.IsNullOrWhiteSpace(license) || !AllowedLicenses.Contains(NormalizeLicense(license)))
                continue;

            sawApprovedLicense = true;
            if (!metadata.RootElement.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var file in files.EnumerateArray())
            {
                var name = GetString(file, "name");
                if (string.IsNullOrWhiteSpace(name)
                    || !name.Contains("trailer", StringComparison.OrdinalIgnoreCase)) continue;
                var extension = Path.GetExtension(name).ToLowerInvariant();
                if (!Extensions.Contains(extension, StringComparer.Ordinal)) continue;
                if (GetString(file, "source")?.Equals("original", StringComparison.OrdinalIgnoreCase) == false) continue;
                if (GetString(file, "private")?.Equals("true", StringComparison.OrdinalIgnoreCase) == true) continue;

                var url = $"https://archive.org/download/{Uri.EscapeDataString(identifier)}/{Uri.EscapeDataString(name)}";
                return new(new OpenLicenseTrailer(title, url, license, extension), "Matched");
            }
        }

        if (sawApprovedLicense) return new(null, "NoTrailerFile");
        if (sawMetadataFailure) return new(null, "MetadataUnavailable");
        return new(null, "NoApprovedLicense");
    }

    private static string NormalizeLicense(string value)
        => value.Trim().TrimEnd('/') + "/";

    private static bool ExactTitleMatch(string expected, string actual)
        => NormalizeTitle(expected).Equals(NormalizeTitle(actual), StringComparison.Ordinal);

    private static string NormalizeTitle(string value)
        => string.Join(' ', new string(value.ToLowerInvariant()
            .Select(ch => char.IsLetterOrDigit(ch) ? ch : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static string? GetString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private static int? GetInt(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out var result) ? result : null;
}

public sealed record OpenLicenseTrailer(string Title, string Url, string License, string Extension);
public sealed record OpenLicenseTrailerSearchResult(OpenLicenseTrailer? Trailer, string Status);
