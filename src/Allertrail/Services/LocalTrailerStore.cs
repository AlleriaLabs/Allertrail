namespace Allertrail.Services;

/// <summary>
/// Downloads a direct HTTPS video-file URL discovered from an approved trailer provider beside a media item.
/// Hosted video pages (including YouTube watch URLs) are deliberately rejected.
/// </summary>
public sealed class LocalTrailerStore(HttpClient httpClient)
{
    private const long MaximumBytes = 2L * 1024 * 1024 * 1024;
    private static readonly string[] AllowedExtensions = [".mp4", ".m4v", ".mkv", ".webm", ".mov", ".wmv", ".asf"];

    public async Task<string> DownloadAsync(
        Uri directMediaUri,
        string mediaFolder,
        string mediaBaseName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(directMediaUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaBaseName);

        ValidateDirectFileUri(directMediaUri);
        var folder = Path.GetFullPath(mediaFolder);
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException($"Media folder does not exist: {folder}");

        var safeName = string.Concat(mediaBaseName.Select(character =>
            Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
        var extension = Path.GetExtension(directMediaUri.AbsolutePath).ToLowerInvariant();
        var destination = Path.Combine(folder, $"{safeName}-trailer{extension}");
        if (File.Exists(destination)) return destination;

        var temporary = destination + ".download";
        try
        {
            using var response = await httpClient.GetAsync(
                directMediaUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var finalUri = response.RequestMessage?.RequestUri;
            if (finalUri is null || finalUri.Scheme != Uri.UriSchemeHttps)
                throw new InvalidDataException("The download redirected away from HTTPS.");
            ValidateDirectFileUri(finalUri);

            if (response.Content.Headers.ContentType?.MediaType?.StartsWith(
                    "video/", StringComparison.OrdinalIgnoreCase) != true)
                throw new InvalidDataException("The source did not return a video content type.");

            if (response.Content.Headers.ContentLength is > MaximumBytes)
                throw new InvalidDataException("The trailer exceeds the 2 GB download limit.");

            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None);
            var buffer = new byte[128 * 1024];
            long total = 0;
            while (true)
            {
                var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0) break;
                total += read;
                if (total > MaximumBytes)
                    throw new InvalidDataException("The trailer exceeds the 2 GB download limit.");
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            output.Close();
            File.Move(temporary, destination, overwrite: false);
            return destination;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static void ValidateDirectFileUri(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException("Trailer sources must be absolute HTTPS URLs without embedded credentials.");

        var extension = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        if (!AllowedExtensions.Contains(extension, StringComparer.Ordinal))
            throw new InvalidOperationException("The URL must point directly to an MP4, M4V, MKV, WebM, MOV, WMV, or ASF file.");
    }
}
