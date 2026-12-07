using System.Text.Json;

namespace Allertrail.Services;

/// <summary>
/// Finds downloadable trailer files in Internet Archive records only when the record
/// declares a recognized open license or public-domain status. It never downloads
/// hosted pages or files without a direct video-file URL.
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

    public async Task<OpenLicenseTrailer?> FindAsync(
        string expectedTitle, int? expectedYear, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(expectedTitle)) return null;

        var query = Uri.EscapeDataString($"title:\"{expectedTitle}\" AND mediatype:movies");
        var searchUrl = $"https://archive.org/advancedsearch.php?q={query}&fl[]=identifier,title,year,licenseurl&rows=10&page=1&output=json";
        using var searchResponse = await httpClient.GetAsync(searchUrl, cancellationToken).ConfigureAwait(false);
        if (!searchResponse.IsSuccessStatusCode) return null;
        await using var searchStream = await searchResponse.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var searchDoc = await JsonDocument.ParseAsync(searchStream, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!searchDoc.RootElement.TryGetProperty("response", out var response)
            || !response.TryGetProperty("docs", out var docs)
            || docs.ValueKind != JsonValueKind.Array) return null;

        foreach (var record in docs.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var identifier = GetString(record, "identifier");
            var title = GetString(record, "title");
            if (string.IsNullOrWhiteSpace(identifier) || string.IsNullOrWhiteSpace(title)
                || !ExactTitleMatch(expectedTitle, title)) continue;

            var recordYear = GetInt(record, "year");
            if (expectedYear.HasValue && recordYear.HasValue
                && Math.Abs(expectedYear.Value - recordYear.Value) > 1) continue;

            var metadataUrl = $"https://archive.org/metadata/{Uri.EscapeDataString(identifier)}";
            using var metadataResponse = await httpClient.GetAsync(metadataUrl, cancellationToken).ConfigureAwait(false);
            if (!metadataResponse.IsSuccessStatusCode) continue;
            await using var metadataStream = await metadataResponse.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var metadata = await JsonDocument.ParseAsync(metadataStream, cancellationToken: cancellationToken).ConfigureAwait(false);

            var license = GetString(metadata.RootElement.GetProperty("metadata"), "licenseurl")
                ?? GetString(record, "licenseurl");
            if (string.IsNullOrWhiteSpace(license) || !AllowedLicenses.Contains(NormalizeLicense(license)))
                continue;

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
                return new OpenLicenseTrailer(title, url, license, extension);
            }
        }

        return null;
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
