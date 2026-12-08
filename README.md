# Allertrail

Automatically inventory Jellyfin movies and TV series, discover hosted trailer references, and check for eligible local trailer files during scheduled scans.

## Target

- Jellyfin Server 12.2.0
- .NET 10
- Movies and TV series (including anime when Jellyfin classifies it as Movie or Series)

## Automatic scan workflow

1. Inventory movies and series and skip media that already has a local `{MediaName}-trailer.{ext}` file.
2. Discover TMDb trailer references when a TMDb API Read Access Token is configured. Hosted YouTube/Vimeo pages remain references only and are never downloaded.
3. Check up to 10 missing media items per scan against HD-Trailers.net first for movies, preferring the configured 1080p/720p resolutions and following only the site's published direct-file links. TV series continue to use the open-license source.
4. Persist the last checked Jellyfin item ID and resume after it on the next run, wrapping to the beginning after the end. Repeated zero-match batches therefore do not block the rest of the library.
5. For HD-Trailers.net, require an exact title-page match and a direct HTTPS video-file URL linked for 1080p, 720p or 480p. If no usable movie trailer is available there, fall back to Internet Archive and require an exact-title record, compatible year, approved Creative Commons/public-domain license, and a direct original trailer file.
6. Validate HTTPS redirects, video content type, allowed video extensions and the 2 GB maximum before saving. Existing trailer files are never overwritten.

## Scan diagnostics

The dashboard history records the batch size and per-item outcomes from HD-Trailers.net and Internet Archive, including unavailable title pages, missing direct download links, unsupported formats, license failures and download errors. The server log records successful downloads and exceptions.

## Source coverage and limitations

HD-Trailers.net is the primary movie source and publishes resolution-specific download links on its movie pages. Availability depends on the upstream file host: stale links or providers that no longer serve the file will be reported as download failures. Internet Archive remains the fallback for titles with an eligible open-license trailer. TMDb/YouTube references remain useful for discovery, but Allertrail does not scrape hosted playback streams, bypass DRM, or download YouTube/Vimeo pages.

## Configuration and activation

Open the Allertrail page in the Jellyfin dashboard. Configure the optional TMDb API Read Access Token, choose media types, and set the scan interval. Run **Allertrail library trailer scan** to test.

Jellyfin loads plugin assemblies during server startup. After installing an update, the new version is not active until Jellyfin restarts. Allertrail does not force a restart; wait until active viewers have finished before restarting the server.
