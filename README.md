# Allertrail

Automatically inventory Jellyfin movies and TV series, discover hosted trailer references, and check for eligible local trailer files during scheduled scans.

## Target

- Jellyfin Server 12.2.0
- .NET 10
- Movies and TV series (including anime when Jellyfin classifies it as Movie or Series)

## Automatic scan workflow

1. Inventory movies and series and skip media that already has a local `{MediaName}-trailer.{ext}` file.
2. Discover TMDb trailer references when a TMDb API Read Access Token is configured. Hosted YouTube/Vimeo pages remain references only and are never downloaded.
3. Check up to 10 missing media items per scan against Internet Archive.
4. Persist the last checked Jellyfin item ID and resume after it on the next run, wrapping to the beginning after the end. Repeated zero-match batches therefore do not block the rest of the library.
5. Accept only exact-title records with a compatible year and an allow-listed Creative Commons/public-domain license, containing a direct original MP4, M4V, MKV or WebM file identified as a trailer.
6. Validate HTTPS redirects, video content type and the 2 GB maximum before saving. Existing trailer files are never overwritten.

## Scan diagnostics

The dashboard history records the batch size and per-item outcomes: no archive records, no exact title match, year mismatch, no approved license, no trailer file, metadata unavailable, search failure, or download/provider error. The server log records successful downloads and exceptions.

## Source coverage and limitations

Internet Archive is currently the only automatic file source. A publicly viewable studio trailer, TMDb reference, YouTube video, or Vimeo page is not by itself permission to copy the video file. Allertrail does not scrape hosted playback streams, bypass DRM, or download from YouTube/Vimeo. This conservative source may not contain trailers for many commercial titles; the diagnostics make that coverage gap visible. Additional sources should be integrated only when they provide a stable direct-file interface and clear download rights.

## Configuration and activation

Open the Allertrail page in the Jellyfin dashboard. Configure the optional TMDb API Read Access Token, choose media types, and set the scan interval. Run **Allertrail library trailer scan** to test.

Jellyfin loads plugin assemblies during server startup. After installing an update, the new version is not active until Jellyfin restarts. Allertrail does not force a restart; wait until active viewers have finished before restarting the server.
