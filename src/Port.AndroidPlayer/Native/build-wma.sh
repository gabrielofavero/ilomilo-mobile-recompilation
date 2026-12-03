#!/bin/bash
set -euo pipefail

native=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$native/../../.." && pwd)
archive="$repo/out/deps/cache/ffmpeg-8.0.1.tar.xz"
expected=05ee0b03119b45c0bdb4df654b96802e909e0a752f72e4fe3794f487229e5a41
if [[ ! -f "$archive" ]]; then
    echo "Missing $archive. See docs/runtime/android-game.md for the FFmpeg source download." >&2
    exit 1
fi
if command -v sha256sum >/dev/null; then
    echo "$expected  $archive" | sha256sum -c
else
    echo "$expected  $archive" | shasum -a 256 -c
fi

case "${1:-}" in
    android-arm64) arch=aarch64; abi=arm64-v8a ;;
    android-x64) arch=x86_64; abi=x86_64 ;;
    *) echo "Pass android-arm64 or android-x64." >&2; exit 1 ;;
esac
case "$(uname -s)" in
    Darwin) host=darwin-x86_64; exe=; host_cc=clang ;;
    Linux) host=linux-x86_64; exe=; host_cc=cc ;;
    MINGW*|MSYS*) host=windows-x86_64; exe=.exe; host_cc=clang ;;
    *) echo "Use a host supported by the Android NDK." >&2; exit 1 ;;
esac
ndk="${ANDROID_NDK_HOME:?Set ANDROID_NDK_HOME to the Android NDK directory}"
bin="$(cd "$ndk/toolchains/llvm/prebuilt/$host/bin" && pwd)"
clang="$bin/clang$exe"
target="$arch-linux-android24"
work="$repo/out/android-wma/$1"
mkdir -p "$work/build" "$work/$abi"
if [[ ! -f "$work/ffmpeg-$expected.extracted" ]]; then
    tar -xf "$archive" -C "$work"
    touch "$work/ffmpeg-$expected.extracted"
fi
cd "$work/build"

../ffmpeg-8.0.1/configure --target-os=android --arch="$arch" --enable-cross-compile \
    --host-cc="$host_cc" \
    --cc="$clang --target=$target" --ar="$bin/llvm-ar$exe" --ranlib="$bin/llvm-ranlib$exe" \
    --nm="$bin/llvm-nm$exe" --strip="$bin/llvm-strip$exe" \
    --enable-pic --disable-autodetect --disable-everything --disable-programs --disable-doc --disable-network \
    --disable-avdevice --disable-avfilter --disable-swscale --disable-x86asm \
    --enable-protocol=file --enable-demuxer=asf,wav --enable-decoder=wmav2,adpcm_ms,xma2,pcm_s16le
make -j "${JOBS:-4}" libavformat/libavformat.a libavcodec/libavcodec.a libswresample/libswresample.a libavutil/libavutil.a
"$clang" --target="$target" -fPIC -shared -Wl,-z,max-page-size=16384 -Wl,--exclude-libs,ALL -Wl,--no-undefined \
    -I. -I../ffmpeg-8.0.1 -Wall -Wextra -Werror -O2 "$native/wma.c" \
    libavformat/libavformat.a libavcodec/libavcodec.a libswresample/libswresample.a libavutil/libavutil.a \
    -lm -o "../$abi/libIlomiloWma.tmp.so"
mv -f "../$abi/libIlomiloWma.tmp.so" "../$abi/libIlomiloWma.so"
