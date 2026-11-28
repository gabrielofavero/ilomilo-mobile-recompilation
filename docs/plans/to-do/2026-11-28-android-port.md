# Android port plan

Status is to do. The authored MonoGame ARM64 smoke APK built in Stage 1. Physical Android validation begins in Stage 10 after iOS release acceptance. [iOS Stage 9](../in-progress/2026-11-19-ios-port.md#stage-9-package-ios-and-rehearse-player-installation) · [Shared port architecture](../../foundation/architecture.md)

## Ordered implementation stages

### Stage 10 Verify the Android smoke host on hardware

Restore the Android toolchain and rebuild the locked ARM64 APK. Install it on a physical Android device and record the toolchain, device, rendering, touch, and audio results. The device must display the authored sprite and skinned mesh, respond to touch, and play the test tone before original-game bring-up. [Smoke host guide](../../foundation/smoke-hosts.md)

### Stage 11 Prepare Android assemblies, content, and audio

Reuse the shared preparation pipeline, guarded patches, bridges, and hooks. Build the framework-facing code against MonoGame's Android package and validate the full assembly set and localization satellites against the Android ABI. Verify execution of the prepared assembly set on a physical device, including content reader activation and cross-assembly generic and reflection paths.

Check all 497 XNBs on Android. Reuse compatible XNBs and conversions, record any Android-specific conversions, and verify all 12 songs and 60 sound assets with the same playback, interruption, and memory checks as on iOS. [Stage 5 content and audio checks](../in-progress/2026-11-19-ios-port.md#stage-5-load-original-content-and-establish-ios-audio-conversion)

### Stage 12 Reach one complete level and finish Android platform integration

Verify cold launch, level completion, and save/restart on physical Android hardware. Adapt the iOS input, lifecycle, and persistence work for Android. Validate Android Back, touch across screen sizes, supported orientations, background and resume, audio interruptions, surface recreation, and progress retention after process termination, reimport, and app update. [iOS Stage 6](../in-progress/2026-11-19-ios-port.md#stage-6-reach-the-original-menu-and-one-complete-level-on-ios) · [iOS Stage 7](../in-progress/2026-11-19-ios-port.md#stage-7-finish-ios-input-lifecycle-and-persistence)

### Stage 13 Validate the complete game and performance on Android

Record physical Android results for every inventoried feature, localization, and representative start-to-finish progression. Measure frame times, peak memory, cold startup and import times, thermal behavior, and battery impact during sustained play. Resolve all Android release blockers. [Stage 8 acceptance checks](../in-progress/2026-11-19-ios-port.md#stage-8-validate-the-complete-game-and-performance-on-ios)

### Stage 14 Package Android and rehearse player installation

Implement Android's system file picker and transactional first-launch XAP import, including progress, cancellation, recovery, reimport, and on-device audio conversion. Provide `build-apk` for personal testing and a public installer build for the validated importer. Rebuild into the SDK’s normal output path for the chosen configuration and reuse any export path. Keep personal game-bearing packages and signing keys private and place audited public artifacts under `out/`.

A fresh installation on physical Android hardware must reach gameplay through the documented player workflow. Rehearse the same import and update failure cases as on iOS and apply the same public package audit and dependency notice requirements. [iOS Stage 9](../in-progress/2026-11-19-ios-port.md#stage-9-package-ios-and-rehearse-player-installation)

## Completion criteria

Physical Android hardware passes the gameplay, performance, and installation checks through Stage 14. Verify offline play, full inventoried progression, localized menus, music and sound effects, progress retained across restart and update, and recovery from lifecycle events. Public packages and the repository exclude original game content and personal signing material. The Android bring-up supplies the baseline for the standalone headset probe. [Quest Stage 15](2026-11-28-meta-quest-3.md#stage-15-validate-a-standalone-quest-backend)
