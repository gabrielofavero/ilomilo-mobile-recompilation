# Quest proof of concept

The original title scenery and levels fill the headset view and respond to head movement. MonoGame draws the game once using the centered headset view and OpenXR reprojects it to both eyes. Each eye renders the tracked controller models and pointing rays from its own pose.

Build 4 presents menus and loading interfaces on a world-fixed panel. The HUD follows the headset on its own layer, and startup splashes use a panel with a white surround. The panels open 2.2 meters away with a width of 1.6 meters. The Quest host adds the draw hooks to a copy of the prepared engine next to the original import, so an update can load the existing game files and localization resources.

The soundtrack follows the game's active song. The Quest host downmixes the imported 16-bit PCM WAV to an OpenAL mono stream and places it in front of the starting view. Turn your head to check its direction. Use the on-device XAP import for this check so the audio is prepared as PCM WAV.

## Build and sideload

Run `./scripts/build-quest.ps1` from PowerShell. It uses the Android workload, SDK Build Tools 36.1.0, NDK and existing ARM64 WMA decoder. It verifies the pinned Khronos OpenXR loader and exports the signed APK to `src/Port.AndroidPlayer/bin/quest/Release/net10.0-android36.0/android-arm64/ilomilo-quest-poc.apk`. [Android build prerequisites](android-game.md#build-and-stage)

Sideload the APK to the Quest 3, then open **Library → Unknown Sources → ilomilo Quest**. On first launch, the app opens its setup panel. Import the verified ilomilo v1.2.0.0 XAP with **Choose XAP** and **Begin Import**. The setup activity opens the immersive view when preparation finishes. [Meta sideloading guide](https://developers.meta.com/vr/documentation/android-apps/enable-developer-mode/)

The package ID is `org.ilomilo.recompilation.quest`. If the app is installed and you need to launch it directly from an authorized ADB connection, use:

```sh
adb shell am start -a android.intent.action.MAIN -c com.oculus.intent.category.VR -n org.ilomilo.recompilation.quest/org.ilomilo.recompilation.quest.QuestActivity
```

OpenXR diagnostics use the `IlomiloQuest` logcat tag.

Use either controller's trigger to select the title or menu items and operate the game's on-screen controls. Turn your head while the pause menu is open to check its fixed position. Check that the HUD stays readable as you turn and that the startup splash has a white surround.

## Build 1 validation

The 2026-12-05 ARM64 APK passed Android v2/v3 signature, 16 KiB ZIP alignment, and archive integrity checks. The manifest exposes the immersive activity, and the APK contains the compiled renderer, pinned loader, and ARM64 WMA decoder. The physical Quest test is pending.

SHA-256 `f703da095719588ac9498180f95ae1b4358bca917588b987555e8d4bd3bb151d`.

## Build 2 validation

Version 0.1.1 has a single launcher entry named **ilomilo Quest**. The immersive activity declares both Meta's VR category and OpenXR's immersive headset category. Android v2/v3 signatures, the Build 1 signer, 16 KiB ZIP alignment, and ARM64 archive integrity all passed. [Meta manifest requirements](https://developers.meta.com/vr/resources/publish-mobile-manifest/)

SHA-256 `a5c7bf86b32ea7531ce86ad8b2b09bc1a633a9c1fc6944b7163e35a69b230c67`.

## Build 3 validation

Version 0.2.0 passed APK signature, signer continuity, 16 KiB ZIP alignment, and ARM64 archive checks. The compositor shaders compiled and linked in an offscreen OpenGL ES context. A managed check passed trigger press, drag, release, menu coordinate mapping, and cancellation on tracking loss. The camera bindings were checked against both the title scenery and level draw call sites in the verified XAP. Headset rendering and physical controller tracking await device testing.

SHA-256 `782dc709cadb7761876832310b9806b132e936d202c563bbdb64fe10cc85d87e`.

## Build 4 validation

Version 0.3.0 passed signing, the existing signer identity, ZIP alignment, and ARM64 archive checks. Off-device tests verified world-fixed menu poses, head-following HUD poses, controller ray coordinates, balanced overlay hooks on the prepared engine, and the localized satellite lookup. An offscreen OpenGL ES test drew the bounded UI over both a scene and a white surround. Headset layout testing is pending.

SHA-256 `e213501cdd2ca838ccea365d525585dc7ab532a3f6250f310a9d0bd0dc00b74f`.
