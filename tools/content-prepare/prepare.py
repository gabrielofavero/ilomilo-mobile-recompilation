#!/usr/bin/env python3
"""Stage private content from a verified XAP and its verified assembly preparation."""
import argparse
import io
import json
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import tempfile
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from inspect_game import ROOT, asf_info, read7, read_string, sha, verify_archive, xnb_info
from prepare_game import CATALOG, PRIVATE, digest, file_tree, load, private_directory, publish, verify_version

SONG = "Microsoft.Xna.Framework.Content.SongReader"
CUBE = "Content/gfx/textures/skybox/rimlightmap.xnb"
MOBILE_GLES_TARGETS = ("ios", "android-x64", "android-arm64")
CONVERTED_MUSIC = {"desktopgl": "ogg", **dict.fromkeys(MOBILE_GLES_TARGETS, "m4a")}
FORMATS = {
    "wav": ("PCM signed 16-bit", ("-c:a", "pcm_s16le")),
    "m4a": ("AAC-LC in MP4", ("-c:a", "aac", "-profile:a", "aac_low", "-b:a", "160k", "-movflags", "+faststart")),
    "ogg": ("Vorbis in Ogg", ("-c:a", "libvorbis", "-q:a", "5")),
}


def decode_bc1(data, size):
    blocks = (size + 3) // 4
    if len(data) != blocks * blocks * 8:
        raise ValueError("Invalid BC1 mip size")
    pixels = bytearray(size * size * 4)

    def rgb565(color):
        r, g, b = color >> 11, (color >> 5) & 63, color & 31
        return (r << 3 | r >> 2, g << 2 | g >> 4, b << 3 | b >> 2, 255)

    for offset, (first, second, indices) in enumerate(struct.iter_unpack("<HHI", data)):
        x, y = (offset % blocks) * 4, (offset // blocks) * 4
        a, b = rgb565(first), rgb565(second)
        if first > second:
            palette = (a, b, tuple((2 * p + q) // 3 for p, q in zip(a, b)),
                       tuple((p + 2 * q) // 3 for p, q in zip(a, b)))
        else:
            palette = (a, b, tuple((p + q) // 2 for p, q in zip(a, b)), (0, 0, 0, 0))
        for row in range(min(4, size - y)):
            for col in range(min(4, size - x)):
                index = (indices >> (2 * (4 * row + col))) & 3
                pixel = 4 * ((y + row) * size + x + col)
                pixels[pixel:pixel + 4] = bytes(palette[index])
    return pixels


def convert_cube(data):
    info = xnb_info(data)
    offset = info["payloadOffset"]
    surface_format, size, levels = struct.unpack_from("<iii", data, offset)
    if (info["rootReader"], info["sharedResources"], surface_format, size, levels) != (
            "Microsoft.Xna.Framework.Content.TextureCubeReader", 0, 4, 16, 5):
        raise ValueError("Unexpected cubemap layout")
    output = bytearray(data[:offset] + struct.pack("<iii", 0, size, levels))
    stream = io.BytesIO(data)
    stream.seek(offset + 12)
    for _ in range(6):
        for level in range(levels):
            length, = struct.unpack("<i", stream.read(4))
            if length <= 0:
                raise ValueError("Invalid BC1 data length")
            image = decode_bc1(stream.read(length), size >> level)
            output.extend(struct.pack("<i", len(image)))
            output.extend(image)
    if stream.read(1):
        raise ValueError("Unexpected data after the cubemap mips")
    struct.pack_into("<I", output, 6, len(output))
    return bytes(output)


def rewrite_song(data, info, new_suffix):
    if (info["platform"], info["version"], info["flags"], info["sharedResources"]) != ("m", 5, 0, 0):
        raise ValueError("Unexpected Song XNB format")
    offset = info["payloadOffset"]
    stream = io.BytesIO(data)
    stream.seek(offset)
    name = read_string(stream)
    if Path(name).name != name or not name.endswith(".wma"):
        raise ValueError(f"Unexpected Song reference: {name!r}")
    duration_offset = stream.tell()
    index = read7(stream) - 1
    if (not 0 <= index < len(info["readers"])
            or info["readers"][index]["name"].split(",", 1)[0] != "Microsoft.Xna.Framework.Content.Int32Reader"):
        raise ValueError("Unexpected Song duration reader")
    duration, = struct.unpack("<i", stream.read(4))
    if duration <= 0 or stream.read(1):
        raise ValueError("Unexpected Song duration field")
    converted = Path(name).with_suffix("." + new_suffix).name
    encoded = converted.encode("utf-8")
    if len(encoded) >= 128:
        raise ValueError(f"Unexpected Song reference length: {converted}")
    output = bytearray(data[:offset] + bytes([len(encoded)]) + encoded + data[duration_offset:])
    struct.pack_into("<I", output, 6, len(output))
    return name, converted, duration, bytes(output)


def convert_songs(archive, root, codec, ffmpeg):
    conversions = []
    sources = {entry.filename for entry in archive.infolist() if entry.filename.endswith(".wma")}
    codec_name, encoder = FORMATS[codec]
    for song in sorted(root.glob("Content/**/*.xnb")):
        data = song.read_bytes()
        info = xnb_info(data)
        if info["rootReader"] != SONG:
            continue
        name, converted, duration, output = rewrite_song(data, info, codec)
        source = song.with_name(name)
        source_path = source.relative_to(root).as_posix()
        sources.remove(source_path)
        audio = asf_info(source.read_bytes())
        if [(s["codecTag"], s["channels"], s["sampleRate"]) for s in audio["streams"]] != [("0x0161", 2, 44100)]:
            raise ValueError(f"Unexpected WMA stream: {source_path}")
        target = song.with_name(converted)
        if target.exists():
            raise ValueError(f"Converted Song path already exists: {target}")
        # The original ASF packets can have overlapping timestamps. Preserve every
        # decoded sample and regenerate a contiguous clock from the sample count.
        subprocess.run([str(ffmpeg), "-nostdin", "-loglevel", "error", "-xerror", "-i", str(source),
                        "-map", "0:a:0", "-map_metadata", "-1", "-af", "asetpts=N/SR/TB", *encoder, str(target)], check=True)
        if target.stat().st_size == 0:
            raise ValueError(f"Empty conversion: {target}")
        conversions.append({
            "input": source_path, "inputSha256": digest(source), "inputFormat": audio,
            "output": target.relative_to(root).as_posix(), "outputSha256": digest(target),
            "outputFormat": codec_name, "outputBytes": target.stat().st_size,
            "song": song.relative_to(root).as_posix(), "songInputSha256": sha(archive.read(song.relative_to(root).as_posix())),
            "songOutputSha256": sha(output), "songDurationMs": duration,
        })
        song.write_bytes(output)
        source.unlink()
    if sources:
        raise ValueError("WMA files without matching Song XNBs: " + ", ".join(sorted(sources)))
    return conversions


def prepare(xap, prepared, requested, ffmpeg):
    with verify_archive(xap, load(CATALOG))[0] as archive:
        receipt = load(prepared / "receipt.json")
        inputs = receipt["identity"]
        platform = inputs["platform"]
        if inputs["xapSha256"] != digest(xap) or receipt["abiStatus"] != "verified":
            raise ValueError("Use a verified assembly preparation for this exact XAP")
        if platform not in CONVERTED_MUSIC:
            raise ValueError(f"Unsupported content destination: {platform}")
        verify_version(prepared, inputs)

        codec = CONVERTED_MUSIC[platform] if requested == "converted" else requested
        version = subprocess.check_output([str(ffmpeg), "-version"], text=True).splitlines()[0] if ffmpeg else None
        identity = {
            "schemaVersion": 1, "platform": platform, "xapSha256": inputs["xapSha256"],
            "assemblyReceiptSha256": digest(prepared / "receipt.json"), "music": codec,
            "ffmpeg": version, "ffmpegSha256": digest(ffmpeg) if ffmpeg else None,
            "preparerSha256": digest(Path(__file__)),
        }
        parent = private_directory(PRIVATE, "content-prepared", platform)
        key = sha(json.dumps(identity, sort_keys=True).encode("utf-8"))
        destination = parent / key
        if destination.exists():
            return destination, verify_version(destination, identity)

        with tempfile.TemporaryDirectory(prefix=".staging-", dir=parent) as path:
            staging = Path(path)
            payload = staging / "payload"
            for entry in archive.infolist():
                if entry.filename.startswith("Content/") and not entry.is_dir():
                    target = payload / entry.filename
                    target.parent.mkdir(parents=True, exist_ok=True)
                    target.write_bytes(archive.read(entry))
            for relative in receipt["files"]:
                if relative.endswith(".dll") and relative != "payload/Port.Bridge.dll":
                    target = staging / relative
                    target.parent.mkdir(parents=True, exist_ok=True)
                    shutil.copyfile(prepared / relative, target)
            conversions = [] if codec == "original" else convert_songs(archive, payload, codec, ffmpeg)
            textures = []
            if platform in MOBILE_GLES_TARGETS and codec != "original":
                cube = payload / CUBE
                converted = convert_cube(cube.read_bytes())
                textures.append({"path": CUBE, "inputSha256": sha(archive.read(CUBE)),
                                 "outputSha256": sha(converted), "inputFormat": "DXT1/BC1",
                                 "outputFormat": "RGBA8 (SurfaceFormat.Color)", "faces": 6, "mipsPerFace": 5})
                cube.write_bytes(converted)
            record = {"identity": identity, "conversions": conversions, "textures": textures, "files": file_tree(staging)}
            publish(staging, destination, record)
        return destination, record


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--xap", type=Path, default=ROOT / "game/ilomilo v1.2.0.0.xap")
    parser.add_argument("--prepared", type=Path, required=True, help="Version directory from prepare-game")
    parser.add_argument("--music", choices=("original", "converted", "wav"), default="converted")
    parser.add_argument("--ffmpeg", type=Path, help="Local FFmpeg executable for conversion")
    parser.add_argument("--probe-zip", type=Path, help="Private ZIP to replace for development staging")
    args = parser.parse_args()
    if args.music != "original" and args.ffmpeg is None:
        parser.error("--ffmpeg is required for music conversion")
    try:
        destination, receipt = prepare(args.xap, args.prepared, args.music, args.ffmpeg.resolve() if args.ffmpeg else None)
        print(f"Content payload: {destination / 'payload'}")
        print(f"Converted tracks: {len(receipt['conversions'])}")
        if args.probe_zip:
            # The archive contains local game content. Keep it under the ignored private tree.
            output = args.probe_zip.resolve()
            if not output.is_relative_to(PRIVATE.resolve()):
                raise ValueError("--probe-zip must be under private/")
            output.parent.mkdir(parents=True, exist_ok=True)
            with tempfile.TemporaryDirectory(prefix=".probe-zip-", dir=output.parent) as staging:
                staged_zip = Path(staging) / output.name
                with zipfile.ZipFile(staged_zip, "x", zipfile.ZIP_DEFLATED) as package:
                    for path in receipt["files"]:
                        package.write(destination / path, Path(path).relative_to("payload").as_posix())
                staged_zip.replace(output)
            print(f"Private probe ZIP: {output}")
        return 0
    except (OSError, ValueError, KeyError, struct.error, zipfile.BadZipFile, subprocess.CalledProcessError) as failure:
        print(f"Content preparation failed: {failure}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
