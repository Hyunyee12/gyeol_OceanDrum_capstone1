"""Restore the original Unity assets from the included parts."""
from pathlib import Path
import hashlib
import json

ROOT = Path(__file__).resolve().parent
manifest = json.loads((ROOT / "LargeAssets/manifest.json").read_text(encoding="utf-8"))
for item in manifest:
    destination = ROOT / item["path"]
    if destination.exists() and destination.stat().st_size == item["size"]:
        continue
    destination.parent.mkdir(parents=True, exist_ok=True)
    temporary = destination.with_name(destination.name + ".partial")
    digest = hashlib.sha256()
    with temporary.open("wb") as output:
        for part in item["parts"]:
            with (ROOT / part).open("rb") as source:
                while block := source.read(1024 * 1024):
                    output.write(block)
                    digest.update(block)
    if digest.hexdigest() != item["sha256"]:
        raise RuntimeError(f"Checksum mismatch: {destination}")
    temporary.replace(destination)
    print("Restored", item["path"])
