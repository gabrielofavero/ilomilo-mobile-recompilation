# iOS original game host

The iOS host runs the prepared `WPGame.Game1` under the Mono interpreter. The host uses the original update, draw, menu and level code. Offline sessions use the full-game edition by default and follow the original level progression. The same host code runs on DesktopGL with the original mouse and keyboard paths. The gameplay app appears as **ilomilo** and uses the bundle identifier `org.ilomilo.recompilation`.

The iOS port closed on 2026-11-28 with the maintainer's acceptance of gameplay stability, performance, and thermals. [iOS port closeout](../plans/finished/2026-11-19-ios-port.md#closeout)

## Prepare and run

Use the pinned .NET and Xcode toolchain from the [smoke host guide](../foundation/smoke-hosts.md). Download the FFmpeg source archive once on the build machine. The build checks the archive hash and compiles the ASF and WAV demuxers and the WMA v2, MS ADPCM, PCM, and XMA2 decoders for the selected iOS target. The app uses AudioToolbox to write AAC from the phone WMA, Apple Lossless from donor music, and PCM for donor effects. The decoder configuration is in `src/Port.IosGame/Native/build-wma.sh`, and the app bundle includes FFmpeg’s LGPL 2.1 license. [FFmpeg source releases](https://ffmpeg.org/releases/)

```sh
export DEVELOPER_DIR=/Applications/Xcode.app/Contents/Developer
mkdir -p out/deps/cache
curl -fL https://ffmpeg.org/releases/ffmpeg-8.0.1.tar.xz \
  -o out/deps/cache/ffmpeg-8.0.1.tar.xz
```

In PowerShell on macOS, run the dev command from the repository root.

```powershell
. ./dev.ps1
build-ios
```

Use `-NoRestore` when the project's locked dependencies are already restored and you need an offline build. The command checks the Xcode version by default. Use `-SkipXcodeVersionCheck` to opt out for a local build with a different Xcode version.

With the pinned `dotnet` on your shell path, you can also build the project directly.

```sh
dotnet build src/Port.IosGame -c Release -r ios-arm64 -p:RestoreLockedMode=true \
  -p:EnableCodeSigning=false -p:BuildIpa=true
```

The Release build writes the unsigned device package to `out/builds/ios/ilomilo.ipa`. Sign and install it through the existing Sideloadly workflow. [iOS installation](../foundation/smoke-hosts.md#ios-arm64)

## First-launch import

Tap **Choose XAP** to select the verified ilomilo v1.2.0.0 XAP in Files. **Choose Textures** accepts one optional ilomilo Plus PC ZIP, Xbox 360 base package, or Xbox 360 Autumn Tale package. You can choose the files in either order. Tap **Begin Import** once the XAP is selected. The app verifies the input packages and leaves the original files where you chose them.

The importer rotates between portrait and landscape. Files opens full-screen and the buttons stack when space is limited. Gameplay starts in landscape and supports both landscape orientations.

To use the startup scan, put one `.xap` and any optional packages directly in **Files → On My iPhone** or **On My iPad → ilomilo**, then open the app. If it was already running, close and reopen it. You can also copy the XAP into Documents via Xcode.

```sh
xcrun devicectl device copy to --device "$game_device" --domain-type appDataContainer \
  --domain-identifier "$game_bundle" --source 'game/ilomilo v1.2.0.0.xap' \
  --destination Documents/Import.xap
```

The app rewrites the assemblies for its bundled runtime, extracts the content, and converts the music and cubemap. After a folder scan import, choose **Keep XAP** or **Delete XAP** to start the game.

Later launches reuse the prepared files under Application Support. `Documents/game.log` records `new XAP import` on the first launch and `cached XAP` on later launches. Existing installations can still open content already staged by an older build.

Saves are in **Files → On My iPhone or iPad → ilomilo → Saves**. On the first launch after updating, ilomilo copies valid saves from its old Application Support directory and preserves the originals. A valid save already in Documents takes priority. To transfer progress, close the game on both devices, then copy the `Saves` folder to the destination's corresponding location. Keep a copy of the destination folder if you want to retain its progress. Device settings such as the frame rate limit and Quest display mode are stored separately.

Put the verified ilomilo Plus PC ZIP, Xbox 360 base package, or Xbox 360 Autumn Tale package in the same Files folder to add optional upgrades. On a fresh install, the first XAP import automatically applies every available supported upgrade. On an existing install, the app silently checks for missing upgrades before starting the game. If the app finds an upgrade, tap **Import** to apply it or **Not Now** to play with your installed assets. A donor left in the folder can be offered again. Imported assets survive removal of their source files. [Enhanced assets plan](../plans/finished/2026-11-27-optional-enhanced-textures.md)

The Windows ZIP supplies 41 textures, six songs, and eight sound effects. The Xbox 360 base package supplies 33 textures, six songs, and the same eight effects. Autumn Tale adds two textures and the Autumn Attic track. The Windows ZIP has six 128×128 achievement icons. If multiple donors offer the same upgrade before it is installed, the Windows ZIP takes priority. Previously imported songs remain available after updating the app or removing the donor files.

Build 22 preserves Ilo and Milo's original phone faces in the 512×512 PC and Xbox character textures. Existing imports receive the same repair at startup from the cached textures and prepared phone content.

Build 25 resamples the PC and Xbox skybox faces into the phone atlas to remove streaking from the earlier import. Existing sky imports are rebuilt from their cached textures. The more visible weave and different colors are part of the PC and Xbox sky artwork.

The app plays Apple Lossless music and PCM effects through the existing game assets. The import prompt lists the number of textures, songs, and effects available. [Enhanced asset catalog](../../config/enhanced-assets.json)

For a simulator build, use the normal SDK output path.

```sh
dotnet build src/Port.IosGame -c Release -r iossimulator-arm64 -p:RestoreLockedMode=true
xcrun simctl install booted src/Port.IosGame/bin/Release/net10.0-ios26.0/iossimulator-arm64/Port.IosGame.app
sim_data=$(xcrun simctl get_app_container booted org.ilomilo.recompilation data)
cp 'game/ilomilo v1.2.0.0.xap' "$sim_data/Documents/Import.xap"
xcrun simctl launch --terminate-running-process booted org.ilomilo.recompilation
```

On DesktopGL, prepare the `desktopgl` target and pass its version directory to the same content preparation tool. Pass the resulting content `payload` directory to the runner. The runner stores saves in the user's `Documents/ilomilo/Saves/` folder. Use the same log path as before the update so the runner can find and copy saves from the old `Saves/` directory beside the log.

```sh
dotnet build tools/game-runner -c Release -p:RestoreLockedMode=true
dotnet run --project tools/game-runner -c Release --no-build -- \
  "$desktop_content_payload" out/stage6/desktop.log
```

## Presentation diagnostic

**Options → FPS limit** cycles through **30**, **60**, **120** and **unlocked**. The default is **unlocked** and the selection is saved on the device. **Audio** opens the sound effects and music volume sliders. The game requests the selected rate through iOS display timing, with higher rates available on ProMotion displays. `Documents/game.log` reports the average rendered FPS every five seconds of play. [Apple ProMotion refresh rates](https://developer.apple.com/documentation/quartzcore/optimizing-iphone-and-ipad-apps-to-support-promotion-displays)

The iOS host renders at the viewport’s native pixel resolution for every installation, including XAP-only imports. Wider displays extend the world horizontally, while taller displays extend it vertically. The camera and its visibility bounds expand together. The original 800×480 UI is centered at the same uniform scale, and touch positions map back into that layout. Create an empty `Documents/ProbePresentation` file before launch on iOS, or pass a third argument such as `out/stage6/presentation` to the DesktopGL runner. The next launch captures one original draw with a small view offset at the world effect setters. The capture records the render surface, viewport, requested update interval, update count during that draw and the effect types that received the override. The Stage 0 findings still apply to any future stereo work, including draw-side state writes and cached camera/effect values. [Behavior evidence](../records/behavior-evidence.md#future-stereo-risks-established-now)

## Validation

- Build 29 packages the unsigned iOS 1.0 importer for ARM64. The IPA passed the archive and bundle audit. Offline checks with the bundled iOS assemblies passed XAP and donor selection, invalid-file recovery, Documents import, AAC and enhanced audio conversion, and cached reload. The full-screen Files picker and rotation still need on-device validation. [Build 29 validation](../../out/ios-game-device-validation.log)
- Build 22 passed file-based checks for fresh PC and Xbox texture imports and for repair of both faces from an older cache after removing the PC ZIP. The save and the other imported textures survived the repair. The unsigned ARM64 IPA passed package validation. On-device rendering of the repaired faces remains to be checked. [Build 22 validation](../../out/ios-game-device-validation.log)
- Build 19 passed the iPhone 17 Simulator startup matrix, including first import, native prompt choices, a failed write and retry, and donor removal. The game opened the upgraded Ilo and Milo textures and all six enhanced song references. The corrected skybox atlas passed a replay of **Meet Up** at 2622×1206. The unsigned ARM64 IPA passed archive and bundle checks. Its SHA-256 is `83ef785e1c479c4a85bbae0a8009cde54db73ecf6012de74de286cb27aedc779`. [Simulator matrix](../../out/ios-enhanced-textures/matrix.log) · [Enhanced level](../../out/ios-enhanced-textures/cases/final-gameplay-5.png)
- Build 18 passed the local donor import matrix with the verified PC and Xbox packages, including equivalent XNB output, incremental import, reload after source removal, and recovery after a failed write. The unsigned ARM64 IPA passed archive and bundle metadata checks. Its SHA-256 is `027c7424905827bbf483de4cad148569bcb327139b23ebbc1cb2cbb9f183ce70`. Native prompt and rendering verification are pending.
- Build 17 passed the Retry flow on the iPhone 17 Simulator. The test opened with no XAP, staged one while the app was running, reactivated the app and tapped **Retry**. The same session reached the delete prompt and then the title screen. Captures and UI test results are under `out/ios-xap-retry/`. The unsigned ARM64 IPA SHA-256 is `33a2431a41ef3ceefb88da7612447bce091d50a8d9020c2594702c7907ec4c4c`.
- Build 16 passed both native alert choices on the iPhone 17 Simulator. **Keep XAP** preserved the source byte for byte. **Delete XAP** removed it and left the prepared import available for a cold relaunch. Logs and UI test results are under `out/ios-xap-prompt/`. The unsigned ARM64 IPA SHA-256 is `de01747408dbcca4c5084e7e6d0d091a2e37ea0c026567b14eb4ecf131abe0ee`.
- Build 15 reached the title on a clean iPhone 17 Simulator running iOS 26.0 after importing the original XAP. The import published 925 files and applied 65 guarded patches. The eight assemblies and 905 non-audio-conversion content files matched the previous prepared package byte for byte. The import produced 12 AAC tracks. A cold relaunch after moving the XAP out of Documents reached the title again and logged `cached XAP`. Logs and screenshots are under `out/ios-xap-check/`.
- The unsigned ARM64 IPA for build 15 has SHA-256 `a79ef090a67c12f345cb5f8ab80c13f268b8618cb79cea4a26efb1a8d43b7280`. The archive contains the importer and decoder. The build 15 launch results are from Simulator.
- The user completed a level on DesktopGL with working gameplay and sound.
- Build 6 displayed the original title on the arm64 iPhone Simulator and restarted from the persisted payload with the ZIP set aside. The title capture displays the world and centered copyright text at a 5:3 aspect ratio. The 800×480 offscreen capture used a 1440×960 presentation viewport, recorded zero updates during the draw, and confirmed the view override reached BasicEffect and SkinnedEffect. The other patched effect types still need visual coverage. The iOS host retains the original XNB buffer bytes for the engine’s mesh reads because OpenGL ES rejects GPU buffer reads.
- Deterministic preparation passed with zero unexplained ABI issues for DesktopGL and iOS. All 22 Python tests and the DesktopGL bridge checks passed, including a save-stream round trip across bridge sessions.
- Build 7 displayed the original title on the physical iPhone after the private ZIP was staged. A launch before staging had crashed while assigning the startup-message window. Build 8 supplies the delegate window and displayed the instructions on the Simulator with the payload held aside. Build 8 also translates the original engine’s numeric touch states at its input switch. The bridge tests verify all four values.
- Build 8 also reached the title on the physical iPhone with the updated payload. Touch still could not advance because the original title checks a separate keyboard, mouse and gamepad action. Build 9 maps a title-screen touch into that action. The user confirmed that touch advances from the title on the iPhone. The original touch callbacks handle menus and levels. An optional `Documents/ProbeTouch` file enables press and release logging for diagnosis.
- Build 10 filled a 2622×1206 iPhone Simulator viewport on the original title screen. The render surface expanded to 1044×480 and the capture confirmed the world view reached BasicEffect and SkinnedEffect. Bridge checks cover the projection and uniform scale on wide and tall displays and the offline edition selection.
- The unsigned device IPA for build 10 had SHA-256 `4985ab43574456fcfd9098e75f22169846319e0ba82618c22c2e64d968779553`. The matching private payload had SHA-256 `b3519639c30ea83a72b38a8af3f3ef8da75599e37b2c3b9fa253b1091deda9f3`. The package audit verified the ARM64 interpreter, archive integrity, bundle identifier, icon and bridge hash. The matching ZIP passed byte-for-byte comparison with the prepared payload.
- Build 13 connects Core Motion accelerometer readings to the original tilt camera. The bridge checks passed and the iOS 26 Simulator reached the title screen. The unsigned ARM64 IPA was verified with SHA-256 `c0173951080db5773ad676d6ab8f9e13945cb5e0d3108e36603ba04d5156e428`. The existing private payload with SHA-256 `ccc6d3d629152c36e89eb3a5c205637cee344b6e82c9c6a1973b7dc154ccdbb0` matches its 925 prepared files. Physical verification is pending. Tilt the phone during a level in both landscape orientations, then background the app and verify the camera responds again on return.
- The user confirmed the Stage 6 physical-device gate. The gate covers a cold Home Screen launch, original menu, one level with character switching, completion and return, and a full restart with retained progress. Visual comparisons are inferred from the port because original-device gameplay reference captures are pending.

## Stage 7

Build 14 fits the centered game UI inside the landscape safe area and keeps the world full-screen. The touch bridge maps each contact into the same original 800×480 coordinate system, preserves drag history and cancels held contacts on focus and orientation changes. Core Motion supplies the original tilt camera where available. The iOS host passes the original portrait-axis readings in g and stops polling them when the app resigns active. This uses the same Windows Phone accelerometer bridge as Android. Paired controllers use the original game's MonoGame input paths and their existing bindings. [Core Motion accelerometer readings](https://developer.apple.com/documentation/coremotion/getting-raw-accelerometer-events)

MonoGame owns the display loop and native framebuffer. The host refreshes its presentation resources on graphics resets, pauses the original phone lifecycle on background, and resets elapsed time on activation. The audio bridge remembers the playing song and volume, resumes it on foreground or a resumable native interruption, and leaves sound-effect interruption handling with MonoGame's OpenAL backend.

Build 14 uses the iOS host's 60 FPS target for loading screens. The reported iPhone recording showed the loading animation advancing roughly every 100 ms, consistent with the engine's loading interval. On leaving a loading screen, the host resumes the timing requested by the engine.

The original profile stores completed levels and game preferences. Build 14 can read the raw legacy profile and stores new writes with a checksum around the original serialized bytes. A flushed temporary file replaces the current save atomically. A corrupt current file falls back to the previous verified save when available. If both fail validation the game uses its original missing-save path. Staged payload replacements use a separate directory. A ZIP that fails archive validation leaves the previous payload selected. An in-memory level continues after suspend and resume. A fresh process starts through the title and reloads the persisted profile.

Offline play uses the full-game progression. Profile-backed progress and collectibles remain local. The host has no Xbox sign-in, achievement publishing, or remote leaderboard entries.

The unsigned build 14 IPA passed package integrity, bundle identity and interpreter startup checks. Its SHA-256 is `4cf8760b4536523f308c60a14e403dc9043dee61210b6edaffcd64f65a1944b7`. The matching private ZIP was verified against 925 prepared and converted files. Its SHA-256 is `9c0b6e606184cf05786f76abb7d4bfe54c4cfaa8cee31de680a9dc599bcb4cb4`. The physical iPhone installed build 14 over build 12 using the same Apple ID and bundle identity, then opened its byte-identical profile. The iPhone Simulator displayed the original title with a 2622×1206 viewport and logged a song resume after switching away and back.

The bridge fixtures covered wide and tablet geometry, high-DPI multitouch mapping and cancellation, interrupted save writes, prior-save recovery, and payload replacement. On the iPhone Simulator a corrupt replacement ZIP left the existing payload selected. A valid replacement selected a new payload after process termination and reopened the byte-identical profile. The iPad mini Simulator launched with a 2266×1488 viewport and an 800×525 game surface. The iPhone XCTest runner timed out while connecting to accessibility before sending any input. The closeout records the remaining physical-device coverage. [Stage 7 closeout](../plans/finished/2026-11-19-ios-port.md#stage-7-finish-ios-input-lifecycle-and-persistence)
