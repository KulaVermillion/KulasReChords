"""Builds the installable zip and the repo.json listing from the Release build output."""
import json, os, time, zipfile

repo = os.environ.get("GITHUB_REPOSITORY", "KulaVermillion/KulasReChords")
branch = os.environ.get("GITHUB_REF_NAME", "main")
src = "bin/Release"
files = [
    "KulasReChords.dll", "KulasReChords.json", "KulasReChords.deps.json",
    "Data/xiv_bgm_en.csv", "Data/xiv_bgm_metadata.csv", "images/icon.png",
]

with open(os.path.join(src, "KulasReChords.json"), encoding="utf-8-sig") as fh:
    manifest = json.load(fh)

base = f"https://github.com/{repo}"
download = f"{base}/releases/latest/download/latest.zip"

# Dalamud shows an installed plugin's icon from the IconUrl in the manifest inside the zip,
# so the link has to be in there as well as in repo.json.
manifest.update({
    "RepoUrl": base,
    "IconUrl": f"https://raw.githubusercontent.com/{repo}/{branch}/images/icon.png",
})

# Changelog: whatever sits under "## Unreleased" becomes this version's notes. They go into the
# manifest (the plugin installer shows them) and the GitHub release, and the heading gets the version number.
version = ".".join(manifest["AssemblyVersion"].split(".")[:3])
notes = "Maintenance update."
if os.path.exists("CHANGELOG.md"):
    with open("CHANGELOG.md", encoding="utf-8") as fh:
        text = fh.read().replace("\r\n", "\n")
    marker = "## Unreleased\n"
    start = text.find(marker)
    if start >= 0:
        body_start = start + len(marker)
        body_end = text.find("\n## ", body_start)
        if body_end < 0:
            body_end = len(text)
        body = text[body_start:body_end].strip()
        if body:
            notes = body
        today = time.strftime("%Y-%m-%d", time.gmtime())
        text = text[:body_start] + f"\n## {version} ({today})\n\n{notes}\n" + text[body_end:]
        with open("CHANGELOG.md", "w", encoding="utf-8", newline="\n") as fh:
            fh.write(text)
# The installer shows plain text, so drop the bold markers.
manifest["Changelog"] = notes.replace("**", "")

os.makedirs("bin/dist", exist_ok=True)
with open("bin/dist/notes.md", "w", encoding="utf-8", newline="\n") as fh:
    fh.write(notes + "\n")
with zipfile.ZipFile("bin/dist/latest.zip", "w", zipfile.ZIP_DEFLATED) as z:
    for f in files:
        if f == "KulasReChords.json":
            z.writestr(f, json.dumps(manifest, indent=2))
        else:
            z.write(os.path.join(src, f), f)

listing = dict(manifest)
listing.update({
    "IsHide": False,
    "IsTestingExclusive": False,
    "DownloadCount": 0,
    "LastUpdate": int(time.time()),
    "DownloadLinkInstall": download,
    "DownloadLinkTesting": download,
    "DownloadLinkUpdate": download,
})
with open("repo.json", "w", encoding="utf-8", newline="\n") as fh:
    json.dump([listing], fh, indent=2)
    fh.write("\n")

print(f"Packaged {manifest['InternalName']} {manifest['AssemblyVersion']}")
