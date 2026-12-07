# Allertrail

Automatically inventory Jellyfin movies and TV series, discover trailer references, and download eligible local trailer files during the scheduled library scan.

## Target

- Jellyfin Server 12.2.0
- .NET 10
- Movies and TV series (including anime when Jellyfin classifies it as Movie or Series)
- Preferred quality: 1080p; fallback: 720p

## Automatic workflow

1. The scheduled library scan inventories movies and series and skips items that already have a local trailer.
2. TMDb references are discovered when a TMDb API Read Access Token is configured. YouTube metadata is checked to reject mismatches, but hosted YouTube/Vimeo pages are never downloaded.
3. For up to 10 missing items per scan, Allertrail searches Internet Archive for an exact-title record.
4. It accepts only records whose metadata declares one of the allow-listed Creative Commons licenses or public-domain status.
5. It selects a direct MP4, M4V, MKV or WebM file whose filename contains "trailer", then validates HTTPS redirects, video content type and a 2 GB maximum before saving beside the matching media item as `{MediaName}-trailer.{ext}`.
6. Existing trailer files are never overwritten; partial files are deleted after failures. Download counts and source license are written to Jellyfin's server log and scan history.

No per-item URL mapping is required. Automatic download is part of the normal scheduled scan and the **Run scan now** action.

## Source coverage and limitations

The automatic file source currently uses Internet Archive records with an explicit allow-listed open license or public-domain declaration. This is deliberately conservative: a publicly viewable studio trailer, Apple trailer asset, TMDb reference, YouTube video, or Vimeo page is not automatically permission to copy the video file. Allertrail does not scrape Apple trailer feeds, extract hosted streams, bypass DRM, or download from YouTube/Vimeo. Because the open-license archive may not contain a trailer for every commercial title, many library items will remain without a local trailer. This provider is an initial legitimate automatic source, not a guarantee of full-library coverage.

The Internet Archive record title must exactly match the Jellyfin title; when both sides provide a year, the years must be within one year. Only records with direct video files named as trailers are eligible. The task checks at most 10 missing items per scan to avoid excessive requests. More providers can be added when they offer explicit download rights and a stable direct-file interface.

## Configuration

Open the Allertrail page in the Jellyfin dashboard. Configure a TMDb API Read Access Token for hosted trailer reference discovery (optional for open-license automatic downloads), choose the media types to scan, and set the scan interval. Run **Allertrail library trailer scan** to test the workflow.

Jellyfin loads plugin assemblies during server startup. After installing an update, the new version is not active until Jellyfin restarts. Allertrail does not force a restart; wait until active viewers have finished before restarting the server.
