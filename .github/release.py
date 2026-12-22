#!/usr/bin/env python3
"""Build the release files and the VRChat Creator Companion listing.

release.py pack OUT            write the package zip, its manifest and the release notes
release.py list MANIFESTS OUT  write index.json and index.html from the manifests of all releases
"""
import hashlib
import html
import json
import re
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
REPO = "https://github.com/Jabulba/AvatarAccessoryFitter"
SITE = "https://jabulba.github.io/AvatarAccessoryFitter"
LEFT_OUT = {"Tests", "Tests.meta"}


def pack(out):
    out.mkdir(parents=True, exist_ok=True)
    manifest = json.loads((ROOT / "package.json").read_text("utf-8"))
    name, version = manifest["name"], manifest["version"]
    notes = re.search(rf"^## {re.escape(version)}\n(.*?)(?=^## |\Z)", (ROOT / "CHANGELOG.md").read_text("utf-8"), re.M | re.S)
    if not notes:
        sys.exit(f"CHANGELOG.md has no section for {version}")
    # List the files first, or a zip inside the repository would take in itself.
    out = out.resolve()
    files = [path for path in sorted(ROOT.rglob("*")) if path.is_file() and out not in path.parents]
    file = out / f"{name}-{version}.zip"
    with zipfile.ZipFile(file, "w", zipfile.ZIP_DEFLATED) as archive:
        for path in files:
            relative = path.relative_to(ROOT)
            if relative.parts[0] not in LEFT_OUT and not any(part.startswith(".") for part in relative.parts):
                archive.write(path, relative.as_posix())
    manifest["url"] = f"{REPO}/releases/download/{version}/{file.name}"
    manifest["zipSHA256"] = hashlib.sha256(file.read_bytes()).hexdigest()
    (out / "package.json").write_text(json.dumps(manifest, indent=2) + "\n", "utf-8")
    (out / "notes.md").write_text(notes.group(1).strip() + "\n", "utf-8")
    print(version)


def listing(manifests, out):
    out.mkdir(parents=True, exist_ok=True)
    packages = {}
    for path in sorted(manifests.rglob("package.json")):
        manifest = json.loads(path.read_text("utf-8"))
        packages.setdefault(manifest["name"], {"versions": {}})["versions"][manifest["version"]] = manifest
    if not packages:
        sys.exit("No released packages found")
    index = {"name": "Avatar Accessory Fitter", "id": "com.jabulba.vpm", "url": f"{SITE}/index.json",
             "author": "Jabulba", "packages": packages}
    (out / "index.json").write_text(json.dumps(index, indent=2) + "\n", "utf-8")
    page = (Path(__file__).parent / "listing.html").read_text("utf-8")
    (out / "index.html").write_text(page.replace("{{INDEX}}", html.escape(index["url"])).replace("{{REPO}}", REPO), "utf-8")


if __name__ == "__main__":
    if len(sys.argv) == 3 and sys.argv[1] == "pack":
        pack(Path(sys.argv[2]))
    elif len(sys.argv) == 4 and sys.argv[1] == "list":
        listing(Path(sys.argv[2]), Path(sys.argv[3]))
    else:
        sys.exit(__doc__)
