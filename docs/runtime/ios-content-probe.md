# Stage 5 iOS content and audio probe

The probe loads all 497 XNBs through MonoGame 3.8.6.1 using the verified, prepared game assemblies. Its content manager uses exact archive paths and rejects case collisions before MonoGame can cache them under the same key. The original iOS level reader is registered under its serialized assembly-qualified name. iOS otherwise fails to find that reader through the name in the original XNBs. The probe also resolves the original materials, textures, model tags, animation sidecar and skybox for a representative tutorial scene. [MonoGame reader registration](https://github.com/MonoGame/MonoGame/blob/v3.8.6.1/MonoGame.Framework/Content/ContentTypeReaderManager.cs)

| Content | Count | Treatment |
| --- | ---: | --- |
| Texture2D | 226 | Original bytes. MonoGame handles the phone DXT1, DXT5 and Color payloads. |
| Models | 134 | Original bytes. Four character models deserialize with the original `SkinningData` tag. |
| Level templates | 63 | Original bytes. The registered reader targets the prepared `LevelTemplate`. |
| Sound effects | 60 | Original bytes. All contain Microsoft ADPCM (tag `0x0002`) with mono or stereo data. |
| Songs | 12 | Retarget the same-case relative WMA reference to AAC-LC/M4A for iOS or Vorbis/Ogg for DesktopGL. Keep the serialized duration. |
| SpriteFont | 1 | Original bytes. The probe renders text through the loaded font. |
| Cubemap | 1 | iOS uses decoded RGBA8 faces and mips because its backend rejected the original DXT1 cubemap. DesktopGL uses the original bytes. |

All 12 inputs are WMA v2 (tag `0x0161`), 44.1 kHz stereo in ASF. The Mac diagnostic decoded all 12 to signed 16-bit PCM WAV, totaling 872.699 seconds. The conversion regenerates a continuous audio clock from sample counts to handle overlapping ASF packet timestamps. The AAC probe checks MonoGame's file-backed iOS `AVPlayer` path by observing each track's clock through seek, pause, resume and loop wrap. FFmpeg runs as a separate Mac tool during development preparation. The IPA contains the compiled probe and its runtime dependencies. On-device audio conversion for the player importer belongs to Stage 9. [FFmpeg codec documentation](https://ffmpeg.org/ffmpeg-codecs.html), [MonoGame iOS Song implementation](https://github.com/MonoGame/MonoGame/blob/v3.8.6.1/MonoGame.Framework/Platform/Media/Song.iOS.cs)

## Prepare private inputs

Use the SDK paths and workload in the [smoke host guide](../foundation/smoke-hosts.md). Run `prepare-game` separately for each destination and use the resulting version directory, which contains `receipt.json`. Python 3.12 and a local FFmpeg with the relevant encoder are required for audio conversion.

```sh
python3 tools/prepare_game.py --platform ios
python3 tools/content-prepare/prepare.py \
  --prepared "$ios_prepared_version" --ffmpeg "$(command -v ffmpeg)" \
  --probe-zip private/ios/stage5/ContentProbe.zip
```

The tool publishes private versioned content and a receipt under `private/content-prepared/`. Each conversion lists the input and output paths, hashes and formats. Use `--music original` to compare the XAP content or `--music wav` for PCM diagnosis. Use the reported content `payload` directory for DesktopGL.

```sh
dotnet build tools/content-probe -c Release -p:RestoreLockedMode=true
dotnet run --project tools/content-probe -c Release --no-build -- \
  "$desktop_content_payload" out/content-probe/desktopgl-full.json
```

The DesktopGL run checks asset loading, sound-effect states and scene readback. The iOS run additionally exercises the media playback clock for all tracks. The visual probe uses one tutorial cube and one animated character, along with their referenced material textures. It reads the full character animation bundle using the prepared game's `AnimationClip.Read` and animates the mesh through its `AnimationPlayer`.

## Recorded validation

- DesktopGL on macOS 27.2.1 ARM64 loaded 497 XNBs with the Vorbis diagnostic tracks. It verified 60 sound effects and read back the animated character, textured tutorial cube and font.
- The arm64 iPhone 17 Simulator on iOS 27.2 loaded 497 XNBs, including 484 unchanged from the XAP. All 60 sound effects returned the expected MonoGame states and all 12 AAC tracks advanced after seeking and resuming, held while paused, and wrapped at the end. The baseline WMA tracks all stalled at the initial seek. The scene rendered the character with 936 animation keyframes, the cube selected from the 77-object level template, and the font. MonoGame loaded five mips of the converted cubemap. Its process high-water mark rose from 524 MiB after content scanning to 534 MiB at the end of the music pass. The reported managed peak was 12 MiB.
- The build 4 device IPA contains an ARM64 iPhone binary and starts in Mono interpreter mode. It passed ZIP integrity, bundle identity and game-material exclusion checks. Its SHA-256 was `bb9752cac1f3ddef1a50b37e552f15cce705786c2c06a7bc88d33500b023685b`. The private input ZIP used by the Simulator was copied to the paired iPhone app container. Its SHA-256 was `54411a0eb638d1365b665267bba76f2243f2b4d74d319ac4d27ffd545e4bc410`.
- The physical iPhone 16 Pro on iOS 27.2.1 ran signed build 4. It loaded all 497 XNBs with hashes identical to the Simulator, passed all 60 sound-effect state checks, and verified seek, pause, resume and looping for all 12 AAC tracks. The render capture shows the animated character, textured tutorial cube and original font. Peak resident memory increased from 262.5 MiB after scanning to 263.7 MiB at the end of the music pass. Peak managed memory was 9.3 MiB.
- During the manual interruption check, the user heard music resume on its own. The follow-up JSON has an empty interruption event list, so the recovery evidence is the user's audible confirmation. The hardware report, capture and follow-up JSON are stored as `iphone-build4.json`, `iphone-build4.png` and `iphone-build4-interruption.json` in `out/content-probe/`.

The reports and render-target PNGs are under `out/content-probe/`. Simulator memory includes the Simulator process and graphics backend.

## Simulator and physical iPhone

```sh
export DEVELOPER_DIR=/Applications/Xcode_26.0.1.app/Contents/Developer
dotnet build tests/Port.IosContentProbe -c Release -r iossimulator-arm64 -p:RestoreLockedMode=true
xcrun simctl install booted tests/Port.IosContentProbe/bin/Release/net10.0-ios26.0/iossimulator-arm64/Port.IosContentProbe.app
probe_data=$(xcrun simctl get_app_container booted org.ilomilo.recompilation.smoke data)
cp private/ios/stage5/ContentProbe.zip "$probe_data/Documents/"
xcrun simctl launch booted org.ilomilo.recompilation.smoke
```

For the device, build the unsigned IPA at `out/builds/ios/Port.IosContentProbe.ipa` and install it through Sideloadly with the same team and final bundle identifier as the existing probe. The unsigned build is the content-free app. Stage the private ZIP separately.

```sh
dotnet build tests/Port.IosContentProbe -c Release -r ios-arm64 -p:RestoreLockedMode=true \
  -p:EnableCodeSigning=false -p:BuildIpa=true

xcrun devicectl device copy to --device "$probe_device" --domain-type appDataContainer \
  --domain-identifier "$probe_bundle" --source private/ios/stage5/ContentProbe.zip \
  --destination Documents/ContentProbe.zip
```

Open **ilomilo content probe** and keep it in the foreground while the 12 songs run. Confirm the animated character, textured cube, readable font, and audible playback. The app reports progress over the scene. The JSON records 497 content paths and hashes, each of the 60 sound-effect state checks, each music clock check, scene readback, and peak resident and managed memory. `Passed: true` covers the automated probes. Tap the scene after the checks to replay music, then trigger a real audio interruption and return to the app. Confirm sound resumes and collect the interruption and clock entries. Compare resident memory before and after the playlist and during sustained replay. Retrieve `Documents/content-probe.json` and `Documents/content-probe.png` with `devicectl device copy from`. The launch snapshots and captures belong under ignored `out/content-probe/`.

The Stage 5 physical gate passed with the build 4 report and the manual interruption check.
