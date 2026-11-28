#!/usr/bin/env python3
"""Prepare a verified local XAP for DesktopGL or iOS without executing game code."""

import argparse
import hashlib
import io
import json
import os
from pathlib import Path
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import zipfile

from inspect_game import ROOT, json_write, read7, read_string, sha, verify_archive, xnb_info

CATALOG = ROOT / "config/supported-versions.json"
TARGETS = ROOT / "config/preparation-targets.json"
DEFERRED = ROOT / "config/deferred-abi.json"
PRIVATE = ROOT / "private"
TOOL = ROOT / "tools/prepare-cli"

# This input uses CLR names with bracketed generic arguments and these exact assembly
# qualifiers. Other reader encodings must be handled explicitly when a release is added.
TYPE_NAME = r"[A-Za-z_][\w.+]*(?:`[0-9]+)?"
QUALIFIED = re.compile(
    rf"(?P<type>{TYPE_NAME}), (?P<assembly>[\w.]+), Version=[0-9.]+, Culture=neutral"
    r"(?:, PublicKeyToken=(?:[0-9a-f]+|null))?(?=\]|$)"
)


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def file_tree(directory):
    files = {}
    for path in sorted(directory.rglob("*")):
        if path.is_symlink() or not (path.is_file() or path.is_dir()):
            raise ValueError(f"Unexpected entry in private version: {path}")
        if path.is_file():
            files[path.relative_to(directory).as_posix()] = digest(path)
    return files


def load(path):
    return json.loads(path.read_text(encoding="utf-8"))


def private_directory(base, *parts):
    current = base.joinpath(*parts)
    if current.resolve() != current.absolute():
        raise ValueError(f"Private directory contains a symlink: {current}")
    current.mkdir(parents=True, exist_ok=True)
    return current


def publish(staging, destination, receipt):
    json_write(staging / "receipt.json", receipt)
    try:
        staging.rename(destination)
    except OSError:
        # Concurrent writers of the same immutable version must agree on every byte.
        if not destination.is_dir():
            raise
        verify_version(destination, receipt["identity"], expected=receipt)


def verify_version(destination, identity, expected=None):
    if destination.is_symlink() or (destination / "receipt.json").is_symlink():
        raise ValueError(f"Private version contains a symlink: {destination}")
    receipt = load(destination / "receipt.json")
    if receipt["identity"] != identity or (expected is not None and expected != receipt):
        raise ValueError(f"Private version receipt conflict: {destination}")
    files = file_tree(destination)
    del files["receipt.json"]
    if files != receipt["files"]:
        raise ValueError(f"Private version failed file hash verification: {destination}")
    return receipt


def snapshot(archive, version):
    parent = private_directory(PRIVATE, "original-xap")
    destination = parent / version["xapSha256"]
    identity = {"xapSha256": version["xapSha256"], "version": version["id"]}
    if destination.exists():
        verify_version(destination, identity)
        return destination / "files"
    with tempfile.TemporaryDirectory(prefix=".staging-", dir=parent) as directory:
        staging = Path(directory)
        for entry in archive.infolist():
            path = staging / "files" / entry.filename
            if entry.is_dir():
                path.mkdir(parents=True, exist_ok=True)
            else:
                path.parent.mkdir(parents=True, exist_ok=True)
                # The verified archive snapshot is read to EOF to check CRC.
                data = archive.read(entry)
                if len(data) != entry.file_size:
                    raise ValueError(f"ZIP length mismatch: {entry.filename}")
                path.write_bytes(data)
        publish(staging, destination, {"identity": identity, "files": file_tree(staging)})
    return destination / "files"


def reader_family(assembly):
    if assembly == "Microsoft.Xna.Framework" or assembly.startswith("Microsoft.Xna.Framework."):
        return "framework"
    if assembly == "mscorlib":
        return "runtime"
    if assembly in ("IloMilo", "SkinnedModel"):
        return assembly
    raise ValueError(f"Unsupported XNB reader assembly: {assembly}")


def reader_types(reader):
    root = re.match(TYPE_NAME, reader)
    if root is None:
        raise ValueError(f"Invalid XNB reader: {reader}")
    types = {(match["type"], reader_family(match["assembly"])) for match in QUALIFIED.finditer(reader)}
    if not any(name == root[0] for name, _ in types):
        if not root[0].startswith("Microsoft.Xna.Framework.Content."):
            raise ValueError(f"Unqualified custom XNB reader: {reader}")
        types.add((root[0], "framework"))
    skeleton = QUALIFIED.sub(lambda match: match["type"], reader)
    if not re.fullmatch(r"[\w.+`]+(?:\[\[[\w.+`]+\](?:,\[[\w.+`]+\])*\])?", skeleton):
        raise ValueError(f"Unsupported XNB reader syntax: {reader}")
    return types


def write7(value):
    result = bytearray()
    while value >= 128:
        result.append((value & 127) | 128)
        value >>= 7
    result.append(value)
    return bytes(result)


def rewrite_xnb(data, bindings):
    info = xnb_info(data)
    stream = io.BytesIO(data)
    stream.seek(10)
    count = read7(stream)
    table = bytearray(write7(count))
    changed = False
    for reader in info["readers"]:
        read_string(stream)
        stream.read(4)

        def replace(match):
            identity = bindings[(match["type"], reader_family(match["assembly"]))]
            return f"{match['type']}, {identity}" if identity else match[0]

        old = reader["name"]
        new = QUALIFIED.sub(replace, old)
        changed |= new != old
        encoded = new.encode("utf-8")
        table.extend(write7(len(encoded)) + encoded + struct.pack("<i", reader["version"]))
    if not changed:
        return data
    tail = stream.read()
    return data[:6] + struct.pack("<I", 10 + len(table) + len(tail)) + table + tail


def tool_environment():
    return dict(os.environ, DOTNET_CLI_HOME=str(ROOT / "out/dotnet-home"),
                DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1")


def target_files(platform, env):
    sdk = load(ROOT / "global.json")["sdk"]["version"]
    installed = subprocess.check_output(["dotnet", "--list-sdks"], text=True, cwd=ROOT, env=env)
    matches = [Path(line[len(sdk) + 2:-1]).parent for line in installed.splitlines()
               if line.startswith(f"{sdk} [") and line.endswith("]")]
    if len(matches) != 1:
        raise ValueError(f"Install the pinned .NET SDK {sdk} and put it on PATH")
    sdk_root = matches[0]
    profile = load(TARGETS)[platform]
    framework = ROOT / "out/nuget" / profile["frameworkPackage"]
    if not framework.is_file() or digest(framework) != profile["frameworkSha256"]:
        raise ValueError(f"Pinned MonoGame assembly missing or changed: {framework}. Restore its smoke host in locked mode")
    runtime_paths = []
    for entry in profile["runtimeDirectories"]:
        path = sdk_root / entry
        if path.is_file() and path.suffix == ".dll":
            runtime_paths.append((entry, path))
        elif path.is_dir():
            files = sorted(path.glob("*.dll"))
            if not files:
                raise ValueError(f"Empty managed runtime directory: {path}")
            runtime_paths.extend((f"{entry}/{file.name}", file) for file in files)
        else:
            raise ValueError(f"Missing destination runtime component: {path}")
    return profile, framework, runtime_paths


def tool_files(profile, patch_plan):
    sources = [CATALOG, TARGETS, DEFERRED, patch_plan, ROOT / "global.json", ROOT / "Directory.Build.props",
               ROOT / "NuGet.Config", ROOT / profile["packageLock"], ROOT / "tools/inspect_game.py",
               Path(__file__).resolve()]
    directories = {TOOL, ROOT / "src/Port.Analysis", ROOT / "src/Port.Prepare", ROOT / "src/Port.Bridge",
                   (ROOT / profile["bridgeProject"]).parent}
    for directory in directories:
        sources.extend(p for p in directory.iterdir()
                       if p.suffix in (".cs", ".csproj") or p.name == "packages.lock.json")
    return {p.relative_to(ROOT).as_posix(): digest(p) for p in sorted(sources)}


def classify(report, platform, xap_hash):
    policy = load(DEFERRED)
    deferred = {}
    if policy["xapSha256"] == xap_hash and platform in policy["platforms"]:
        for group in policy["groups"]:
            for key in group["diagnostics"]:
                if key in deferred:
                    raise ValueError(f"Repeated ABI deferral: {key}")
                deferred[key] = group["explanation"]
    seen = set()
    unexplained = 0
    for issue in report["issues"]:
        # Pin the entire diagnostic, including its scope and failure kind.
        key = sha(json.dumps(issue, sort_keys=True, separators=(",", ":")).encode("utf-8"))
        explanation = deferred.get(key)
        issue["diagnosticId"] = key
        issue["explanation"] = explanation
        unexplained += explanation is None
        seen.add(key)
    stale = sorted(deferred.keys() - seen)
    report["unexplained"] = unexplained
    report["staleDeferrals"] = stale
    report["status"] = "failed" if unexplained or stale else "deferred" if seen else "verified"


def prepare(xap, platform, fresh=False):
    archive, version = verify_archive(xap, load(CATALOG))
    with archive:
        return prepare_verified(archive, version, platform, fresh)


def prepare_verified(archive, version, platform, fresh):
    env = tool_environment()
    profile, framework, runtime_paths = target_files(platform, env)
    patch_plan = ROOT / "patches" / f"{version['id']}.json"
    tools = tool_files(profile, patch_plan)
    bridge_project = ROOT / profile["bridgeProject"]
    build_options = ["-c", "Release", "--nologo", "-m:1", "-nr:false",
                     "-p:UseSharedCompilation=false", "-p:RestoreLockedMode=true"]
    subprocess.run(["dotnet", "build", str(bridge_project), *build_options], cwd=ROOT, env=env, check=True)
    bridge = bridge_project.parent / "bin/Release" / profile["bridgeFramework"] / "Port.Bridge.dll"
    inputs = {
        "schemaVersion": 2, "version": version["id"], "xapSha256": version["xapSha256"],
        "platform": platform, "framework": {profile["frameworkPackage"]: digest(framework)},
        "runtime": {name: digest(path) for name, path in runtime_paths},
        "bridgeSha256": digest(bridge), "toolsAndPolicies": tools,
    }
    if tools != tool_files(profile, patch_plan):
        raise ValueError("Preparation inputs changed during bridge build; retry with stable inputs")
    key = sha(json.dumps(inputs, sort_keys=True, separators=(",", ":")).encode("utf-8"))
    parent = private_directory(PRIVATE, "prepared", platform)
    destination = parent / key
    original = snapshot(archive, version)
    if destination.exists() and not fresh:
        verify_version(destination, inputs)
        return destination

    subprocess.run(["dotnet", "build", str(TOOL), *build_options], cwd=ROOT, env=env, check=True)

    main_assemblies = version["assemblies"] | version["satelliteAssemblies"]
    for path, expected in main_assemblies.items():
        if digest(original / path) != expected:
            raise ValueError(f"Original assembly hash changed: {path}")
    original_files = sorted(p for p in original.rglob("*") if p.is_file())
    readers = set()
    for file in original_files:
        if file.suffix.lower() == ".xnb":
            for reader in xnb_info(file.read_bytes())["readers"]:
                readers.update(reader_types(reader["name"]))
    with tempfile.TemporaryDirectory(prefix=".staging-", dir=parent) as directory:
        staging = Path(directory)
        payload = staging / "payload"
        payload.mkdir()
        staged_bridge = payload / bridge.name
        shutil.copyfile(bridge, staged_bridge)
        if digest(staged_bridge) != inputs["bridgeSha256"]:
            raise ValueError("Bridge changed during staging; retry with stable inputs")
        request = staging / "request.json"
        report_path = staging / "abi.json"
        json_write(request, {
            "original": str(original), "prepared": str(payload),
            "assemblyPaths": sorted(main_assemblies), "frameworkPath": str(framework),
            "bridgePath": str(staged_bridge), "patchPlan": str(patch_plan),
            "platform": platform,
            "runtimePaths": [str(path) for _, path in runtime_paths],
            "readerTypes": [{"name": name, "family": family} for name, family in sorted(readers)],
        })
        subprocess.run(["dotnet", str(TOOL / "bin/Release/net10.0/prepare-cli.dll"),
                        "rewrite", str(request), str(report_path)], cwd=ROOT, env=env, check=True)
        request.unlink()
        report = load(report_path)
        bindings = {(b["source"]["name"], b["source"]["family"]): b["identity"] for b in report["readerBindings"]}
        for (name, family), identity in bindings.items():
            if identity is None:
                report["issues"].append({"assembly": "(XNB)", "kind": "reader-type",
                                         "reference": f"{name} [{family}]", "reason": "Reader type is absent"})
        classify(report, platform, version["xapSha256"])
        json_write(report_path, report)
        if report["status"] == "failed":
            failures = private_directory(ROOT / "generated", "abi", platform)
            with tempfile.TemporaryDirectory(prefix=".staging-", dir=failures) as temporary:
                candidate = Path(temporary) / "abi.json"
                shutil.copyfile(report_path, candidate)
                candidate.replace(failures / f"{key}.json")
            raise ValueError(f"ABI gate failed ({report['unexplained']} unexplained, "
                             f"{len(report['staleDeferrals'])} stale deferrals). "
                             f"See generated/abi/{platform}/{key}.json")
        for source in original_files:
            relative = source.relative_to(original)
            if relative.as_posix() in main_assemblies:
                continue
            target = payload / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            if source.suffix.lower() == ".xnb":
                target.write_bytes(rewrite_xnb(source.read_bytes(), bindings))
            else:
                shutil.copyfile(source, target)
        if (inputs["toolsAndPolicies"] != tool_files(profile, patch_plan) or
                inputs["framework"][profile["frameworkPackage"]] != digest(framework) or
                any(inputs["runtime"][name] != digest(path) for name, path in runtime_paths)):
            raise ValueError("Preparation inputs changed during the run; retry with stable inputs")
        receipt = {"identity": inputs, "originalReceiptSha256": digest(original.parent / "receipt.json"),
                   "files": file_tree(staging), "abiStatus": report["status"]}
        publish(staging, destination, receipt)
    return destination


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--xap", type=Path, default=ROOT / "game/ilomilo v1.2.0.0.xap")
    parser.add_argument("--platform", choices=("desktopgl", "ios"), required=True)
    parser.add_argument("--fresh", action="store_true", help="Rebuild and compare with any existing immutable version")
    args = parser.parse_args()
    try:
        destination = prepare(args.xap, args.platform, args.fresh)
        print(f"Prepared payload: {destination.relative_to(ROOT)}")
        report = load(destination / "abi.json")
        print(f"ABI status: {report['status']} ({len(report['issues'])} deferred, {report['unexplained']} unexplained)")
        return 0
    except (OSError, ValueError, KeyError, zipfile.BadZipFile, subprocess.CalledProcessError) as error:
        print(f"Preparation failed: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
