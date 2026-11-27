#!/usr/bin/env python3
"""Verified, read-only Stage 0 inspection. Proprietary reports stay in generated/."""
import argparse
import collections
import hashlib
import io
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import unicodedata
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
REPORT_ROOT = ROOT / "generated" / "inspection"


def sha(data):
    return hashlib.sha256(data).hexdigest()


def json_write(path, data):
    path.write_text(json.dumps(data, indent=2, ensure_ascii=True) + "\n", encoding="utf-8")


def read7(stream):
    value = 0
    for shift in range(0, 35, 7):
        byte = stream.read(1)
        if not byte:
            raise ValueError("Truncated 7-bit integer")
        value |= (byte[0] & 127) << shift
        if byte[0] < 128:
            return value
    raise ValueError("Invalid 7-bit integer")


def read_string(stream):
    length = read7(stream)
    data = stream.read(length)
    if len(data) != length:
        raise ValueError("Truncated string")
    return data.decode("utf-8")


def xnb_info(data):
    stream = io.BytesIO(data)
    if stream.read(3) != b"XNB":
        raise ValueError("Invalid XNB magic")
    platform, version, flags, size = struct.unpack("<BBBI", stream.read(7))
    if size != len(data) or flags & 0xc0:
        raise ValueError("Unexpected XNB size/compression; add an explicit supported parser")
    readers = []
    for _ in range(read7(stream)):
        readers.append({"name": read_string(stream), "version": struct.unpack("<i", stream.read(4))[0]})
    shared = read7(stream)
    root = read7(stream)
    if not 1 <= root <= len(readers):
        raise ValueError("Invalid XNB root reader index")
    return {"platform": chr(platform), "version": version, "flags": flags, "readers": readers,
            "sharedResources": shared, "rootReaderIndex": root, "rootReader": readers[root - 1]["name"].split(",")[0],
            "payloadOffset": stream.tell()}


def asf_info(data):
    # ASF Header, File Properties and Stream Properties object GUIDs, in wire order.
    header = bytes.fromhex("3026b2758e66cf11a6d900aa0062ce6c")
    file_props = bytes.fromhex("a1dcab8c47a9cf118ee400c00c205365")
    stream_props = bytes.fromhex("9107dcb7b7a9cf118ee600c00c205365")
    if data[:16] != header:
        raise ValueError("Music is not an ASF header")
    header_size, count = struct.unpack_from("<QI", data, 16)
    offset, streams, properties = 30, [], None
    for _ in range(count):
        guid = data[offset:offset + 16]
        length = struct.unpack_from("<Q", data, offset + 16)[0]
        if length < 24 or offset + length > min(header_size, len(data)):
            raise ValueError("Invalid ASF object extent")
        payload = data[offset + 24:offset + length]
        if guid == file_props:
            play, send, preroll = struct.unpack_from("<QQQ", payload, 40)
            properties = {"playDuration100ns": play, "sendDuration100ns": send, "prerollMs": preroll,
                          "durationSeconds": round(play / 10_000_000 - preroll / 1000, 6),
                          "maxBitrate": struct.unpack_from("<I", payload, 76)[0]}
        if guid == stream_props:
            type_length = struct.unpack_from("<I", payload, 40)[0]
            codec, channels, rate, byte_rate, align, bits = struct.unpack_from("<HHIIHH", payload, 54)
            streams.append({"streamTypeGuid": payload[:16].hex(), "typeDataBytes": type_length,
                            "codecTag": f"0x{codec:04x}", "channels": channels, "sampleRate": rate,
                            "averageBytesPerSecond": byte_rate, "blockAlign": align, "bitsPerSample": bits})
        offset += length
    return {"container": "ASF", "properties": properties, "streams": streams}


def level_info(data, offset):
    """Binary layout established by IloMilo.LevelDataReader::Read, 0x0600088c.

    This parses data directly; it does not invoke the original content reader.
    """
    stream = io.BytesIO(data)
    stream.seek(offset)

    def unpack(fmt):
        return struct.unpack("<" + fmt, stream.read(struct.calcsize("<" + fmt)))

    version = unpack("B")[0]
    if version != 1:
        raise ValueError(f"Unsupported level data version: {version}")
    vectors = unpack("17f")  # AABB, ambient, center, two vignette Vector4s.
    start_char, start_script = unpack("II")
    lighting = unpack("21f")  # Two directional lights and rim color.
    vignette = unpack("4f")
    setting, skybox = read_string(stream), read_string(stream)
    count = unpack("i")[0]
    if not 0 <= count <= 100000:
        raise ValueError("Invalid level object count")
    objects = []
    for _ in range(count):
        camera, next_script, fade, freeze, link, muncher_camera = unpack("II??II")
        node = read_string(stream)
        noun_freeze = unpack("?")[0]
        position = unpack("3f")
        interpolation = unpack("f")[0]
        rotation, scale = unpack("3f"), unpack("3f")
        show_once, stay = unpack("?I")
        kind, kind_id = read_string(stream), unpack("I")[0]
        child_count = unpack("i")[0]
        if not 0 <= child_count <= 100000:
            raise ValueError("Invalid level animation count")
        animations = []
        for _ in range(child_count):
            animation, child = read_string(stream), read_string(stream)
            speed, frame = unpack("ff")
            animations.append({"animation": animation, "child": child, "speed": speed, "frame": frame})
        objects.append({"type": kind, "typeId": kind_id, "node": node, "position": position, "rotation": rotation, "scale": scale,
                        "cameraScript": camera, "nextScript": next_script, "fadeToBlack": fade, "freezeGame": freeze,
                        "link": link, "muncherCameraScript": muncher_camera, "nounFreeze": noun_freeze,
                        "interpolation": interpolation, "showOnce": show_once, "timeToStay": stay, "animations": animations})
    if stream.tell() != len(data):
        raise ValueError(f"Level payload has {len(data) - stream.tell()} unparsed bytes")
    return {"version": version, "setting": setting, "skybox": skybox, "startCharacter": start_char,
            "startScript": start_script, "objectCount": count, "objectTypes": dict(sorted(collections.Counter(o["type"] for o in objects).items())),
            "objects": objects, "headerVectors": vectors, "lighting": lighting, "vignette": vignette,
            "fullyParsed": True}


def verify_archive(xap, manifest):
    with xap.open("rb") as stream:
        data = stream.read(128 * 1024 * 1024 + 1)
    if len(data) > 128 * 1024 * 1024:
        raise ValueError("XAP exceeds the supported compressed size limit")
    digest = sha(data)
    matches = [v for v in manifest["versions"] if v["xapSha256"] == digest]
    if len(matches) != 1:
        raise ValueError(f"Unsupported or modified XAP: SHA-256 {digest}; no exact supported fingerprint")
    version = matches[0]
    archive = zipfile.ZipFile(io.BytesIO(data))
    entries = archive.infolist()
    seen = set()
    destinations = {}
    for entry in entries:
        # ZipInfo normalizes Windows backslashes in filename; validate the raw
        # central-directory spelling before using its normalized view.
        name = entry.orig_filename
        path = PurePosixPath(name)
        parts = name.removesuffix("/").split("/")
        if (not name or "\\" in name or path.is_absolute()
                or any(ord(c) < 32 or c in ':<>"|?*' for c in name)
                or any(not p or p.endswith((" ", ".")) or
                       re.fullmatch(r"CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³]", p.split(".")[0], re.I)
                       for p in parts)):
            raise ValueError(f"Unsafe ZIP path: {name!r}")
        kind = (entry.external_attr >> 16) & 0o170000
        if kind not in (0, 0o040000 if entry.is_dir() else 0o100000):
            raise ValueError(f"Unsafe ZIP entry type: {name!r}")
        for i in range(1, len(parts) + 1):
            spelling = "/".join(parts[:i])
            key = unicodedata.normalize("NFC", spelling).casefold()
            is_directory = i < len(parts) or entry.is_dir()
            candidate = (spelling, is_directory)
            if destinations.setdefault(key, candidate) != candidate:
                raise ValueError(f"Duplicate/case-colliding or conflicting ZIP destination: {name!r}")
        if key in seen:
            raise ValueError(f"Duplicate/case-colliding ZIP path: {name!r}")
        seen.add(key)
        if entry.file_size > version["uncompressedBytes"]:
            raise ValueError("ZIP expansion exceeds supported input")
    actual = (len(entries), sum(e.file_size > 0 and not e.is_dir() for e in entries), sum(e.file_size for e in entries))
    expected = (version["zipEntries"], version["nonemptyFiles"], version["uncompressedBytes"])
    if actual != expected:
        raise ValueError(f"ZIP inventory mismatch: {actual}, expected {expected}")
    for name, expected_hash in (version["assemblies"] | version.get("satelliteAssemblies", {})).items():
        if sha(archive.read(name)) != expected_hash:
            raise ValueError(f"Assembly hash mismatch: {name}")
    return archive, version


CATEGORIES = {
    "lifecycle": r"PhoneApplicationService|Activated|Deactivated|Closing|OnExiting|OnActivated|OnDeactivated|IsActive|IsVisible",
    "input": r"TouchPanel|TouchCollection|Gesture|Accelerometer|GamePad|Keyboard|Mouse|InputHandler|InputManager",
    "save": r"IsolatedStorage|StorageDevice|SaveGame|LoadGame|Serialize|SaveData|BinaryWriter|BinaryReader",
    "services": r"GamerServices|Gamer::|Guide::|Achievement|Leaderboard|Marketplace|IsTrial|TrialMode|WebBrowserTask|NetworkInterface",
    "audio": r"MediaPlayer|SoundEffect|SoundBank|AudioEngine|Song|Music",
    "simulation": r"::Update|GameTime|ElapsedGameTime|TotalGameTime|IsFixedTimeStep|TargetElapsedTime",
    "camera": r"Matrix::|::(get_|set_)?(View|Projection|World)|Camera|CreateLookAt|CreatePerspective|CreateOrthographic",
    "culling": r"CullMode|RasterizerState|BoundingFrustum|BoundingSphere|BoundingBox",
    "ui": r"SpriteBatch|SpriteFont|DrawString|ScissorRectangle|UI|Gui|GUI|Hud|HUD",
    "presentation": r"RenderTarget|BackBuffer|PresentationParameters|Viewport|SetRenderTarget|GraphicsDevice::(Clear|Present)|DisplayMode|PreferredBackBuffer",
    "reflection": r"System.Type::|System.Reflection|Activator::|ContentTypeReader|ContentManager::Load|ResourceManager",
}


def callsites(metadata):
    records = {name: [] for name in CATEGORIES}
    draws = []
    matrix_accesses = []
    method_map = {m["signature"]: (a["path"], m) for a in metadata["assemblies"] for m in a["methods"]}
    graph = {}
    for assembly in metadata["assemblies"]:
        for method in assembly["methods"]:
            signature = method["signature"]
            is_draw = bool(re.search(r"::[^ :]*Draw[^ :]* ", signature))
            writes = []
            calls = []
            for ins in method["instructions"]:
                operand = ins["operand"]
                if ins["opcode"] in ("ldfld", "ldsfld", "ldflda", "ldsflda", "stfld", "stsfld") and "Microsoft.Xna.Framework.Matrix" in str(operand):
                    matrix_accesses.append({"assembly": assembly["path"], "caller": signature, "methodToken": method["token"], **ins})
                if ins["opcode"] in ("stfld", "stsfld", "stobj", "stind.ref") or ins["opcode"].startswith("stelem"):
                    writes.append(ins)
                if ins["opcode"] in ("call", "callvirt", "newobj", "ldftn", "ldvirtftn"):
                    calls.append(ins)
                    for category, pattern in CATEGORIES.items():
                        if re.search(pattern, str(operand)):
                            records[category].append({"assembly": assembly["path"], "caller": signature,
                                                      "methodToken": method["token"], **ins})
            if is_draw:
                draws.append({"assembly": assembly["path"], "method": signature, "methodToken": method["token"],
                              "directWrites": writes, "calls": calls,
                              "assessment": "Direct writes and calls only; transitive side effects require review."})
            graph[signature] = calls
    # A conservative static closure follows named local calls. Virtual dispatch and
    # delegates can reach other bodies; this is explicitly not an exhaustive proof.
    def closure(roots):
        pending, seen = list(roots), set()
        while pending:
            signature = pending.pop()
            if signature in seen or signature not in method_map:
                continue
            seen.add(signature)
            pending.extend(i["operand"] for i in graph[signature] if i["opcode"] in ("call", "callvirt"))
        return [{"assembly": method_map[s][0], "method": s, "methodToken": method_map[s][1]["token"],
                 "directFieldWrites": [i for i in method_map[s][1]["instructions"] if i["opcode"] in ("stfld", "stsfld")],
                 "calls": graph[s]} for s in sorted(seen)]
    draw_roots = [d["method"] for d in draws]
    update_roots = [s for s in method_map if "::Update " in s]
    return {"schemaVersion": 1, "selection": "Overlapping name-based candidate lists, not a reachability proof. Complete IL is in metadata.json.",
            "categories": records, "matrixFieldAccesses": matrix_accesses, "drawSideEffectCandidates": draws,
            "closureLimitations": "Named local call/callvirt targets only. Overrides, indirect calls, delegates, reflection and generic instantiations require additional review.",
            "drawCallClosure": closure(draw_roots), "updateCallClosure": closure(update_roots)}


def level_catalog(levels):
    files = []
    for level in levels:
        path = PurePosixPath(level["path"])
        group, number = path.parent.name, int(re.search(r"(\d+)$", path.stem)[1])
        if group == "tutorial":
            index = number - 1
            category = "tutorial-puzzle-candidate"
        else:
            world = int(group.removeprefix("world"))
            base = {1: 6, 2: 16, 3: 26, 4: 37, 5: 40, 6: 50, 7: 61}[world]
            index = base + number - 1
            category = "bonus-puzzle-candidate" if world in (4, 7) else "story-puzzle-candidate"
        types = level["objectTypes"]
        if types.get("TRAIN") and types.get("TRAINSEAT"):
            category = "train-finale-scene"
        if types.get("ILO") != 1 or types.get("MILO") != 1 or not types.get("CUBE"):
            raise ValueError(f"Level lacks expected character/geometry evidence: {level['path']}")
        files.append({"path": level["path"], "originalIndex": index, "category": category,
                      "objectCount": level["objectCount"], "objectTypes": types,
                      "executionStatus": "not-run"})
    if sorted(f["originalIndex"] for f in files) != list(range(63)):
        raise ValueError("Level-path mapping is incomplete or overlapping")
    return {"schemaVersion": 1, "evidence": ["IloMilo.dll 0x06000200 (path resolver)", "0x060002ee-0x060002f4 (counts)", "0x06000205-0x06000206 (index mapping)", "levels.json (parsed objects)"],
            "classification": "IL/data-based candidates. Presence, selection, unlock order and completion are not observed gameplay.",
            "counts": dict(sorted(collections.Counter(f["category"] for f in files).items())), "files": files,
            "mechanics": {kind: [f["path"] for f in files if kind in f["objectTypes"]] for kind in sorted({kind for f in files for kind in f["objectTypes"]})}}


def inspect(xap):
    manifest = json.loads((ROOT / "config/supported-versions.json").read_text())
    archive, version = verify_archive(xap, manifest)
    # Verification precedes even building the authored tool or creating report directories.
    env = dict(os.environ, DOTNET_CLI_HOME=str(ROOT / "out/dotnet-home"), DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1")
    subprocess.run(["dotnet", "build", str(ROOT / "tools/inspect_assembly"), "--nologo", "--ignore-failed-sources"], check=True, env=env, cwd=ROOT)
    if not REPORT_ROOT.resolve().is_relative_to(ROOT.resolve()):
        raise ValueError("Report directory resolves outside the workspace")
    REPORT_ROOT.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=".staging-", dir=REPORT_ROOT) as temporary:
        staging = Path(temporary)
        assets, music, levels = [], [], []
        for entry in sorted(archive.infolist(), key=lambda e: e.filename):
            if entry.is_dir():
                continue
            data = archive.read(entry)
            record = {"path": entry.filename, "bytes": len(data), "sha256": sha(data), "extension": PurePosixPath(entry.filename).suffix.lower()}
            if record["extension"] == ".xnb":
                record["xnb"] = xnb_info(data)
                if record["xnb"]["rootReader"] == "IloMilo.LevelDataReader":
                    levels.append({"path": entry.filename, "sha256": record["sha256"], **level_info(data, record["xnb"]["payloadOffset"])})
            if record["extension"] == ".wma":
                music.append({"path": entry.filename, "sha256": sha(data), **asf_info(data)})
            assets.append(record)
        app = ET.fromstring(archive.read("AppManifest.xaml"))
        phone = ET.fromstring(archive.read("WMAppManifest.xml"))
        json_write(staging / "assets.json", {"schemaVersion": 1, "files": assets})
        json_write(staging / "music.json", {"schemaVersion": 1, "files": music})
        json_write(staging / "levels.json", {"schemaVersion": 1, "readerEvidence": "IloMilo.dll 0x0600088c; SkinnedModel.dll 0x06000008", "files": levels})
        json_write(staging / "level-catalog.json", level_catalog(levels))
        subprocess.run(["dotnet", str(ROOT / "tools/inspect_assembly/bin/Debug/net10.0/inspect_assembly.dll"), str(xap), str(staging / "metadata.json"), version["xapSha256"]], check=True, cwd=ROOT, env=env)
        metadata = json.loads((staging / "metadata.json").read_text())
        json_write(staging / "callsites.json", callsites(metadata))
        readers = collections.Counter(a["xnb"]["rootReader"] for a in assets if "xnb" in a)
        satellites = [a["path"] for a in metadata["assemblies"] if a["path"].endswith(".resources.dll")]
        expected = version["expectedContent"]
        if dict(readers) != expected["rootReaders"] or sum(readers.values()) != expected["xnb"] or len(music) != expected["musicStreams"] or len(satellites) != expected["satellites"]:
            raise ValueError(f"Content inventory mismatch: readers={dict(readers)}, music={len(music)}, satellites={len(satellites)}")
        tool_files = [ROOT / "tools/inspect_game.py", ROOT / "config/supported-versions.json", *sorted((ROOT / "tools/inspect_assembly").glob("*.cs")), ROOT / "tools/inspect_assembly/inspect_assembly.csproj", ROOT / "tools/inspect_assembly/NuGet.Config", ROOT / "tools/inspect_assembly/packages.lock.json"]
        summary = {"schemaVersion": 1, "versionId": version["id"], "xapSha256": version["xapSha256"],
                   "zipEntries": version["zipEntries"], "nonemptyFiles": version["nonemptyFiles"], "uncompressedBytes": version["uncompressedBytes"],
                   "entryPoint": dict(app.attrib), "phoneManifest": {"deployment": dict(phone.attrib), "app": dict(phone.find("App").attrib)},
                   "assemblies": [{k: a[k] for k in ("path", "name", "version", "sha256", "culture")} for a in metadata["assemblies"]],
                   "satellites": satellites, "rootReaders": dict(sorted(readers.items())), "musicStreams": len(music),
                   "extensions": dict(sorted(collections.Counter(a["extension"] for a in assets).items())),
                   "tools": {str(p.relative_to(ROOT)).replace("\\", "/"): sha(p.read_bytes()) for p in tool_files}}
        json_write(staging / "summary.json", summary)
        json_write(staging / "receipt.json", {"schemaVersion": 1, "inputSha256": version["xapSha256"], "reports": {p.name: sha(p.read_bytes()) for p in sorted(staging.glob("*.json"))}})
        destination = REPORT_ROOT / version["id"]
        backup = REPORT_ROOT / (".previous-" + version["id"])
        if backup.exists():
            raise ValueError(f"Previous interrupted publication needs review: {backup}")
        if destination.exists():
            destination.rename(backup)
        try:
            staging.rename(destination)
        except OSError:
            if backup.exists():
                backup.rename(destination)
            raise
        if backup.exists():
            if not backup.resolve().is_relative_to(REPORT_ROOT.resolve()):
                raise ValueError("Backup cleanup resolves outside the report directory")
            shutil.rmtree(backup)
    print(f"Verified {version['id']}: {len(assets)} files, {sum(readers.values())} XNBs, {len(music)} music streams")
    print(f"Private inspection reports: {destination.relative_to(ROOT)}")
    return destination


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--xap", type=Path, default=ROOT / "game/ilomilo v1.2.0.0.xap")
    args = parser.parse_args()
    try:
        inspect(args.xap.resolve())
    except (OSError, ValueError, KeyError, zipfile.BadZipFile, subprocess.CalledProcessError, struct.error) as error:
        print(f"Inspection failed: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
