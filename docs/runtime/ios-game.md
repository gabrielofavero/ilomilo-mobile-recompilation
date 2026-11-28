# iOS original game host

The iOS host runs the prepared `WPGame.Game1` under the Mono interpreter. The host uses the original update, draw, menu and level code. Offline sessions use the full-game edition by default and follow the original level progression. The same host code runs on DesktopGL with the original mouse and keyboard paths. The gameplay app appears as **ilomilo** and uses the bundle identifier `org.ilomilo.recompilation`.

## Prepare and run

Use the pinned .NET and Xcode toolchain from the [smoke host guide](../foundation/smoke-hosts.md). Set `FFMPEG` to a local FFmpeg executable that has the AAC and Vorbis encoders. Use Python 3.12.

```sh
export DEVELOPER_DIR=/Applications/Xcode_26.0.1.app/Contents/Developer
python3 tools/prepare_game.py --platform ios
mkdir -p private/ios/stage6
python3 tools/content-prepare/prepare.py --prepared "$ios_prepared_version" \
  --ffmpeg "$FFMPEG" --probe-zip private/ios/stage6/GamePayload.zip

dotnet build src/Port.IosGame -c Release -r iossimulator-arm64 -p:RestoreLockedMode=true
xcrun simctl install booted src/Port.IosGame/bin/Release/net10.0-ios26.0/iossimulator-arm64/Port.IosGame.app
sim_data=$(xcrun simctl get_app_container booted org.ilomilo.recompilation data)
cp private/ios/stage6/GamePayload.zip "$sim_data/Documents/"
xcrun simctl launch --terminate-running-process booted org.ilomilo.recompilation
```

Set `ios_prepared_version` to the version directory printed by the assembly preparation command. The private ZIP carries the prepared assemblies, converted audio and content. If an update changes the assembly patches, copy its matching ZIP and relaunch the app. The app stages the ZIP in Application Support and keeps the selected payload available for future launches. The save directory is separate under Application Support. The `Documents/game.log` file records startup and save activity.

Build the unsigned device IPA and use the same Sideloadly signing workflow as the earlier probes. Each package build replaces `out/builds/ios/ilomilo.ipa`, and content preparation replaces `private/ios/stage6/GamePayload.zip`. Use the final bundle identifier reported after signing when copying the ZIP into the installed app's `Documents` directory. The IPA contains the host and its runtime. Keep the ZIP private.

```sh
dotnet build src/Port.IosGame -c Release -r ios-arm64 -p:RestoreLockedMode=true \
  -p:EnableCodeSigning=false -p:BuildIpa=true
xcrun devicectl device copy to --device "$game_device" --domain-type appDataContainer \
  --domain-identifier "$game_bundle" --source private/ios/stage6/GamePayload.zip \
  --destination Documents/GamePayload.zip
```

On DesktopGL, prepare the `desktopgl` target and pass its version directory to the same content preparation tool. Pass the resulting content `payload` directory to the runner. The runner stores saves next to the log under `Saves/`.

```sh
dotnet build tools/game-runner -c Release -p:RestoreLockedMode=true
dotnet run --project tools/game-runner -c Release --no-build -- \
  "$desktop_content_payload" out/stage6/desktop.log
```

## Presentation diagnostic

The iOS host renders into a shared surface sized to the native display’s aspect ratio. Wider displays extend the world horizontally, while taller displays extend it vertically. The camera and its visibility bounds expand together. The original 800×480 UI is centered at the same uniform scale, and touch positions map back into that layout. Create an empty `Documents/ProbePresentation` file before launch on iOS, or pass a third argument such as `out/stage6/presentation` to the DesktopGL runner. The next launch captures one original draw with a small view offset at the world effect setters. The capture records the render surface, viewport, requested update interval, update count during that draw and the effect types that received the override. The Stage 0 findings still apply to any future stereo work, including draw-side state writes and cached camera/effect values. [Behavior evidence](../records/behavior-evidence.md#future-stereo-risks-established-now)

## Validation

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

Build 14 fits the centered game UI inside the landscape safe area and keeps the world full-screen. The touch bridge maps each contact into the same original 800×480 coordinate system, preserves drag history and cancels held contacts on focus and orientation changes. Core Motion supplies the original tilt camera where available. Paired controllers use the original game's MonoGame input paths and their existing bindings.

MonoGame owns the display loop and native framebuffer. The host refreshes its presentation resources on graphics resets, pauses the original phone lifecycle on background, and resets elapsed time on activation. The audio bridge remembers the playing song and volume, resumes it on foreground or a resumable native interruption, and leaves sound-effect interruption handling with MonoGame's OpenAL backend.

Build 14 uses the iOS host's 60 FPS target for loading screens. The reported iPhone recording showed the loading animation advancing roughly every 100 ms, consistent with the engine's loading interval. On leaving a loading screen, the host resumes the timing requested by the engine.

The original profile stores completed levels and game preferences. Build 14 can read the raw legacy profile and stores new writes with a checksum around the original serialized bytes. A flushed temporary file replaces the current save atomically. A corrupt current file falls back to the previous verified save when available. If both fail validation the game uses its original missing-save path. Staged payload replacements use a separate directory. A ZIP that fails archive validation leaves the previous payload selected. An in-memory level continues after suspend and resume. A fresh process starts through the title and reloads the persisted profile.

Offline play uses the full-game progression. Profile-backed progress and collectibles remain local. The host has no Xbox sign-in, achievement publishing, or remote leaderboard entries.

The device acceptance run uses an in-place Sideloadly update with the same Apple ID and bundle identity. Record retained progress and preferences after an update, a replacement payload, and a force quit. Exercise two simultaneous touches, held-touch cancellation, menu hit targets in both landscape orientations, tilt, and any available paired controller. Repeat background and foreground with music playing, then verify a native interruption and a fresh sound effect after recovery.

The unsigned build 14 IPA passed package integrity, bundle identity and interpreter startup checks. Its SHA-256 is `4cf8760b4536523f308c60a14e403dc9043dee61210b6edaffcd64f65a1944b7`. The local private ZIP matches the current preparation and converted-content receipts across all 925 entries. Its SHA-256 is `9c0b6e606184cf05786f76abb7d4bfe54c4cfaa8cee31de680a9dc599bcb4cb4`. The physical iPhone installed build 14 over build 12 and opened its existing profile. The profile remained byte-for-byte identical after the update. The iPhone Simulator displayed the original title with a 2622×1206 viewport and logged a song resume after switching away and back.

The bridge fixtures covered wide and tablet geometry, high-DPI multitouch mapping and cancellation, interrupted save writes, prior-save recovery, and payload replacement. On the iPhone Simulator a corrupt replacement ZIP left the existing payload selected. A valid replacement selected a new payload after process termination and reopened the byte-identical profile. The iPad mini Simulator launched with a 2266×1488 viewport and an 800×525 game surface. The iPhone XCTest runner timed out while connecting to accessibility before sending any input. Physical controller availability, native audio interruption and the remaining input and persistence checks still require device evidence.
