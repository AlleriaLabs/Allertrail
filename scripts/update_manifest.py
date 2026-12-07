#!/usr/bin/env python3
"""Update the Jellyfin plugin manifest checksum from the exact release ZIP."""
import hashlib
import json
import os
import sys
from datetime import datetime, timezone
from pathlib import Path

if len(sys.argv) != 2:
    raise SystemExit("Usage: update_manifest.py <version>")

version = sys.argv[1]
package_path = Path("Allertrail-Jellyfin-12.zip")
manifest_path = Path("manifest.json")
if not package_path.is_file():
    raise SystemExit(f"Package not found: {package_path}")

checksum = hashlib.md5(package_path.read_bytes()).hexdigest()
manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
plugin = next(
    (item for item in manifest if item.get("guid") == "c5f4a35a-84d0-4c65-93d8-8f9aab4a1f21"),
    None,
)
if plugin is None:
    raise SystemExit("Allertrail GUID was not found in manifest.json")

release = next((item for item in plugin.get("versions", []) if item.get("version") == version), None)
if release is None:
    release = {
        "version": version,
        "changelog": "Adds automatic scheduled trailer downloads from exact-title Internet Archive records with allow-listed open licenses, direct video-file validation, and local duplicate protection.",
        "targetAbi": "12.0.0.0",
        "sourceUrl": f"https://github.com/AlleriaLabs/Allertrail/releases/download/v{version}/Allertrail-Jellyfin-12.zip",
    }
    plugin.setdefault("versions", []).insert(0, release)

release["checksum"] = checksum
release["timestamp"] = datetime.now(timezone.utc).isoformat(timespec="seconds").replace("+00:00", "Z")
manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
print(f"Updated Allertrail {version} checksum: {checksum}")
