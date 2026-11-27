"""Authored fixtures only. Run: python -m unittest discover -s tests -v"""
import io
from pathlib import Path
import struct
import sys
import tempfile
import unittest
from unittest.mock import patch
import warnings
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
import inspect_game as inspector


class InspectionTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.xap = Path(self.temporary.name) / "fixture.xap"

    def fixture(self, entries):
        with warnings.catch_warnings():
            warnings.simplefilter("ignore", UserWarning)
            with zipfile.ZipFile(self.xap, "w") as archive:
                for name, data in entries:
                    info = zipfile.ZipInfo("placeholder")
                    info.filename = info.orig_filename = name  # Preserve malformed paths even on Windows.
                    archive.writestr(info, data)
        return {"versions": [{"id": "authored-fixture", "xapSha256": inspector.sha(self.xap.read_bytes()),
                              "zipEntries": len(entries), "nonemptyFiles": sum(bool(d) for n, d in entries if not n.endswith("/")),
                              "uncompressedBytes": sum(len(d) for n, d in entries), "assemblies": {"Fixture.dll": inspector.sha(b"authored bytes")}}]}

    def test_valid_archive_is_read_only(self):
        manifest = self.fixture([("Fixture.dll", b"authored bytes"), ("Content/", b""), ("Content/a", b"data")])
        before = self.xap.read_bytes()
        archive, version = inspector.verify_archive(self.xap, manifest)
        self.assertEqual(archive.read("Content/a"), b"data")
        self.assertEqual(self.xap.read_bytes(), before)

    def test_modified_or_unsupported_rejected(self):
        manifest = self.fixture([("Fixture.dll", b"authored bytes")])
        with self.xap.open("ab") as stream:
            stream.write(b"changed")
        with self.assertRaisesRegex(ValueError, "Unsupported or modified XAP"):
            inspector.verify_archive(self.xap, manifest)

    def test_unsupported_input_fails_before_build(self):
        self.fixture([("Fixture.dll", b"authored bytes")])
        with patch.object(inspector.subprocess, "run") as run:
            with self.assertRaisesRegex(ValueError, "Unsupported or modified XAP"):
                inspector.inspect(self.xap)
            run.assert_not_called()

    def test_unsafe_paths_rejected(self):
        for name in ("../escape", "/absolute", "C:/drive", "a\\b", "a/./b", "a//b"):
            with self.subTest(name=name):
                manifest = self.fixture([("Fixture.dll", b"authored bytes"), (name, b"bad")])
                with self.assertRaisesRegex(ValueError, "Unsafe ZIP path"):
                    inspector.verify_archive(self.xap, manifest)

    def test_duplicate_and_case_collision_rejected(self):
        for name in ("Fixture.dll", "fixture.DLL"):
            with self.subTest(name=name):
                manifest = self.fixture([("Fixture.dll", b"authored bytes"), (name, b"other")])
                with self.assertRaisesRegex(ValueError, "Duplicate/case-colliding"):
                    inspector.verify_archive(self.xap, manifest)

    def test_conflicting_prefixes_rejected(self):
        for names in (("Content/a", "content/b"), ("Content", "Content/a"),
                      ("Cafe\u0301/a", "Caf\u00e9/b")):
            with self.subTest(names=names):
                manifest = self.fixture([("Fixture.dll", b"authored bytes"), *[(name, b"data") for name in names]])
                with self.assertRaisesRegex(ValueError, "conflicting ZIP destination"):
                    inspector.verify_archive(self.xap, manifest)

    def test_zip_symlink_rejected(self):
        manifest = self.fixture([("Fixture.dll", b"authored bytes")])
        link = zipfile.ZipInfo("link")
        link.create_system = 3
        link.external_attr = 0o120777 << 16
        with zipfile.ZipFile(self.xap, "a") as archive:
            archive.writestr(link, "target")
        version = manifest["versions"][0]
        version.update(xapSha256=inspector.sha(self.xap.read_bytes()), zipEntries=2,
                       nonemptyFiles=2, uncompressedBytes=version["uncompressedBytes"] + len("target"))
        with self.assertRaisesRegex(ValueError, "Unsafe ZIP entry type"):
            inspector.verify_archive(self.xap, manifest)

    def test_missing_or_changed_assembly_rejected(self):
        manifest = self.fixture([("Fixture.dll", b"authored bytes")])
        manifest["versions"][0]["assemblies"]["Fixture.dll"] = "0" * 64
        with self.assertRaisesRegex(ValueError, "Assembly hash mismatch"):
            inspector.verify_archive(self.xap, manifest)
        manifest["versions"][0]["assemblies"] = {"Absent.dll": "0" * 64}
        with self.assertRaises(KeyError):
            inspector.verify_archive(self.xap, manifest)

    def test_declared_inventory_mismatch_rejected(self):
        for field in ("zipEntries", "nonemptyFiles", "uncompressedBytes"):
            manifest = self.fixture([("Fixture.dll", b"authored bytes")])
            manifest["versions"][0][field] += 1
            with self.subTest(field=field), self.assertRaisesRegex(ValueError, "ZIP inventory mismatch"):
                inspector.verify_archive(self.xap, manifest)

    def test_root_xnb_reader_uses_serialized_index(self):
        def string(value):
            return bytes([len(value)]) + value.encode()
        body = b"\x02" + string("UnusedReader") + struct.pack("<i", 0) + string("ActualReader") + struct.pack("<i", 0) + b"\x00\x02"
        data = b"XNBm\x05\x00" + struct.pack("<I", 10 + len(body)) + body
        result = inspector.xnb_info(data)
        self.assertEqual(result["rootReader"], "ActualReader")
        self.assertEqual(result["rootReaderIndex"], 2)

    def test_truncated_string_and_varint_rejected(self):
        for data in (b"\x80", b"\x80" * 5):
            with self.assertRaises(ValueError):
                inspector.read7(io.BytesIO(data))
        with self.assertRaisesRegex(ValueError, "Truncated string"):
            inspector.read_string(io.BytesIO(b"\x05abc"))

    def test_unknown_level_version_rejected(self):
        with self.assertRaisesRegex(ValueError, "Unsupported level data version"):
            inspector.level_info(b"\x02", 0)

    def test_level_parser_consumes_entire_payload(self):
        # An authored empty template, following the documented reader layout.
        data = b"\x01" + struct.pack("<17fII25f", *([0] * 17), 1, 0, *([0] * 25)) + b"\x00\x00" + struct.pack("<i", 0)
        self.assertTrue(inspector.level_info(data, 0)["fullyParsed"])
        with self.assertRaisesRegex(ValueError, "unparsed bytes"):
            inspector.level_info(data + b"unexpected", 0)

    def test_unrecognized_music_rejected(self):
        with self.assertRaisesRegex(ValueError, "not an ASF"):
            inspector.asf_info(b"authored invalid music")

    def test_callsites_preserve_exact_caller_and_offset(self):
        metadata = {"assemblies": [{"path": "Fixture.dll", "methods": [
            {"signature": "Fixture::Draw Void ()", "token": "0x06000001", "instructions": [
                {"offset": 0, "opcode": "stsfld", "operand": "Fixture::counter Int32", "token": "0x04000001"},
                {"offset": 5, "opcode": "call", "operand": "Fixture::View Void ()", "token": "0x06000002"}]},
            {"signature": "Fixture::View Void ()", "token": "0x06000002", "instructions": [
                {"offset": 0, "opcode": "call", "operand": "Microsoft.Xna.Framework.Matrix::CreateLookAt", "token": "0x0a000001"}]}]}]}
        report = inspector.callsites(metadata)
        self.assertEqual(len(report["drawCallClosure"]), 2)
        producer = next(r for r in report["categories"]["camera"] if "CreateLookAt" in str(r["operand"]))
        self.assertEqual(producer["methodToken"], "0x06000002")
        self.assertEqual(report["drawSideEffectCandidates"][0]["directWrites"][0]["offset"], 0)


if __name__ == "__main__":
    unittest.main()
