# Meta Quest port

The original title scenery and levels fill the headset view and respond to head movement. MonoGame draws the game once using the centered headset view and OpenXR reprojects it to both eyes. Each eye renders the tracked controller models and pointing rays from its own pose.

Build 4 presents menus and loading interfaces on a world-fixed panel. The HUD follows the headset on its own layer, and startup splashes use a panel with a white surround. Menu panels open 1.65 meters away, and startup splashes open 2.2 meters away. Both have a width of 1.6 meters. The Quest host adds the draw hooks to a copy of the prepared engine next to the original import, so an update can load the existing game files and localization resources.

Build 5 requests eye swapchains at 125% of OpenXR's recommended dimensions, within the runtime and graphics limits. On the standard Quest 3 recommendation of 1680×1760, this requests 2100×2200 per eye. The shared scene renders into its own texture. Its size accounts for the portion each eye samples, so the scene can supply the eye buffers with that pixel density. The menu and HUD keep separate Android-window-sized textures. [Meta render scale documentation](https://developers.meta.com/vr/essentials/render-scale/)

Build 6 removes the touch HUD from the Quest view. The left thumbstick moves in the four original arrow directions. The left **Menu** button opens the pause menu, **A** picks up or puts down a box, and **B** switches characters. The right thumbstick uses the original camera gestures. Flick and release it horizontally to turn the camera, or hold it up or down to tilt the view. **X** switches the display between Full VR and Mixed Reality, and **Y** cycles the camera zoom options that the touch build reached by pinching.

The Quest port requests the official controller meshes and textures for each connected controller from Horizon OS via `XR_FB_render_model`. The Android manifest declares both the Horizon OS render-model feature and its permission. The models follow the tracked grip poses. If a model is unavailable, the aiming ray still follows the tracked aim pose. The `IlomiloQuest` log records model support, loaded models and loading failures. [Meta runtime controller model documentation](https://developers.meta.com/vr/documentation/unity/unity-runtime-controller/)

Build 8 holds the original scenery camera still on the title, menu and loading screens. The game slowly pans that camera, which moves the whole room in VR and can cause motion sickness. The Quest host keeps the camera pose from when each screen opens and reapplies it every frame. Head tracking and controller pointing continue to work, and gameplay and pause keep the live camera.

Build 9 adds the **X** display-mode switch and the **Y** zoom cycle. Mixed Reality submits an `XR_FB_passthrough` reconstruction layer as an underlay, requests `XR_ENVIRONMENT_BLEND_MODE_ALPHA_BLEND`, and blends the projection layer with `XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT`. The layer carries no reference space, which the runtime requires. The mode change is applied between frames, and the host keeps its render state in step with the layer state the runtime reports.

Each screen picks its own mixed reality backdrop. The level and pause menus draw the scene over passthrough, so the geometry, characters and props stay 3D. The main menu and loading screens keep their floating interface, and the title draws the animated logo and props over the room. The startup splashes keep their white surround. The app saves the display mode after OpenXR confirms a change and restores it on the next launch or session restart. **X** leaves Full VR active and logs one message when the headset reports no passthrough support.

The title uses the game's live scene camera, and the Quest build places the `cutscenes/ilomilologo` lettering and its animated props nine game units forward. The copyright line is hidden. The final startup splash fades out in place on its panel while the title fades in over 0.75 seconds.

**Y** writes the original pinch-zoom accumulator in the touch HUD class, which the level update already applies to the camera. Each press moves to the next fixed stop - widest framing, midpoint, then closest - and wraps, so the first press zooms fully out. The pinch pads themselves are never touched, so their reset does not fight the chosen stop.

The package targets Quest 2, Quest 3, and Quest 3S. Mixed Reality requires color passthrough, so Quest 2 runs in Full VR with the usual head tracking and Touch controller input. [Meta Quest device capabilities](https://developers.meta.com/vr/documentation/unity/unity-openxr-settings-quest/)

The soundtrack follows the game's active song. The Quest host downmixes the imported 16-bit PCM WAV to an OpenAL mono stream and places it in front of the starting view. Turn your head to check its direction. Use the on-device XAP import for this check so the audio is prepared as PCM WAV.

## Build and sideload

Run the dev command from PowerShell on Windows.

```powershell
. ./dev.ps1
build-quest
```

It runs `scripts/build-quest.ps1`, which uses the Android workload, SDK Build Tools 36.1.0, NDK and existing ARM64 WMA decoder. It verifies the pinned OpenXR loader, cgltf header, and Basis Universal source archive, then builds and verifies the signed APK at `src/Port.AndroidPlayer/bin/quest/Release/net10.0-android36.0/android-arm64/org.ilomilo.mobile.quest-Signed.apk`. [Android build prerequisites](android-game.md#build-and-stage)

Sideload the APK to your headset, then open **Library → Unknown Sources → ilomilo**. On first launch, the app opens its setup panel. Import the verified ilomilo v1.2.0.0 XAP with **Choose XAP** and **Begin Import**. The setup activity opens the immersive view when preparation finishes. [Meta sideloading guide](https://developers.meta.com/vr/documentation/android-apps/enable-developer-mode/)

The package ID is `org.ilomilo.mobile.quest`. If the app is installed and you need to launch it directly from an authorized ADB connection, use:

```sh
adb shell am start -a android.intent.action.MAIN -c com.oculus.intent.category.VR -n org.ilomilo.mobile.quest/org.ilomilo.mobile.quest.QuestActivity
```

Build 13 imports a verified PC or Xbox donor on immersive startup, including donors added after the XAP setup. Put the donor in the app’s external `files/Documents` directory. Updated character atlases use the donor's face and blend the phone eyes into their original UV positions. Older overlays remain usable and refresh the two character atlases when a donor is available again.

Saves are portable between Quest and the other ports. On Quest, the folder is `Android/data/org.ilomilo.mobile.quest/files/Documents/Saves/`. Close the game before transferring it. The Full VR or Mixed Reality preference and frame rate limit stay in the headset's app settings. The first launch after updating copies valid saves from the old internal directory and preserves the originals. A valid save already in Documents takes priority.

The scene requests 2× MSAA when the graphics device supports it. OpenXR diagnostics use the `IlomiloQuest` logcat tag. It records the negotiated eye dimensions, scene framebuffer dimensions and sample count, and the source, dimensions, format, and mip count of textures loaded by the game.

**Options → FPS limit** replaces **Controls** and cycles through **30**, **60**, **120** and **unlocked**. The selection is saved on the headset and defaults to **unlocked**. That mode requests up to 207 Hz on supported Quest 3 displays and 120 Hz on Quest 3S and Quest 2. With a cap selected, OpenXR reprojects the last stereo frame between fresh renders. Gameplay keeps its original simulation intervals. Every five seconds of focused gameplay, `Gameplay average FPS` reports fresh renders per second in the game log and `adb logcat -s IlomiloQuest`. Logcat also reports the initial, requested, and changed display rates. [Meta display refresh rates](https://developers.meta.com/vr/documentation/native/android/mobile-display-refresh-rate/)

Use either controller's trigger to select the title and menu items or dismiss a tutorial prompt. The menu pointers use translucent white rays and round reticles at panel hits. In a level, check both thumbsticks, box handling, and character switching with the touch HUD hidden. On Quest 3 or 3S, press **X** to switch between Full VR and Mixed Reality on the title screen, main menu, or in a level, then relaunch the app to verify that it restores the selected mode. On Quest 2, press **X** and verify that Full VR stays active. Press **Y** to step through the zoom stops. Open the pause menu with the left **Menu** button and use the pointer to select **Resume**. Hold the **Meta** button on the right controller to bring an open panel in front of your current view, then turn your head to check that it stays in place.

## Build 1 validation

The 2026-12-05 ARM64 APK passed Android v2/v3 signature, 16 KiB ZIP alignment, and archive integrity checks. The manifest exposes the immersive activity, and the APK contains the compiled renderer, pinned loader, and ARM64 WMA decoder. The physical Quest test is pending.

SHA-256 `f703da095719588ac9498180f95ae1b4358bca917588b987555e8d4bd3bb151d`.

## Build 2 validation

Version 0.1.1 has a single launcher entry named **ilomilo**. The immersive activity declares both Meta's VR category and OpenXR's immersive headset category. Android v2/v3 signatures, the Build 1 signer, 16 KiB ZIP alignment, and ARM64 archive integrity all passed. [Meta manifest requirements](https://developers.meta.com/vr/resources/publish-mobile-manifest/)

SHA-256 `a5c7bf86b32ea7531ce86ad8b2b09bc1a633a9c1fc6944b7163e35a69b230c67`.

## Build 3 validation

Version 0.2.0 passed APK signature, signer continuity, 16 KiB ZIP alignment, and ARM64 archive checks. The compositor shaders compiled and linked in an offscreen OpenGL ES context. A managed check passed trigger press, drag, release, menu coordinate mapping, and cancellation on tracking loss. The camera bindings were checked against both the title scenery and level draw call sites in the verified XAP. Headset rendering and physical controller tracking await device testing.

SHA-256 `782dc709cadb7761876832310b9806b132e936d202c563bbdb64fe10cc85d87e`.

## Build 4 validation

Version 0.3.0 passed signing, the existing signer identity, ZIP alignment, and ARM64 archive checks. Off-device tests verified world-fixed menu poses, head-following HUD poses, controller ray coordinates, balanced overlay hooks on the prepared engine, and the localized satellite lookup. An offscreen OpenGL ES test drew the bounded UI over both a scene and a white surround. Headset layout testing is pending.

SHA-256 `e213501cdd2ca838ccea365d525585dc7ab532a3f6250f310a9d0bd0dc00b74f`.

## Build 5 validation

Version 0.4.0 passed Android v2/v3 signing, signer continuity, 16 KiB ZIP alignment, and ARM64 archive checks. An off-device check verified that both eye crops retain eye-buffer pixel density with sample Quest 3 dimensions, and covered graphics limits and stable allocation. A managed check verified that viewport and scissor coordinates remain aligned when switching between the larger scene target and the menu or HUD. Headset sharpness and frame rate await device testing.

SHA-256 `17e8924ed56dd89281d1bef0a56cc4bf7148b666d70fe52e118ec8e995e5402c`.

## Build 6 validation

Version 0.5.0 passed Android v2/v3 signing, signer continuity, 16 KiB ZIP alignment, and ARM64 archive checks. Off-device checks exercised trigger input and cancellation, the thumbstick dead zone, all four swipe directions, and the gamepad movement and action states. The prepared engine check verified that the touch HUD draw was removed, the tutorial dialog draw was retained, and both gamepad reads were redirected. Headset control and recenter testing are pending.

SHA-256 `65e2b66bb664c41d5e3764e77ef9d0b95cb506d51160448d2bfd8fe72881ef6f`.

## Build 7 validation

Version 0.6.0 passed Android v2/v3 signing, signer continuity, ARM64 archive verification, and 16 KiB alignment checks for the APK and Quest renderer. A fixture with mocked OpenXR and OpenGL calls verified controller path enumeration, GLB transforms, shared Basis/KTX2 texture decoding, transparency, model caching, and fallback on invalid model data. The signed APK includes the controller model permission and decoder notices. The models supplied by the physical headset still need verification.

SHA-256 `00ceb234a97acd271d0cd4b926f6d8d8930dc155801b1844ba5873dafa025184`.

## Build 8 validation

Version 0.7.0 passed Android v2/v3 signing, signer continuity, 16 KiB ZIP alignment, ARM64 archive checks, and the single immersive launcher check. The host holds the original scenery camera on the title, menu and loading screens while gameplay and pause keep the live camera. The prepared engine and its overlay hooks are unchanged. Stationary scenery, head tracking and controller pointing still need physical-headset verification.

SHA-256 `92f707e7e17786eb7488feb11de7f25e1b658ea44ef7c173888b3bb626140895`.

## Build 9 validation

Version 0.8.0 passed Android v2/v3 signing with the repository debug keystore, 16 KiB ZIP alignment, and ARM64 archive checks. The native renderer compiles with `-Wall -Wextra -Werror` and the packaged `libIlomiloQuest.so` exports `quest_set_passthrough`. The manifest keeps the single immersive launcher, the VR and OpenXR categories, the `quest3|quest3s` device list, and adds the optional `com.oculus.feature.PASSTHROUGH` feature. The prepared-engine rewrite requires exactly three `GraphicsDevice.Clear` calls in the original draw, which matches the fingerprinted IL recorded in `generated/inspection`.

The package ID is now `org.ilomilo.mobile.quest` and the launcher label is **ilomilo**. A new package ID installs alongside an older build as a separate app, so it starts without the imported payload; copy the XAP into its `files/Documents` folder or import it again from the setup panel.

Physical-headset checks on the Quest 3 covered the **X** display-mode switch, the **Y** zoom stops, and repeated Full VR to Mixed Reality cycles on the title, menu, loading and level screens. Passthrough composites the level over the room, menu cards float over passthrough, and the title keeps its artwork. The passthrough layer must not carry a reference space: with one, `xrEndFrame` returned `XR_ERROR_VALIDATION_FAILURE` and the app stopped submitting frames.

SHA-256 `8413ee3c7db143e7c85ce6e9d40c9a8742af436ab93893d95f4d00f3780a7987`.

## Build 10 validation

Version 0.9.0 passed Android v2/v3 signature, 16 KiB ZIP alignment, archive integrity, and immersive launcher checks. The packaged manifest includes the Horizon OS render-model feature and permission. An off-device fixture verified loading and drawing the runtime GLB, KTX2 texture transcoding, model caching, and recovery when the runtime starts with a model unavailable. The controller visuals still need a physical-headset check.

SHA-256 `95f62196206eb7ae4f926fef29ddcbf5d2aec5d3eccf4a70612a2d4238edc139`.

## Build 11 validation

Version 0.9.1 fixes startup by binding the renderer's closed generic queues to the `Queue<T>` type definition. An off-device check resolved the camera and zoom bindings against the prepared game assemblies. A startup failure closes the immersive activity and releases the process so the next launch can create a fresh engine instance. The APK passed signature, 16 KiB ZIP alignment, and immersive manifest checks.

SHA-256 `0c81ce86b04480d0beba10eab9e894eacf45e20c353921f1c4e456b17e6fee23`.

## Build 12 validation

Version 0.9.2 passed Android v2/v3 signature verification, 16 KiB ZIP alignment, ARM64 archive checks, and the single immersive launcher check. An off-device check against the prepared engine verified title placement, the splash handoff, and the conditional backdrop draw. Offscreen OpenGL ES checks verified the splash fade, mixed reality alpha, and the translucent pointer. Controller input and DesktopGL bridge checks passed. Visual checks and mode restoration on a physical headset are pending.

SHA-256 `43b82400597f01fec6a4000c6991d618ce6f87129cfd3853f89359f54fd5ecab`.

## Build 13 validation

Version 0.9.3 passed Android v2/v3 signature verification, 16 KiB ZIP alignment, ARM64 archive checks, and the immersive launcher check. Real PC and Xbox 360 donors produced identical character atlases. The import check replaced both older atlases in an existing overlay and reopened it after removing the donor. Offscreen OpenGL ES resolved 2× scene MSAA and preserved partial coverage over passthrough. Headset visual and frame-time checks are pending.

The packaged manifest lists all three Quest models and declares passthrough optional. Off-device checks confirmed that the app stays in Full VR when the passthrough extension, color passthrough, or alpha blending is unavailable. Quest 2 gameplay still awaits headset testing.

SHA-256 `c123191975fd2baae75bb908c9decb73325477632233bd89839f7a364f41ca3f`.

## Build 14 validation

Version 1.1.0 uses package code 14. The signed ARM64-v8a APK passed Android v2/v3 signature verification, 16 KiB ZIP alignment, archive integrity, and immersive launcher checks. The package includes the OpenXR renderer, loader, controller model support, and ARM64 WMA decoder. No headset launch was performed for this package.

SHA-256 `fc2023d26e4e47616196a9d7e6e5265cf93de665ffa0134f56ef947a03be438e`. The full package record is `out/builds/android/quest-release-validation.json`.
