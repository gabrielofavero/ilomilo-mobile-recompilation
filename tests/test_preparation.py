"""Authored preparation fixtures shared by both targets."""
import json
from pathlib import Path
import struct
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
import prepare_game as preparation


class PreparationTests(unittest.TestCase):
    def test_xnb_retargeting_preserves_payload_reader_index_and_version(self):
        nested = ("Microsoft.Xna.Framework.Content.ReflectiveReader`1"
                  "[[Fixture.Nested+Enum, SkinnedModel, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null]]")
        names = ("Microsoft.Xna.Framework.Content.Int32Reader", nested)
        table = bytearray(b"\x02")
        for index, reader in enumerate(names):
            encoded = reader.encode()
            table.extend(preparation.write7(len(encoded)) + encoded + struct.pack("<i", index))
        tail = b"\x01\x02payload and shared resource"
        xnb = b"XNBm\x05\x00" + struct.pack("<I", 10 + len(table) + len(tail)) + table + tail
        self.assertEqual(preparation.reader_types(nested), {
            ("Microsoft.Xna.Framework.Content.ReflectiveReader`1", "framework"), ("Fixture.Nested+Enum", "SkinnedModel")
        })
        identity = "SkinnedModel, Version=2.0.0.0, Culture=neutral, PublicKeyToken=null"
        output = preparation.rewrite_xnb(xnb, {("Fixture.Nested+Enum", "SkinnedModel"): identity})
        metadata = preparation.xnb_info(output)
        self.assertIn(identity, metadata["readers"][1]["name"])
        self.assertEqual(metadata["readers"][1]["version"], 1)
        self.assertEqual(metadata["sharedResources"], 1)
        self.assertEqual(metadata["rootReaderIndex"], 2)
        self.assertEqual(output[metadata["payloadOffset"] - 2:], tail)

    def test_atomic_publication_rejects_nonidentical_retry(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            identity = {"platform": "fixture"}
            destination = root / "published"
            for attempt, data in enumerate((b"complete", b"complete", b"conflict")):
                staging = root / str(attempt)
                staging.mkdir()
                (staging / "payload").write_bytes(data)
                receipt = {"identity": identity, "files": preparation.file_tree(staging)}
                if attempt == 2:
                    with self.assertRaisesRegex(ValueError, "receipt conflict"):
                        preparation.publish(staging, destination, receipt)
                else:
                    preparation.publish(staging, destination, receipt)
            self.assertEqual((destination / "payload").read_bytes(), b"complete")
            (destination / "payload").write_bytes(b"corrupted")
            with self.assertRaisesRegex(ValueError, "file hash verification"):
                preparation.verify_version(destination, identity)

    def test_deferral_requires_an_exact_current_diagnostic(self):
        issue = {"assembly": "fixture.dll", "kind": "type", "reference": "Fixture", "reason": "Missing"}
        key = preparation.sha(json.dumps(issue, sort_keys=True, separators=(",", ":")).encode("utf-8"))
        policy = {"xapSha256": "fixture", "platforms": ["ios"],
                  "groups": [{"diagnostics": [key], "explanation": "Authored fixture"}]}
        with patch.object(preparation, "load", return_value=policy):
            expected = {"issues": [issue.copy()]}
            preparation.classify(expected, "ios", "fixture")
            self.assertEqual(expected["status"], "deferred")
            self.assertEqual(expected["unexplained"], 0)

            changed = {"issues": [issue | {"kind": "method"}]}
            preparation.classify(changed, "ios", "fixture")
            self.assertEqual(changed["status"], "failed")
            self.assertEqual(changed["unexplained"], 1)
            self.assertEqual(changed["staleDeferrals"], [key])


if __name__ == "__main__":
    unittest.main()
