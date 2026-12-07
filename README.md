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
- Safe local storage for direct HTTPS video-file URLs.
- Existing trailer files are never overwritten.
- Temporary downloads are removed after failures.
- Embedded Jellyfin dashboard settings page.

## Important source limitation

TMDb's video endpoint returns hosted video references (for example, YouTube watch URLs), not downloadable MP4 files. Allertrail does not treat a watch page as a media file and does not bypass a hosting provider's restrictions. The scheduled task discovers hosted references. For YouTube, it checks the public oEmbed title and uploader metadata and rejects videos whose title does not match the library item. This is metadata verification only: YouTube does not provide a general download endpoint, and Allertrail does not extract or bypass hosted video streams. The local storage service accepts only direct HTTPS video-file URLs from sources that authorize downloading.

## Configuration

Open the Allertrail page in the Jellyfin dashboard and configure a TMDb API Read Access Token. Enable the media types to scan and choose the scan interval. Run **Allertrail library trailer scan** from Scheduled Tasks to test discovery.

The task reports inventory and TMDb discovery totals in the Jellyfin server log. A maximum of 50 TMDb lookups is performed per run to keep scans bounded and API usage controlled.
