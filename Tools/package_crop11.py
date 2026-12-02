"""Build in an isolated Unity project and make the three Crop Defense 11 archives."""

import argparse
from hashlib import file_digest
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import subprocess
from zipfile import ZipFile, ZIP_DEFLATED


ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "Builds" / "CropDefense11"
PREFIX = "FarmCuisineDefense-CropDefense11-"
WINDOWS_ZIP = Path(os.environ.get("PIXEL2D_CROP11_WINDOWS_ZIP", OUT / (PREFIX + "Windows.zip"))).resolve()
SOURCE_DIRS = ("Assets", "Packages", "ProjectSettings")
SOURCE_FILES = (".gitignore", "README.md", "RulesGuide.ko.md", "Report.ko.md", "ArtGuide.ko.md",
                "AudioGuide.ko.md", "BuildReset.ps1")
OPTIONAL_SOURCE_FILES = ("UIGuide.ko.md", "UIArtGuide.ko.md")


def sha(path):
    with path.open("rb") as stream:
        return file_digest(stream, "sha256").hexdigest()


def write_json(path, value):
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def source_manifest():
    return {p.relative_to(ROOT).as_posix(): sha(p)
            for part in SOURCE_DIRS for p in sorted((ROOT / part).rglob("*")) if p.is_file()}


def archive(destination, files):
    destination.parent.mkdir(parents=True, exist_ok=True)
    temporary = destination.with_suffix(".zip.partial")
    with ZipFile(temporary, "w", ZIP_DEFLATED, compresslevel=3) as bundle:
        for path, name in files:
            bundle.write(path, name)
    with ZipFile(temporary) as bundle:
        if bundle.testzip() is not None:
            raise ValueError(f"CRC error in {temporary}")
    temporary.replace(destination)
    print(f"{sha(destination)}  {destination}", flush=True)


def members(directory):
    skip = {"__pycache__", "bin", "obj", ".git", "Library", "Temp", "Logs"}
    for path in sorted(directory.rglob("*")):
        local = path.relative_to(directory)
        if path.is_file() and not skip.intersection(local.parts) and all("DoNotShip" not in x for x in local.parts):
            yield path, local.as_posix()


def build(work, cache_from=None):
    if work.is_relative_to(ROOT):
        raise ValueError("Use a staging directory outside the candidate")
    project = work / "UnityProject"
    version = re.search(r"^m_EditorVersion: (.+)$", (ROOT / "ProjectSettings/ProjectVersion.txt").read_text(), re.M)[1]
    editor = Path(f"C:/Program Files/Unity/Hub/Editor/{version}/Editor/Unity.exe")
    if not editor.is_file():
        raise FileNotFoundError(editor)
    work.mkdir(parents=True, exist_ok=True)
    for part in SOURCE_DIRS:
        if (project / part).exists():
            raise FileExistsError(f"Use a fresh staging project: {project / part}")
        shutil.copytree(ROOT / part, project / part)
    source = source_manifest()
    if any(sha(project / local) != value for local, value in source.items()):
        raise ValueError("Source changed while the isolated project was being copied")
    if cache_from is not None:
        cached_project = cache_from / "UnityProject"
        if cache_from.is_relative_to(ROOT) or (cached_project / "ProjectSettings/ProjectVersion.txt").read_bytes() != (
                project / "ProjectSettings/ProjectVersion.txt").read_bytes():
            raise ValueError("Unity cache seed must be a matching isolated Editor version")
        if not re.search(r"^CROP(?:09|10|11)_BUILD_PASS ", (cache_from / "UnityBuild.log").read_text(encoding="utf-8", errors="replace"), re.M):
            raise ValueError("Unity cache seed must have completed a Crop Defense build")
        # Never seed compiled managed player files. The current source is compiled in the new project.
        (project / "Library").mkdir()
        for name in ("Artifacts", "ArtifactDB", "SourceAssetDB", "ShaderCache", "PackageCache", "PackageManager"):
            item = cached_project / "Library" / name
            if item.is_dir():
                shutil.copytree(item, project / "Library" / name)
            elif item.is_file():
                shutil.copy2(item, project / "Library" / name)
    log = work / "UnityBuild.log"
    argv = [str(editor), "-batchmode", "-quit", "-projectPath", str(project),
            "-executeMethod", "PreproductionBuild.Build", "-logFile", str(log)]
    startup = subprocess.STARTUPINFO()
    startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    startup.wShowWindow = subprocess.SW_HIDE
    write_json(work / "BuildCommand.json", {"argv": argv, "cwd": str(project)})
    subprocess.run(argv, cwd=project, startupinfo=startup, timeout=1200, check=True)
    if "CROP11_BUILD_PASS " not in log.read_text(encoding="utf-8", errors="replace"):
        raise ValueError(f"Unity build marker missing in {log}")
    if source != source_manifest():
        raise ValueError("Candidate source changed while building. Build again with current source.")
    release = project / "Build" / "Release"
    player_files = dict((name, sha(path)) for path, name in members(release))
    if not {"Honeybrook.exe", "UnityPlayer.dll", "Honeybrook_Data/boot.config"} <= player_files.keys():
        raise ValueError(f"Player incomplete in {release}")
    manifest = release / "BuildIdentity.json"
    write_json(manifest, {"editor": version, "platform": "StandaloneWindows64", "sources": source,
                          "player": player_files, "unity_build_log_sha256": sha(log)})
    archive(WINDOWS_ZIP, members(release))


def extract_windows(destination):
    destination.mkdir(parents=True, exist_ok=False)
    with ZipFile(WINDOWS_ZIP) as bundle:
        names = set(bundle.namelist())
        if len({name.casefold() for name in bundle.namelist()}) != len(bundle.namelist()) or any(
                PurePosixPath(name).is_absolute() or ".." in PurePosixPath(name).parts
                or "\\" in name or ":" in name for name in names):
            raise ValueError("Unsafe, duplicate, or absolute Windows ZIP member")
        identity = json.loads(bundle.read("BuildIdentity.json"))
        if identity["platform"] != "StandaloneWindows64" or identity["sources"] != source_manifest():
            raise ValueError("BuildIdentity does not match Windows x64 and current Unity source")
        if names != {*identity["player"], "BuildIdentity.json"}:
            raise ValueError("Player file list differs from BuildIdentity")
        bundle.extractall(destination)
    for relative, value in identity["player"].items():
        if sha(destination / relative) != value:
            raise ValueError(f"Player content hash differs: {relative}")
    player = destination / "Honeybrook.exe"
    with player.open("rb") as stream:
        if stream.read(2) != b"MZ":
            raise ValueError("Missing Windows PE header")
        stream.seek(0x3C)
        stream.seek(int.from_bytes(stream.read(4), "little"))
        if stream.read(6) != b"PE\0\0\x64\x86":
            raise ValueError("Player PE header does not declare AMD64")
    return player


def package(captures):
    if WINDOWS_ZIP.parent != OUT.resolve():
        raise ValueError("Packaging requires the candidate Windows archive")
    if captures.is_relative_to(ROOT):
        raise ValueError("Use capture evidence outside the candidate")
    from verify_crop11 import VISUAL_FILES, validate_packaged_capture

    validate_packaged_capture(captures)
    identity = json.loads((captures / "CaptureIdentity.json").read_text(encoding="utf-8"))
    os.environ.update(PIXEL2D_CANDIDATE_ID=identity["artifact_id"],
                      PIXEL2D_CANDIDATE_SHA256=identity["artifact_sha256"],
                      PIXEL2D_RULES_SHA256=identity["rules_sha256"])
    bundle = [(ROOT / name, name) for name in SOURCE_FILES]
    bundle.extend((ROOT / name, name) for name in OPTIONAL_SOURCE_FILES if (ROOT / name).is_file())
    for name in (*SOURCE_DIRS, "Tools"):
        bundle.extend((path, f"{name}/{local}") for path, local in members(ROOT / name))
    archive(OUT / (PREFIX + "Unity-Source.zip"), bundle)
    visuals = [(captures / name, name) for name in VISUAL_FILES]
    for directory in ("Videos", "game-evidence"):
        visuals.extend((path, f"{directory}/{local}") for path, local in members(captures / directory)
                       if "Frames" not in Path(local).parts)
    archive(OUT / (PREFIX + "VisualAudioEvidence.zip"), visuals)
    (OUT / "SHA256SUMS.txt").write_text("".join(f"{sha(path)}  {path.name}\n" for path in sorted(OUT.glob("*.zip"))),
                                        encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=("build", "package"))
    parser.add_argument("directory", type=Path, help="external build staging or verified capture directory")
    parser.add_argument("--cache-from", type=Path, help="reuse imported data from a separately finished isolated Crop Defense build")
    args = parser.parse_args()
    if args.action == "build":
        build(args.directory.resolve(), args.cache_from.resolve() if args.cache_from else None)
    elif args.cache_from:
        parser.error("--cache-from only applies to build")
    else:
        package(args.directory.resolve())
