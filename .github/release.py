#!/usr/bin/env python3
"""Build the release files and the VRChat Creator Companion listing.

release.py check               check that this version can be packed and that the Unity .meta files are complete
release.py pack OUT [beta]     write the package zip, its manifest and the release notes, and print the version
release.py list MANIFESTS OUT  write index.json and index.html from the manifests of all releases
"""
import hashlib
import html
import json
import re
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
REPO = "https://github.com/Jabulba/AvatarAccessoryFitter"
SITE = "https://jabulba.github.io/AvatarAccessoryFitter"
LEFT_OUT = {"Tests", "Tests.meta", "CONTRIBUTING.md", "CONTRIBUTING.md.meta"}
# A change to nothing but these does not change the tool.
INTERNAL = [".github", "Tests", "Tests.meta", "*.md", "*.md.meta", "Documentation~", "package.json"]


def git(*args):
    return subprocess.run(["git", *args], cwd=ROOT, check=True, capture_output=True, text=True).stdout


def tags(*filters):
    return git("tag", *filters).split()


def releases():
    return [tag for tag in tags() if re.fullmatch(r"\d+\.\d+\.\d+", tag)]


def log(*selection):
    """The hash, subject and body of each selected commit, oldest first."""
    entries = git("log", "--reverse", "--format=%H%x1f%s%x1f%b%x1e", *selection).split("\x1e")
    return [entry.strip("\n").split("\x1f") for entry in entries if entry.strip()]


def pulls(*selection):
    """The merge commit, number and title of each merged pull request. Bringing develop to main is not one of them."""
    for commit, subject, body in log("--merges", *selection):
        merge = re.fullmatch(r"Merge pull request #(\d+) from [^/]+/(.+)", subject)
        if merge and merge[2] != "develop":
            yield commit, int(merge[1]), body.strip().split("\n")[0]


def beta_changes():
    """Every commit since the last beta or release, with its details."""
    changes = []
    for commit, subject, body in log("--no-merges", "HEAD", "--not", *tags(), "--", ".", *(f":!{path}" for path in INTERNAL)):
        details = "\n".join(line for line in body.split("\n") if not re.match(r"[A-Z][A-Za-z-]*-[Bb]y: ", line)).strip()
        changes.append(f"### {subject}\n\n{details}".strip())
    return "\n\n".join(changes)


def release_changes():
    """The title of every pull request since the last release. The first release has nothing to compare with."""
    if not releases():
        return ""
    return "\n".join(f"- {title} (#{number})" for commit, number, title in pulls("HEAD", "--not", *releases())
                     if git("diff", "--name-only", f"{commit}^1", commit, "--", ".", *(f":!{path}" for path in INTERNAL)))


def written_notes(version):
    section = re.search(rf"^## {re.escape(version)}\n(.*?)(?=^## |\Z)", (ROOT / "CHANGELOG.md").read_text("utf-8"), re.M | re.S)
    return section.group(1).strip() if section else ""


def next_beta(version):
    if tags("--list", version):
        sys.exit(f"{version} is already released. Raise the version in package.json before making a beta.")
    beta = re.compile(re.escape(version) + r"-beta\.(\d+)")
    # Running again on the same commit repairs the listing instead of making another beta.
    here = [tag for tag in tags("--points-at", "HEAD") if beta.fullmatch(tag)]
    made = [int(match[1]) for match in map(beta.fullmatch, tags()) if match]
    return here[0] if here else f"{version}-beta.{max(made, default=0) + 1}"


def pack(out, beta=False):
    out.mkdir(parents=True, exist_ok=True)
    manifest = json.loads((ROOT / "package.json").read_text("utf-8"))
    name, version = manifest["name"], manifest["version"]
    if not re.fullmatch(r"\d+\.\d+\.\d+", version):
        sys.exit(f"The version in package.json must look like 1.2.3, not {version}. Beta numbers are added for you.")
    if beta:
        number, version = version, next_beta(version)
        manifest["version"] = version
        notes = [f"A beta of {number}. To see it in the Creator Companion, turn on **Settings → Packages → Show Pre-Release Packages**.",
                 "## Changes since the last version", beta_changes() or "Nothing changed in the package."]
    else:
        notes = [written_notes(version), release_changes()]
    notes = "\n\n".join(part for part in notes if part) or "Nothing changed in the package."
    # List the files first, or a zip inside the repository would take in itself.
    out = out.resolve()
    files = [path for path in sorted(ROOT.rglob("*")) if path.is_file() and out not in path.parents]
    file = out / f"{name}-{version}.zip"
    with zipfile.ZipFile(file, "w", zipfile.ZIP_DEFLATED) as archive:
        for path in files:
            relative = path.relative_to(ROOT)
            if relative.parts[0] not in LEFT_OUT and not any(part.startswith(".") for part in relative.parts):
                if relative.as_posix() == "package.json":
                    archive.writestr("package.json", json.dumps(manifest, indent=2) + "\n")
                else:
                    archive.write(path, relative.as_posix())
    manifest["url"] = f"{REPO}/releases/download/{version}/{file.name}"
    manifest["zipSHA256"] = hashlib.sha256(file.read_bytes()).hexdigest()
    (out / "package.json").write_text(json.dumps(manifest, indent=2) + "\n", "utf-8")
    (out / "notes.md").write_text(notes + "\n", "utf-8")
    print(version)


def check():
    with tempfile.TemporaryDirectory() as out:
        pack(Path(out))
    files = subprocess.run(["git", "ls-files", "-z"], cwd=ROOT, check=True, capture_output=True, text=True).stdout.split("\0")[:-1]
    # Unity ignores names that start with a dot or end with a tilde.
    files = [Path(file) for file in files if not any(part.startswith(".") or part.endswith("~") for part in Path(file).parts)]
    metas = {file for file in files if file.suffix == ".meta"}
    assets = {file for file in files if file.suffix != ".meta"}
    assets |= {parent for file in assets for parent in file.parents if parent.parts}
    problems = [f"{asset} has no .meta file" for asset in assets if Path(f"{asset}.meta") not in metas]
    problems += [f"{meta} belongs to no file" for meta in metas if meta.with_suffix("") not in assets]
    owners = {}
    for meta in sorted(metas):
        guid = re.search(r"^guid: ([0-9a-f]{32})$", (ROOT / meta).read_text("utf-8"), re.M)
        if not guid:
            problems.append(f"{meta} has no GUID")
        elif owners.setdefault(guid[1], meta) != meta:
            problems.append(f"{meta} has the same GUID as {owners[guid[1]]}")
    if problems:
        sys.exit("\n".join(sorted(problems)))
    print(f"{len(metas)} .meta files are complete")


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
    if sys.argv[1:] == ["check"]:
        check()
    elif len(sys.argv) in (3, 4) and sys.argv[1] == "pack" and sys.argv[3:] in ([], ["beta"]):
        pack(Path(sys.argv[2]), beta=len(sys.argv) == 4)
    elif len(sys.argv) == 4 and sys.argv[1] == "list":
        listing(Path(sys.argv[2]), Path(sys.argv[3]))
    else:
        sys.exit(__doc__)
