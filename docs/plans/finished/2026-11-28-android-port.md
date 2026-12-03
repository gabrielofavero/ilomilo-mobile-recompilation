# Android port plan

Stage 10 passed on the Windows PC emulator and on Meta Quest in a flat panel. Stage 11 assembly execution passed on both targets. Content and audio validation are in progress. [iOS closeout](../finished/2026-11-19-ios-port.md#closeout) Â· [Shared port architecture](../../foundation/architecture.md)

| Target | Build | Validation role |
| --- | --- | --- |
| Windows Android Emulator | `android-x64` APK (`x86_64`) | First smoke run and rapid iteration. Exercise rendering, simulated touch, lifecycle, screen geometry, and the Android import flow. |
| Meta Quest running the flat Android app | `android-arm64` APK (`arm64-v8a`) | Physical ARM64 validation for graphics, audio, controller pointer input, panel resizing, headset suspend/resume, and sustained play. Record the headset model and Horizon OS version. |

Use the same MonoGame Android host on both targets. Run it as a standard Android activity in a resizable 2D panel on Quest. Keep the input coordinate mapping shared and verify how Horizon OS delivers controller presses and drags before adapting the activity. Physical handset touch, audio routing, and performance stay open for a future phone run. [Android Emulator acceleration](https://developer.android.com/studio/run/emulator-acceleration) Â· [Meta Horizon OS Android apps](https://developers.meta.com/vr/documentation/android-apps/horizon-os-apps/) Â· [Horizon OS panel sizing](https://developers.meta.com/vr/essentials/horizon-os-panel-sizing/)

## Ordered implementation stages

### Stage 10 Verify the Android smoke host on the emulator and Quest

1. Restore the pinned .NET Android workload and rebuild the smoke APK for each ABI. Verify APK signatures, app metadata, and native libraries. Use each RID's normal SDK output path.
2. Run the x64 APK on the configured x86_64 AVD. Verify the sprite, animated skinned mesh, render-target readback, a flash and audible tone on simulated touch, and recovery after backgrounding.
3. Sideload the ARM64 APK over USB with Quest developer mode and USB debugging enabled. Verify the scene and audible tone in the flat panel. Check that a controller pointer press reaches the app, then resize the panel and exercise focus loss and headset sleep/wake. Check the merged manifest and the activity's landscape behavior if the panel fails to open or resize.
4. Record the APK version, ABI, OS or system image, graphics backend, observed input and audio, smoke JSON and PNG, and relevant logcat output per target. Use emulator results to start Stage 11 while Quest testing is scheduled. Close Stage 10 when both targets pass.

[Smoke host guide](../../foundation/smoke-hosts.md#android-smoke-hosts) Â· [Stage 10 build and runtime evidence](../../records/implementation-log.md#2026-11-28-stage-10-android-smoke-builds) Â· [Meta sideload setup](https://developers.meta.com/vr/essentials/quick-start/) Â· [Meta Android app compatibility](https://developers.meta.com/vr/documentation/android-apps/port-an-existing-app/)

### Stage 11 Prepare Android assemblies, content, and audio

Add an Android profile to `config/preparation-targets.json` with the pinned MonoGame Android assembly, runtime packs, and package lock. Compile the shared bridge and hooks against MonoGame Android and extend the preparation CLI to validate the full assembly set and five localization satellites. The Debug probe uses the Mono interpreter with trimming and AOT disabled. Exercise the Mono JIT configuration during gameplay bring-up. Use an authored managed probe to test loading assemblies from app storage, reader activation, cross-assembly generics, and reflection, then repeat those checks with the private prepared payload. Start on the emulator and verify both paths on Quest ARM64. [Android preparation](../../foundation/preparation.md#android) Â· [Android payload probe](../../runtime/android-payload-probe.md) Â· [Stage 11 evidence](../../records/implementation-log.md#2026-11-28-stage-11-android-preparation-and-payload-probes)

Check all 497 XNBs on Android. Reuse compatible XNBs and conversions, record any Android-specific conversions, and verify all 12 songs and 60 sound assets with the same playback, interruption, and memory checks as on iOS. Confirm rendering and audio on the headset. [Android content probe](../../runtime/android-content-probe.md) · [Stage 5 content and audio checks](../finished/2026-11-19-ios-port.md#stage-5-load-original-content-and-establish-ios-audio-conversion)

### Stage 12 Reach one complete level and finish Android platform integration

The Android gameplay host builds separate x64 and ARM64 Debug APKs. The local test workflow stages the matching prepared payload in app storage. [Android gameplay host](../../runtime/android-game.md)

Verify cold launch, level completion, and save/restart on both targets. Adapt the iOS input, lifecycle, and persistence work for Android. Use the emulator for Android Back, simulated touch across screen sizes, and supported orientations. On Quest, verify menu and puzzle controls with the controller pointer, including press, drag, release, and cancellation. Check whether a single pointer can complete all required actions. Verify panel resizing, focus loss, and headset sleep/wake. On both targets, check audio interruptions, surface recreation, and progress after process termination, reimport, and app update. [iOS Stage 6](../finished/2026-11-19-ios-port.md#stage-6-reach-the-original-menu-and-one-complete-level-on-ios) Â· [iOS Stage 7](../finished/2026-11-19-ios-port.md#stage-7-finish-ios-input-lifecycle-and-persistence)

Host-side checks passed against both prepared Android payloads. The PC ZIP produced 41 texture overrides, Xbox 360 produced 33, and Xbox 360 Autumn Tale produced two. The Documents scan and selected-file path both imported each donor. After removing the selected copy, every persisted override reopened through the shared game content manager and matched its catalog hash. [Local validation log](../../../out/android-import-check/validation.log)

On the emulator and Quest, run separate clean imports for the PC ZIP and Xbox 360 base package. Open the title and **Meet Up**, confirm the character, cube, and sky textures render, and check `game.log` for `Opened enhanced content` entries. Remove the source package and cold-launch to verify that the textures still load. Record the build, target, donor, game log and captures.

### Stage 13 Validate the complete game and performance on Android

Run the feature matrix, localization checks, and representative start-to-finish progression on the emulator and Quest. Measure frame times, peak memory, cold startup and import times, thermal behavior, and battery impact during sustained play on Quest. Record handset validation as pending until a phone is available. [Feature matrix](../../records/feature-matrix.md) Â· [iOS Stage 8](../finished/2026-11-19-ios-port.md#stage-8-validate-the-complete-game-and-performance-on-ios)

### Stage 14 Package Android and rehearse player installation

Build 13 source adds Android's system file picker and Documents scan for the first XAP and optional texture donor. The shared importer checks fingerprints, prepares the payload in app storage, and publishes it after content conversion. The Windows host check passed the XAP ABI rewrite for both Android targets, all 12 song rewrites with desktop FFmpeg, and cache reuse. Verify the native Android audio decoder, picker cancellation, recovery, and reimport on the emulator and Quest. Check whether the system picker on Quest can see a locally transferred XAP. If the picker is unavailable there, validate a player-accessible local file handoff on the headset through Documents. [Android gameplay host](../../runtime/android-game.md#first-launch-import) · [Android document picker](https://developer.android.com/training/data-storage/shared/documents-files)

On Quest, build 14 verified and published a picker-selected XAP and all 33 Xbox 360 texture overrides. MonoGame created an EGL context, but the game did not enter its first update. Build 15 activates the game platform when startup follows Android's resume callback and adds **Begin Import** to confirm the picker selections. Verify the first frame after both a fresh import and a cold launch with persisted assets.

Provide `build-apk` for personal testing and a public installer build for the validated importer. Rebuild into the SDK’s normal output path for the chosen configuration and reuse any export path. Keep personal game-bearing packages and signing keys private and place audited public artifacts under `out/`.

A fresh installation on both targets must reach gameplay through the documented player workflow. Rehearse cancellation, wrong or corrupt input, low storage, replacement, and app update. Apply the same public package audit and dependency notice requirements as on iOS. [iOS Stage 9](../finished/2026-11-19-ios-port.md#stage-9-package-ios-and-rehearse-player-installation)

## Completion criteria

The emulator and Quest flat panel pass the applicable gameplay and installation checks through Stage 14, with physical performance measured on Quest. Verify offline play, full inventoried progression, localized menus, music and sound effects, progress retained across restart and update, and recovery from lifecycle events. Public packages and the repository exclude original game content and personal signing material. The cancelled standalone OpenXR probe would have used the flat Android port as its baseline. [Quest Stage 15](../cancelled/2026-11-28-meta-quest-3.md#stage-15-validate-a-standalone-quest-backend)
