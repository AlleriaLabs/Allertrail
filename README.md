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
- Safe local storage for direct HTTPS video-file URLs.
- Existing trailer files are never overwritten.
- Temporary downloads are removed after failures.
- Embedded Jellyfin dashboard settings page.

## Important source limitation

TMDb's video endpoint returns hosted video references (for example, YouTube watch URLs), not downloadable MP4 files. Allertrail does not treat a watch page as a media file and does not bypass a hosting provider's restrictions. The current scheduled task discovers and counts hosted references; it does not download them. A future source adapter must supply a direct, authorized video-file URL before the local storage service will accept it.

## Configuration

Open the Allertrail page in the Jellyfin dashboard and configure a TMDb API Read Access Token. Enable the media types to scan and choose the scan interval. Run **Allertrail library trailer scan** from Scheduled Tasks to test discovery.

The task reports inventory and TMDb discovery totals in the Jellyfin server log. A maximum of 50 TMDb lookups is performed per run to keep scans bounded and API usage controlled.
