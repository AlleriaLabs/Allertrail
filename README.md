# Allertrail

Automatically inventory Jellyfin movies and TV series, discover trailer references, and manage verified local trailer files.

## Target

- Jellyfin Server 12.2.0
- .NET 10
- Movies and TV series
- Preferred quality: 1080p; fallback: 720p

## Current implementation

- Jellyfin scheduled library inventory for movies and series.
- TMDb movie and TV video lookup using each item's stored TMDb provider ID.
- A capped, paced discovery pass (up to 50 TMDb lookups per scheduled run).
- Trailer candidate normalization and official-first ranking.
- YouTube oEmbed title/uploader verification to reject mismatched videos before displaying links.
- Verified YouTube title and uploader attribution in discovered trailer results.
- Manual scheduled download task for administrator-supplied, authorized direct HTTPS video-file URLs mapped to Jellyfin item IDs.
- Safe local storage for direct HTTPS video-file URLs, with HTTPS redirect validation, video content-type checks, and a 2 GB size limit.
- Existing trailer files are never overwritten.
- Temporary downloads are removed after failures.
- Embedded Jellyfin dashboard settings page.

## Important source limitation

TMDb's video endpoint returns hosted video references (for example, YouTube watch URLs), not downloadable MP4 files. Allertrail does not treat a watch page as a media file and does not bypass a hosting provider's restrictions. The scheduled task discovers hosted references. For YouTube, it checks the public oEmbed title and uploader metadata and rejects videos whose title does not match the library item. This is metadata verification only: YouTube does not provide a general download endpoint, and Allertrail does not extract or bypass hosted video streams. The local storage service accepts only direct HTTPS video-file URLs from sources that authorize downloading. The dashboard's **Authorized direct trailer URLs** field accepts a JSON object whose keys are Jellyfin item IDs in `N` format and whose values are direct file URLs. The separate **Download authorized trailers** task downloads only those explicitly supplied files beside their matching media. The dashboard displays each discovered media item's ID to make mapping possible. No automatic YouTube/Vimeo downloading is provided. Configure mappings only for sources where you have permission to download.

Jellyfin loads plugin assemblies during server startup. After installing an update, the new version is not active until Jellyfin restarts. Allertrail does not force a restart; wait until active viewers have finished before restarting the server.

## Configuration

Open the Allertrail page in the Jellyfin dashboard and configure a TMDb API Read Access Token. Enable the media types to scan and choose the scan interval. Run **Allertrail library trailer scan** from Scheduled Tasks to test discovery.

The task reports inventory and TMDb discovery totals in the Jellyfin server log. A maximum of 50 TMDb lookups is performed per run to keep scans bounded and API usage controlled.
