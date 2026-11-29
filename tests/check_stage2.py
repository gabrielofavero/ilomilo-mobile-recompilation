"""Preparation and guarded rewrite checks using the player's supported local XAP."""
import argparse
from pathlib import Path
import subprocess
import sys
import tempfile
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
from prepare_game import CATALOG, PRIVATE, ROOT, digest, file_tree, load, prepare, xnb_info
import prepare_game as preparation


def check(xap, platforms):
    before = digest(xap), xap.stat().st_mtime_ns
    version = next(v for v in load(CATALOG)["versions"] if v["xapSha256"] == before[0])
    original = PRIVATE / "original-xap" / version["xapSha256"]
    published = {}
    for platform in platforms:
        target = prepare(xap, platform, fresh=True)
        receipt = load(target / "receipt.json")
        tracked = file_tree(target)
        assert prepare(xap, platform, fresh=True) == target
        assert file_tree(target) == tracked
        report = load(target / "abi.json")
        assert report["status"] == "verified" and report["issues"] == [], report["issues"]
        exit_patches = {
            "skip-main-menu-exit-button", "skip-main-menu-exit-action",
            "skip-main-menu-exit-confirmation", "skip-main-menu-back-exit",
        }
        applied_exit_patches = [site["rule"] for site in report["appliedPatches"] if site["rule"] in exit_patches]
        assert sorted(applied_exit_patches) == ([] if platform == "desktopgl" else sorted(exit_patches))
        assert len(report["appliedPatches"]) == 62 + len(applied_exit_patches)
        assert sum(site["rule"] == "make-merged-vertices-opaque" for site in report["appliedPatches"]) == 1
        assert sum(site["rule"] == "draw-splash-sprite" for site in report["appliedPatches"]) == 1
        assert sum(site["rule"] == "expand-orthographic-camera" for site in report["appliedPatches"]) == 3
        assert sum(site["rule"] == "offset-ui-clip" for site in report["appliedPatches"]) == 1
        assert receipt["originalReceiptSha256"] == digest(original / "receipt.json")
        assert receipt["identity"]["platform"] == platform
        assert len(list((target / "payload").rglob("*.dll"))) == 9
        assert receipt["identity"]["bridgeSha256"] == digest(target / "payload/Port.Bridge.dll")
        assert len(list((target / "payload").rglob("*.xnb"))) == 497
        rewritten_xnbs = 0
        for source in (original / "files").rglob("*"):
            if not source.is_file():
                continue
            relative = source.relative_to(original / "files")
            output = target / "payload" / relative
            assert output.is_file(), relative
            if source.suffix.lower() == ".xnb":
                old, new = source.read_bytes(), output.read_bytes()
                left, right = xnb_info(old), xnb_info(new)
                assert old[left["payloadOffset"]:] == new[right["payloadOffset"]:], relative
                for key in ("platform", "version", "flags", "sharedResources", "rootReaderIndex"):
                    assert left[key] == right[key], (relative, key)
                assert [r["version"] for r in left["readers"]] == [r["version"] for r in right["readers"]]
                rewritten_xnbs += old != new
            elif source.suffix.lower() != ".dll":
                assert digest(source) == digest(output), relative
        assert rewritten_xnbs > 0
        published[target] = tracked
        print(f"{platform}: {rewritten_xnbs} XNB reader tables changed, payloads and receipts verified")

    # Force an unknown diagnostic after retargeting, while a published version exists.
    classify = preparation.classify

    def introduce_unknown(report, platform, fingerprint):
        report["issues"].append({"assembly": "fixture", "kind": "type", "reference": "fixture", "reason": "unknown"})
        classify(report, platform, fingerprint)

    with tempfile.TemporaryDirectory() as temp:
        private_directory = preparation.private_directory
        guard_platform = platforms[0]

        def test_directory(base, *parts):
            if base == ROOT / "generated":
                return private_directory(Path(temp).resolve(), *parts)
            return private_directory(base, *parts)

        with patch.object(preparation, "classify", introduce_unknown), patch.object(
            preparation, "private_directory", test_directory
        ):
            try:
                prepare(xap, guard_platform, fresh=True)
            except ValueError as error:
                assert "1 unexplained" in str(error)
            else:
                raise AssertionError("Unexpected ABI diagnostics must block publication")
        assert len(list((Path(temp) / "abi" / guard_platform).glob("*.json"))) == 1

        desktop = next((target for target in published if target.parent.name == "desktopgl"), None)
        if desktop is not None:
            check_call_guards(Path(temp), original / "files", version, desktop)

        modified = Path(temp) / "modified.xap"
        modified.write_bytes(xap.read_bytes() + b"fixture")
        try:
            prepare(modified, "ios", fresh=True)
        except ValueError as error:
            assert "no exact supported fingerprint" in str(error)
        else:
            raise AssertionError("Modified XAP accepted")

    for target, tracked in published.items():
        assert file_tree(target) == tracked
    for path, expected in (version["assemblies"] | version["satelliteAssemblies"]).items():
        assert digest(original / "files" / path) == expected
    assert (digest(xap), xap.stat().st_mtime_ns) == before
    print(f"Preparation and guarded call integration passed for {', '.join(platforms)}.")


def check_call_guards(root, original, version, desktop):
    env = preparation.tool_environment()
    _, framework, runtime = preparation.target_files("desktopgl", env)
    patch_path = root / "patch.json"
    request_path = root / "request.json"
    payload = root / "rejected-payload"
    preparation.json_write(request_path, {
        "original": str(original), "prepared": str(payload),
        "assemblyPaths": sorted(version["assemblies"] | version["satelliteAssemblies"]),
        "frameworkPath": str(framework), "runtimePaths": [str(path) for _, path in runtime],
        "bridgePath": str(desktop / "payload/Port.Bridge.dll"), "patchPlan": str(patch_path),
        "readerTypes": [],
    })
    plan = ROOT / "patches" / f"{version['id']}.json"
    for guard, diagnostic in (("assembly", "assembly fingerprint mismatch"),
                              ("body", "original IL fingerprint mismatch"),
                              ("call", "call-site mismatch")):
        bad = load(plan)
        assembly = bad["assemblies"][0]
        if guard == "assembly":
            assembly["sha256"] = "0" * 64
        elif guard == "body":
            assembly["methods"][0]["ilSha256"] = "0" * 64
        else:
            assembly["methods"][0]["sites"][0]["offset"] = 0
        preparation.json_write(patch_path, bad)
        run = subprocess.run(["dotnet", str(preparation.TOOL / "bin/Release/net10.0/prepare-cli.dll"),
                              "rewrite", str(request_path), str(root / "rejected.json")],
                             capture_output=True, text=True, cwd=ROOT, env=env)
        assert run.returncode == 1 and diagnostic in run.stderr, run.stderr
        assert not payload.exists()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--xap", type=Path, default=ROOT / "game/ilomilo v1.2.0.0.xap")
    parser.add_argument("--platform", action="append", choices=("desktopgl", "ios", "android-arm64", "android-x64"),
                        help="Verify an installed preparation target. Defaults to DesktopGL and iOS.")
    args = parser.parse_args()
    check(args.xap, args.platform or ("desktopgl", "ios"))
