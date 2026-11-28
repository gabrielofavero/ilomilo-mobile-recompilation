import importlib.util
from pathlib import Path
import struct
import unittest

SPEC = importlib.util.spec_from_file_location(
    "content_prepare", Path(__file__).resolve().parents[1] / "tools/content-prepare/prepare.py")
PREPARE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(PREPARE)


def xnb(readers, payload):
    table = bytearray([len(readers)])
    for name in readers:
        encoded = name.encode("utf-8")
        table.extend(bytes([len(encoded)]) + encoded + struct.pack("<i", 0))
    table.extend(b"\x00\x01")
    return b"XNBm\x05\x00" + struct.pack("<I", 10 + len(table) + len(payload)) + table + payload


class ContentPreparationTests(unittest.TestCase):
    def test_song_retarget_preserves_duration_and_updates_header_size(self):
        original = xnb([PREPARE.SONG, "Microsoft.Xna.Framework.Content.Int32Reader"],
                       b"\x09music.wma\x02" + struct.pack("<i", 12345))
        name, target, ms, data = PREPARE.rewrite_song(original, PREPARE.xnb_info(original), "test")
        self.assertEqual((name, target, ms), ("music.wma", "music.test", 12345))
        self.assertEqual(data[PREPARE.xnb_info(data)["payloadOffset"]:], b"\x0amusic.test\x02" + struct.pack("<i", 12345))

    def test_song_retarget_rejects_external_path(self):
        data = xnb([PREPARE.SONG, "Microsoft.Xna.Framework.Content.Int32Reader"],
                   b"\x0c../music.wma\x02" + struct.pack("<i", 12345))
        with self.assertRaisesRegex(ValueError, "Unexpected Song reference"):
            PREPARE.rewrite_song(data, PREPARE.xnb_info(data), "m4a")

    def test_bc1_decodes_palette_order_and_transparency(self):
        indices = 0b11_10_01_00
        opaque = PREPARE.decode_bc1(struct.pack("<HHI", 0xf800, 0x001f, indices), 4)
        self.assertEqual(tuple(opaque[:16]), (255, 0, 0, 255, 0, 0, 255, 255, 170, 0, 85, 255, 85, 0, 170, 255))
        transparent = PREPARE.decode_bc1(struct.pack("<HHI", 0x001f, 0xf800, 3), 1)
        self.assertEqual(transparent, bytes(4))

    def test_cube_preserves_face_order_and_small_mips(self):
        lengths = [128, 32, 8, 8, 8]
        payload = bytearray(struct.pack("<iii", 4, 16, 5))
        for color in (0xf800, 0x07e0, 0x001f, 0xffe0, 0xf81f, 0x07ff):
            for length in lengths:
                payload.extend(struct.pack("<i", length) + struct.pack("<HHI", color, 0, 0) * (length // 8))
        original = xnb(["Microsoft.Xna.Framework.Content.TextureCubeReader"], payload)
        converted = PREPARE.convert_cube(original)
        offset = PREPARE.xnb_info(converted)["payloadOffset"]
        self.assertEqual(struct.unpack_from("<iii", converted, offset), (0, 16, 5))
        offset += 12
        for rgba in ((255, 0, 0, 255), (0, 255, 0, 255), (0, 0, 255, 255),
                     (255, 255, 0, 255), (255, 0, 255, 255), (0, 255, 255, 255)):
            for size in (16, 8, 4, 2, 1):
                length, = struct.unpack_from("<i", converted, offset)
                self.assertEqual(length, size * size * 4)
                self.assertEqual(converted[offset + 4:offset + 4 + length], bytes(rgba) * (size * size))
                offset += 4 + length
        self.assertEqual(offset, len(converted))


if __name__ == "__main__":
    unittest.main()
