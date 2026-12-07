namespace Allertrail.Services;

/// <summary>
/// Stores a verified, directly downloadable trailer file beside a media item.
/// This deliberately accepts direct media-file URLs only; hosted video pages are not download URLs.
/// </summary>
public sealed class LocalTrailerStore(HttpClient httpClient)
{
    private static readonly string[] AllowedExtensions = [".mp4", ".m4v", ".mkv", ".webm"];

    public async Task<string> DownloadAsync(
        Uri directMediaUri,
        string mediaFolder,
        string mediaBaseName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(directMediaUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaBaseName);

        if (directMediaUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("Trailer sources must use HTTPS.");
        }

        var extension = Path.GetExtension(directMediaUri.AbsolutePath).ToLowerInvariant();
        if (!AllowedExtensions.Contains(extension, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("The source URL must point directly to a supported video file.");
        }

        var folder = Path.GetFullPath(mediaFolder);
        if (!Directory.Exists(folder))
        {
            throw new DirectoryNotFoundException($"Media folder does not exist: {folder}");
        }

        var safeName = string.Concat(mediaBaseName.Select(character =>
            Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
        var destination = Path.Combine(folder, $"{safeName}-trailer{extension}");

        if (File.Exists(destination))
        {
            return destination;
        }

        var temporary = destination + ".download";
        try
        {
            using var response = await httpClient.GetAsync(
                directMediaUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            if (response.Content.Headers.ContentType?.MediaType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) != true)
            {
                throw new InvalidDataException("The source did not return a video content type.");
            }

            await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            }

            File.Move(temporary, destination, overwrite: false);
            return destination;
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }
}
