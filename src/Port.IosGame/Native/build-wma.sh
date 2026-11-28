#!/bin/bash
set -euo pipefail

native=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$native/../../.." && pwd)
archive="$repo/out/deps/cache/ffmpeg-8.0.1.tar.xz"
expected=05ee0b03119b45c0bdb4df654b96802e909e0a752f72e4fe3794f487229e5a41
if [[ ! -f "$archive" ]]; then
    echo "Missing $archive. See docs/runtime/ios-game.md for the FFmpeg source download." >&2
    exit 1
fi
echo "$expected  $archive" | shasum -a 256 -c

case "$1" in
    ios-arm64) sdk=iphoneos; target=arm64-apple-ios15.0; arch=arm64 ;;
    iossimulator-arm64) sdk=iphonesimulator; target=arm64-apple-ios15.0-simulator; arch=arm64 ;;
    iossimulator-x64) sdk=iphonesimulator; target=x86_64-apple-ios15.0-simulator; arch=x86_64 ;;
    *) echo "Unsupported iOS audio target: $1" >&2; exit 1 ;;
esac

work="$repo/out/ios-wma/$1"
mkdir -p "$work"
cd "$work"
tar -xf "$archive"
mkdir -p build
cd build
sdk_root=$(xcrun --sdk "$sdk" --show-sdk-path)
clang=$(xcrun --sdk "$sdk" --find clang)
../ffmpeg-8.0.1/configure --target-os=darwin --arch="$arch" --enable-cross-compile \
    --cc="$clang" --sysroot="$sdk_root" --extra-cflags="-target $target" --extra-ldflags="-target $target" \
    --disable-autodetect --disable-everything --disable-programs --disable-doc --disable-network \
    --disable-avdevice --disable-avfilter --disable-swresample --disable-swscale --disable-x86asm \
    --enable-protocol=file --enable-demuxer=asf,wav --enable-decoder=wmav2,adpcm_ms,xma2,pcm_s16le
make -j "$(sysctl -n hw.logicalcpu 2>/dev/null || echo 4)" libavformat/libavformat.a libavcodec/libavcodec.a libavutil/libavutil.a
"$clang" -target "$target" -isysroot "$sdk_root" -I. -I../ffmpeg-8.0.1 \
    -Wall -Wextra -Werror -O2 -c "$native/wma.c" -o wma.o
xcrun --sdk "$sdk" libtool -static -o ../libIlomiloWma.tmp.a wma.o \
    libavformat/libavformat.a libavcodec/libavcodec.a libavutil/libavutil.a
mv -f ../libIlomiloWma.tmp.a ../libIlomiloWma.a
