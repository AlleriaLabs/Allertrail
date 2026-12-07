# Allertrail

Automatically discover trailer references for Jellyfin movies and TV series, then manage verified local trailer files.

## Target

- Jellyfin Server 12.2.0
- .NET 10
- Movies and TV series
- Preferred quality: 1080p; fallback: 720p

## Phase 2 foundation

- TMDb movie and TV video lookup.
- Trailer candidate normalization and ranking.
- Safe local storage for direct HTTPS video-file URLs.
- Existing trailer files are never overwritten.
- Temporary downloads are removed after failures.

## Important source limitation

TMDb's video endpoint returns hosted video references (for example, YouTube watch URLs), not downloadable MP4 files. Allertrail does not treat a watch page as a media file and does not bypass a hosting provider's restrictions. A future source adapter must supply a direct, authorized video-file URL before the local storage service will accept it.

## Configuration

The plugin's settings currently hold scan preferences. TMDb API credential fields and Jellyfin library scanning integration are being added in subsequent implementation steps.
