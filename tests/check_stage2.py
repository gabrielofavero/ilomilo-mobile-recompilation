"""Integration checks for Stage 2 using the player's supported local XAP."""
import argparse
from pathlib import Path
import sys
import tempfile
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
from prepare_game import CATALOG, PRIVATE, ROOT, digest, file_tree, load, prepare, xnb_info
import prepare_game as preparation


def check(xap):
    before = digest(xap), xap.stat().st_mtime_ns
    version = next(v for v in load(CATALOG)["versions"] if v["xapSha256"] == before[0])
    original = PRIVATE / "original-xap" / version["xapSha256"]
    published = {}
    for platform in ("desktopgl", "ios"):
        target = prepare(xap, platform, fresh=True)
        receipt = load(target / "receipt.json")
        tracked = file_tree(target)
        assert prepare(xap, platform, fresh=True) == target
        assert file_tree(target) == tracked
        assert load(target / "abi.json")["unexplained"] == 0
        assert receipt["originalReceiptSha256"] == digest(original / "receipt.json")
        assert receipt["identity"]["platform"] == platform
        assert len(list((target / "payload").rglob("*.dll"))) == 8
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

        def test_directory(base, *parts):
            if base == ROOT / "generated":
                return private_directory(Path(temp).resolve(), *parts)
            return private_directory(base, *parts)

        with patch.object(preparation, "classify", introduce_unknown), patch.object(
            preparation, "private_directory", test_directory
        ):
            try:
                prepare(xap, "desktopgl", fresh=True)
            except ValueError as error:
                assert "1 unexplained" in str(error)
            else:
                raise AssertionError("Unexpected ABI diagnostics must block publication")
        assert len(list((Path(temp) / "abi/desktopgl").glob("*.json"))) == 1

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
    print("Stage 2 integration passed for DesktopGL and iOS.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--xap", type=Path, default=ROOT / "game/ilomilo v1.2.0.0.xap")
    check(parser.parse_args().xap)
