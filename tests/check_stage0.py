"""Local-input acceptance: repeat inspection, reject changed bytes, audit ignores.

Run: python tests/check_stage0.py [--xap path]
The temporary fixture repository is isolated under ignored out/ and never commits.
"""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tools"))
import inspect_game as inspector


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--xap", type=Path, default=ROOT / "game/ilomilo v1.2.0.0.xap")
    args = parser.parse_args()
    source = args.xap.resolve()
    before = (inspector.sha(source.read_bytes()), source.stat().st_mtime_ns)
    destination = inspector.inspect(source)
    first = {p.name: p.read_bytes() for p in destination.glob("*.json")}
    inspector.inspect(source)
    second = {p.name: p.read_bytes() for p in destination.glob("*.json")}
    assert first == second, "Repeated reports differ"
    assert before == (inspector.sha(source.read_bytes()), source.stat().st_mtime_ns), "Input changed"
    receipt = json.loads(second["receipt.json"])
    for name, digest in receipt["reports"].items():
        assert inspector.sha(second[name]) == digest, f"Bad receipt hash: {name}"
    metadata = json.loads(second["metadata.json"])
    summary = json.loads(second["summary.json"])
    levels = json.loads(second["levels.json"])["files"]
    catalog = json.loads(second["level-catalog.json"])
    assert len(metadata["assemblies"]) == 8 and len(summary["satellites"]) == 5
    assert len(levels) == 63 and all(l["fullyParsed"] for l in levels)
    assert catalog["counts"] == {"bonus-puzzle-candidate": 5, "story-puzzle-candidate": 50,
                                  "train-finale-scene": 2, "tutorial-puzzle-candidate": 6}
    assert sum(m["ilSha256"] is not None for a in metadata["assemblies"] for m in a["methods"]) == 2264
    for a in metadata["assemblies"]:
        for method in a["methods"]:
            offsets = {i["offset"] for i in method["instructions"]}
            for instruction in method["instructions"]:
                if instruction["opcode"].startswith(("br", "beq", "bne", "bge", "bgt", "ble", "blt", "leave")):
                    assert instruction["operand"] in offsets, f"Bad branch in {method['signature']}"
                if instruction["opcode"] == "switch":
                    assert all(o in offsets for o in instruction["operand"])
    (ROOT / "out").mkdir(exist_ok=True)
    # Git/antivirus can briefly retain Windows directory handles after exit.
    # Such a cleanup delay must not turn completed acceptance checks into a failure.
    with tempfile.TemporaryDirectory(prefix="stage0-check-", dir=ROOT / "out", ignore_cleanup_errors=True) as temporary:
        temporary = Path(temporary)
        changed = temporary / "modified.xap"
        changed.write_bytes(source.read_bytes() + b"changed")
        result = subprocess.run([sys.executable, str(ROOT / "tools/inspect_game.py"), "--xap", str(changed)], capture_output=True, text=True)
        assert result.returncode == 1 and "Unsupported or modified XAP" in result.stderr
        assert not result.stdout.strip(), "Unsupported input reached the build step"
        assert first == {p.name: p.read_bytes() for p in destination.glob("*.json")}, "Failed inspection changed published reports"
        fixture_repo = temporary / "ignore-audit"
        fixture_repo.mkdir()
        shutil.copyfile(ROOT / ".gitignore", fixture_repo / ".gitignore")
        subprocess.run(["git", "init", "--quiet", str(fixture_repo)], check=True)
        paths = ["input.xap", "game/input.xap", "game/ilomilo-360/payload", "private/original/game.dll",
                 *["generated/inspection/version/" + name for name in second], "out/build/game.dll",
                 "tools/inspect_assembly/bin/Debug/net10.0/inspect_assembly.dll", "tools/inspect_assembly/obj/project.assets.json"]
        result = subprocess.run(["git", "-C", str(fixture_repo), "check-ignore", "--no-index", "--stdin", "-z"], input=("\0".join(paths) + "\0").encode(), capture_output=True, check=True)
        ignored = set(result.stdout.decode().rstrip("\0").split("\0"))
        assert ignored == set(paths), f"Ignore audit mismatch: missing={set(paths) - ignored}, extra={ignored - set(paths)}"
        public = ["game/README.md", "tools/inspect_game.py", "config/supported-versions.json", "docs/records/behavior-evidence.md"]
        result = subprocess.run(["git", "-C", str(fixture_repo), "check-ignore", "--no-index", "--stdin", "-z"], input=("\0".join(public) + "\0").encode(), capture_output=True)
        assert result.returncode == 1 and not result.stdout, "An authored deliverable is ignored"
    print("PASS: deterministic reports, intact input, valid IL branches, complete level parsing, modified-XAP rejection, receipt integrity and ignore rules")


if __name__ == "__main__":
    main()
