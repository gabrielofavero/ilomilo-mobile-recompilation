# Implementation log

## 2026-11-19 Planning scaffold

Created the MonoGame mobile implementation plan, documentation indexes, folder ownership notes, and ignore rules. Copied the sister project's GPL version 2 license text unchanged.

Inspected the local XAP read-only and recorded its package and assembly fingerprints in the plan. The original package remains at its existing root path. No game code was extracted or changed, and no executable projects or build commands were added.

At the time of this scaffold, implementation and device validation had not started. Stage 0 was the next task and now lives in the iOS plan. [Stage 0](../plans/finished/2026-11-19-ios-port.md#stage-0-establish-evidence-and-supported-input)

## 2026-11-21 Stage 0 — supported input and evidence

Moved the implementation plan from `to-do/` to `in-progress/` and completed its static-inspection stage. Added the exact supported-version catalog, dot-sourced `inspect-game` command, dependency-free Python front end and .NET metadata/IL inspector. The metadata-name helper is adapted from the sister project's authored GPL-2.0 code with attribution; this checkout builds independently.

Verified the original XAP SHA-256 `98ac2b70cf870a7180778fda437657055838a14015a6f2a22f205eb024d24607` and all three main assembly hashes. Reports reproduce 986 entries, 929 nonempty files, 45,825,853 expanded bytes, 497 XNBs and 12 music streams. Inspection found five localization satellites rather than the plan's six; corrected the catalog and plan. All eight DLLs have metadata/resource inventories, with 2,264 IL bodies and 58 static constructors. All 63 custom templates parse to EOF. Data and the original path mapper distinguish six tutorial, 50 story and five bonus puzzle candidates from two train finale scenes. No original assembly was loaded or executed.

Added [behavior evidence](behavior-evidence.md), the [feature matrix](feature-matrix.md) and [inspection instructions](../foundation/inspection.md). Recorded frame-timing requests, platform call sites and concrete stereo risks: draw-time writes, multiple camera producers/effect consumers, viewport switching and final texture presentation. Full original strings, IL and parsed payloads remain ignored under `generated/inspection/`; SDK state/build products stay under ignored `out/`, `bin/` and `obj/`.

Validation: `python -m unittest discover -s tests -v` runs 13 authored-fixture tests. `python tests/check_stage0.py` runs the complete local inspection twice, verifies byte-identical reports/receipts and unchanged original hash/modification time, checks decoded IL branch boundaries and all template payload extents, rejects a modified XAP before building, preserves previous reports on rejection, and audits ignored/private paths against the actual `.gitignore`. The workspace has no `.git`; the ignore audit uses an isolated temporary repository under ignored `out/`, without initializing or committing this workspace. `inspect-game` is also checked through the PowerShell entry point. Tool identities: Python 3.12.1, .NET SDK 10.0.302 and runtime 10.0.10; mobile pins are deferred to Stage 1.

The user connected an original Windows Phone with ilomilo installed: the phone boots, but the game will not launch. Its installed version is unverified, so no original behavior comparison is available. No working emulator or port host/device run is recorded. This leaves gameplay reference work open without blocking Stage 0 acceptance. Next: Stage 1 authored smoke hosts and reproducible mobile toolchains; restore original-game launch/version identification when possible.

## 2026-11-21 Connected Lumia diagnosis

Identified the Lumia 640 XL (RM-1066), Windows 10 Mobile 15063.1868, and established read access through the installed legacy Microsoft SDK and USB Device Portal. Both installed retail games fail process creation with `0xC0EA0001` in a short ETW capture; the local Microsoft SDK defines it as no applicable app licenses found. The phone independently reports a 2015 clock through SDK metadata and HTTP headers. Clock confirmation and retesting remain pending. Recorded [the diagnosis and limitations](../foundation/phone-recovery.md); no gameplay success is claimed.

Retail save access is denied by both diagnostic paths, so neither original installation was overwritten or uninstalled. Prepared separate local recovery candidates from the user's existing supported XAPs as a last-resort option, without deploying them. Independently verified unchanged original fingerprints, valid recovery ZIP CRCs, identical entry lists, and byte equality for every entry except each phone manifest. Private diagnostics, device metadata, original material and recovery packages remain ignored. No phone dependencies, root patches or firmware changes were installed.

The user subsequently corrected the phone clock to 2026. Both original game launches still produced `0xC0EA0001`; a normal restart and third capture reproduced both failures. Preserved the before-clock, after-clock and after-restart traces privately. A separate ilomilo recovery installation began, but the user interrupted to require original-package rips before restoration. Device Portal confirms ilomilo (Recovery) was added under its separate product ID while both originals remain installed. Stopped the remaining installer process. No recovery gameplay check has been performed, and no Zombies recovery copy was deployed.

The new required sequence is verified original package/save backups followed by restoration from the supplied project XAPs. Built a private PC-only MTP copier using MediaDevices 2.0.0; its phone connection requests read access only and its copy path verifies each file against a second phone read. Connection and directory enumeration work, but protected filesystem exposure is pending phone-side Interop Tools interaction. No original package rip or save backup is complete. No restoration of the originals is authorized before that backup requirement is satisfied.

Installed the official Interop Tools Legacy 2.1.24.0 ARM bundle and its ARM dependencies separately. Microsoft's projection app remained black after permission was granted. Inspected the open-source WinPhoneProjection USB protocol and Microsoft input packets, then built a private live viewer that honors the transmitted image row stride and sends physical-coordinate touch events. Verified actual screen reception and successful phone navigation through Legacy onboarding and native provider selection to Interop Unlock. The user no longer needs to transcribe screens. Full filesystem access initially reverted; enabled Restore NDTKSvc and requested a normal phone restart before retrying protected-folder access. No original files have been ripped or replaced yet.

After activating the restored service, enabled Full Filesystem Access and restarted normally to activate protected user-profile access. Completed original installation exports (ilomilo: 932 files, 48,602,945 bytes; Zombies: 112 files, 77,847,287 bytes) and both complete app-data exports (`profile.imp`, 4,096 bytes; `savegame`, 88 bytes). Each copied file passed a hash comparison with an independent phone read, and final inventories were checked. A slow initial copy was checkpointed; a faster copier resumed only after matching the original inventory and reverified retained files. Both ZIP archives passed CRC and receipt-hash validation, with archive hashes recorded privately. These are installed-file exports, not exact Store XAPs or tested reinstallable retail packages.

With original backups verified, installed the separate Zombies recovery copy through the legacy SDK. Both retail originals remain installed. Restored each original save into its corresponding recovery identity and verified its SHA-256 after a separate SDK readback. Began recovery launch tracing; screen validation awaits renewed projection permission following the last restart. Do not claim gameplay success from SDK launch acceptance or a suspended process.

Separate 35-second per-game recovery traces now confirm both copies reach XNA content loading and rendering without `0xC0EA0001`. Ilomilo records 1,628 DevicePresent events and Zombies 1,846 (event counts include start/end pairs, not frame rates). The final package inventory retains both Store originals and both developer recovery identities, and both supplied XAP fingerprints remain unchanged. Visual gameplay remains unverified pending renewed phone projection permission. Documentation link checks pass; no commit was created.

## 2026-11-27 Stage 1 — authored smoke hosts

Added the solution, NuGet package locks, and a shared authored scene for DesktopGL, Android and iOS. The scene presents a procedural sprite and two-bone animated mesh, exercises input and OpenAL playback, and writes a PNG and JSON evidence when configured. The [smoke host guide](../foundation/smoke-hosts.md) records the build commands, toolchain versions, and Sideloadly workflow. The smoke apps contain authored assets generated in code.

Built and ran the DesktopGL Release host for 120 frames on macOS 27.2.1 ARM64 using .NET SDK 10.0.302 and MonoGame 3.8.6.1. GPU readback detected the sprite and skinned mesh. MonoGame reported the startup tone playing. Evidence is under ignored `out/smoke/desktopgl/`. The 13 authored Stage 0 tests and `tests/check_stage0.py` passed with Python 3.12.7 and the same .NET SDK.

Built Android Debug in locked mode with Android workload 36.1.2, Microsoft OpenJDK 21.0.11+10, Android API 36 revision 2, and Build Tools 36.1.0. The signed APK targets ARM64. ADB 37.0.3 found no Android device. The user deferred Android device work and prioritized iOS using Sideloadly for signing and installation. Removed the workspace-local Android workload after the build to recover disk space. The APK, locks, SDK and JDK remain available.

Built the iOS ARM64 simulator target and verified its locked restore using iOS workload 26.0.11017 and Xcode 26.0.1 build 17A400. An iPhone 16 Pro simulator on iOS 26.0 displayed the checkerboard and mesh. Readback verified both shapes and MonoGame reported the tone playing. The screenshot, render-target capture, and JSON are under ignored `out/smoke/ios/`.

Built an unsigned Release `ios-arm64` IPA in locked mode with `UseInterpreter=true` and `MtouchUseLlvm=false`. The build completed with zero warnings and errors. Generated native startup code selects Mono interpreter mode. Verified ZIP integrity, the ARM64 iPhone device binary, the bundle identifier, and the absence of original game assemblies and XAPs. Stopped the separate full AOT build after the interpreter IPA was ready. The IPA is under ignored `out/smoke/ios/interpreter/bin/` with SHA-256 `779f44c907635c97e58a2d6581edaa878657037f04974e3ed29dc9585c7636f5`.

The user signed and installed the IPA with Sideloadly 0.72, then confirmed the screen, touch response, and audible tone on the physical iPhone 16 Pro. Retrieved the JSON and render-target PNG using `xcrun devicectl device copy from`. The report identifies iOS 27.2.1 and records 1,608 drawn frames, successful sprite and mesh readback, 24 touch presses, 25 tone requests, and playback observed with no graphics or audio errors. Both files are under ignored `out/smoke/ios/`. The Stage 1 iOS gate passed for the authored scene. The Android physical run remains open and deferred.

## 2026-11-27 Stage 2 deterministic preparation and ABI validation

Added `prepare-game` for DesktopGL and iOS. The command verifies the XAP and eight input assembly fingerprints, publishes an immutable extraction, retargets the managed metadata, and validates the emitted assemblies against the selected runtime and MonoGame package. All five localization satellites retain their identities and resources. Each target rewrites 425 reader tables across 497 XNBs and preserves their serialized payload bytes. The [preparation guide](../foundation/preparation.md) records toolchain and reproducibility checks.

Both target reports contain 96 individually explained Stage 3 ABI diagnostics and zero unexplained references. The reports inventory 58 static constructors and identify reflection, content, storage and entitlement call sites for runtime validation. The [ABI checks](../compatibility/stage2-abi.md) describe the deferred references and acceptance policy. Game code inspection used metadata only.

The authored archive, transaction and ABI fixtures passed. Two fresh preparations per target produced identical files and receipts. A modified XAP and an injected unknown ABI diagnostic were rejected, and the previous prepared versions retained their original hashes. Stage 3 can now use the ABI reports to specify the compatibility bridge and guarded call-site changes.

## 2026-11-27 Stage 3 compatibility bridge and guarded patches

Built target-specific bridges from shared source against MonoGame 3.8.6.1. The bridge dispatches lifecycle and motion on the game thread and exposes the offline gamer-service state. Guide dialogs, online services and unsupported phone tasks report their missing providers. The trial branches stay intact and the bridge requires either trial simulation or a verified entitlement decision. Storage and media members bind to the destination runtime and MonoGame. Platform lifecycle wiring, entitlement integration, save behavior and WMA playback remain part of the game-host bring-up. [Compatibility bridge](../compatibility/stage3-bridge.md)

DesktopGL and iOS preparation both report zero ABI diagnostics and 16 guarded replacements. The local preparation integration rebuilt both destinations twice, verified the 497 XNB payloads and all receipts, and rejected invalid assembly, method-body and call-site guards. The desktop CLR loaded all 317 game types and five satellites with the prepared bridge. The synthetic bridge checks exercised the two lifecycle startup modes, callback thread ownership, sensor coalescing, offline service diagnostics and the matrix and SpriteBatch adapters.

## 2026-11-27 Stage 4 iOS imported IL probe

Built `Port.IosPayloadProbe` in Release with SDK 10.0.302, iOS workload 26.0.11017, Xcode 26.0.1 and MonoGame 3.8.6.1. On an arm64 iPhone 17 Simulator on iOS 27.2, the empty launch waited for files. The next launch executed the separately built fixture through a reflected generic list and returned 42. With the prepared assembly set staged, the app resolved 317 game types and all five satellites and instantiated `IloMilo.LevelDataReader` with the `SkinnedModel.LevelTemplate` generic target. A force quit and ordinary launch reproduced both passes from the same stored files. The runtime reported `IsDynamicCodeCompiled=false`. Launch reports and matching payload hashes are under ignored `out/payload-probe/`.

Built and verified the unsigned `ios-arm64` IPA. Generated startup selects `MONO_AOT_MODE_INTERP`. The archive contains the authored bridge and MonoGame, and the fixture and game inputs are staged separately. The physical iPhone showed as unavailable. Stage 4 remains open for physical execution after reboot and XAP import on iOS. [Probe workflow and IPA identity](../runtime/ios-payload-probe.md)

The smoke host and probe now read the shared official iOS bundle identifier `org.ilomilo.recompilation.smoke` from `Directory.Build.props`. Rebuilt the unsigned probe as build 2 and verified that its packaged identifier exactly matches the build 1 smoke IPA. [Probe installation](../runtime/ios-payload-probe.md#physical-device-gate)

The user installed build 2 with Sideloadly and opened the probe on the physical iPhone 16 Pro. Used `devicectl` to retrieve the waiting report, stage the fixture, and verify the imported value type returned 42. Staged the prepared assembly set and retrieved a fresh `ios-arm64` report on iOS 27.2.1. All 317 types and five localization satellites resolved, and the original level reader initialized against `SkinnedModel.LevelTemplate`. The game and fixture hashes match the tested Simulator inputs. The iPhone reboot check and on-device XAP import remain open. [Physical probe](../runtime/ios-payload-probe.md#physical-device-gate)

Build 3 prepares the eight assemblies directly from `Documents/Import.xap` on iOS using the existing guarded rewriter and ABI gate. The arm64 iPhone 17 Simulator on iOS 27.2 rejected an unsupported fingerprint and then imported the verified XAP. The import applied 16 guarded patches with zero ABI diagnostics. A fresh launch after moving the XAP out of Documents used the persisted payload, resolved 317 game types and five satellites, activated the level reader, and returned 42 from the separate reflected fixture. All eight assembly hashes match the Mac iOS output. Python 3.12 passed all 18 authored tests, and `tests/check_stage2.py` passed the DesktopGL and iOS preparation checks. Built the unsigned build 3 ARM64 IPA with the locked SDK 10.0.302, iOS workload 26.0.11017 and Xcode 26.0.1. The archive passed the package audit and its generated startup selects `MONO_AOT_MODE_INTERP`. [Build 3 workflow and evidence](../runtime/ios-payload-probe.md)

The user installed build 3 and opened the probe on the physical iPhone 16 Pro. Xcode confirmed build 3, and the retrieved `ios-arm64` report shows the fixture returned 42 and the original reader activated again from the existing Mac-prepared payload. Staged the supported XAP with `devicectl` after user confirmation. A fresh launch on iOS 27.2.1 reported `GameSource=xap-import` and passed ABI validation, fixture execution and reader activation. All eight prepared file hashes match the Simulator and Mac outputs. [Physical probe](../runtime/ios-payload-probe.md#physical-device-gate)

The user restarted the iPhone, unlocked it and opened the probe from the Home Screen. Retrieved the new report with `devicectl device copy from`. It records a distinct launch ID, `GameSource=persisted-xap`, .NET 10.0.10 and `IsDynamicCodeCompiled=false`. The fixture result, level reader activation, 317 types and all eight hashes match the first physical import. Stage 4 passed with the content-free interpreter host. Stage 5 starts with probing the original XNBs and validating iOS audio conversion. [Physical probe](../runtime/ios-payload-probe.md#physical-device-gate)

## 2026-11-27 Stage 5 original content and iOS audio probe

DesktopGL and the arm64 iPhone 17 Simulator now load all 497 XNBs from the verified input after local content preparation. The iOS probe preserves 484 XNBs byte for byte, including all 63 levels after registering their original reader name. It converts the unsupported DXT1 cubemap to RGBA8 with all faces and mips and retargets the 12 Song XNBs to AAC-LC/M4A. DesktopGL uses Vorbis/Ogg for diagnosis and preserves the DXT1 cubemap. FFmpeg decoded all WMA inputs to stereo 44.1 kHz PCM with durations matching the ASF metadata. The private receipts record source and output hashes and formats.

The iOS Simulator reported 60 ADPCM sound-effect state checks, all 12 AAC tracks passed seek, pause, resume and loop checks, and the render probe detected the animated character, textured tutorial cube and font. All 22 authored tests passed. The unsigned build 4 IPA passed the ARM64 interpreter and package audit. The verified private content ZIP was staged in the paired iPhone app container. The physical Stage 5 gate is open for the signed build, audible playback, interruption recovery and on-device memory evidence. [Stage 5 workflow and results](../runtime/ios-content-probe.md)

The user installed build 4 on the physical iPhone 16 Pro running iOS 27.2.1. The retrieved report passed all 497 XNB loads, 60 sound-effect state checks, and 12 music seek, pause, resume and loop checks. Every XNB hash matches the Simulator run. The capture verifies rendering of the animated character, textured tutorial cube and font. Resident memory peaked at 263.7 MiB, up 1.2 MiB across the music pass. The user confirmed that audible music resumed by itself after an interruption. The follow-up report contains no native interruption event. Stage 5 passed and Stage 6 is next. [Physical device results](../runtime/ios-content-probe.md#recorded-validation)

## 2026-11-27 Stage 6 original game bring-up

The iOS interpreter host and DesktopGL runner construct `WPGame.Game1` from the verified Windows Phone 1.2.0.0 preparation. Guarded changes route content and profile I/O through the host, restore the original entry assembly’s access to its engine, and expose errors caught by the original update wrapper. The session uses offline trial entitlement. The iOS reader retains mesh bytes from the XNB to handle the game’s vertex and index readback on OpenGL ES. The user completed one level on DesktopGL and confirmed sound and gameplay.

Build 6, with the established `org.ilomilo.recompilation.smoke` identifier, displayed the original title on an arm64 iPhone 17 Simulator and restarted with its staged ZIP set aside. The 800×480 offscreen diagnostic confirmed the camera override reached BasicEffect and SkinnedEffect with zero updates during the captured draw. The 5:3 surface centered the original UI within the 1440×960 viewport. Preparation and guard checks passed on both platforms, along with 22 Python tests and the DesktopGL bridge suite. The device IPA passed integrity, bundle identifier, game-material exclusion and bridge identity checks. The next validation is a signed physical-iPhone launch, completion with touch and audio, and progress retention after a process restart. [Stage 6 workflow and evidence](../runtime/ios-game.md)

Build 7 packages the same game code as **ilomilo** under `org.ilomilo.recompilation` with the supplied app icon. The .NET iOS workload uses Xcode 26.0.1 and the build overrides `ACToolPath` to invoke Xcode 27.2 for the asset catalog. The standalone Simulator build displayed the original title. The device IPA passed its manifest, icon, bridge and payload audit. [Current build and hashes](../runtime/ios-game.md#validation)

On the iPhone, signed build 7 aborted before payload staging. The equivalent Simulator launch identified `UIApplicationDelegate.set_Window` throwing `ModelNotImplementedException` while showing the missing-payload instructions. Staging the verified ZIP brought build 7 to the original title on the phone. The user then reported unresponsive touch. MonoGame encodes Moved as 1 and Released as 3, while the original input switch dispatches 1 as release and 3 as movement. Build 8 implements the delegate window and translates the touch state at the guarded switch call site. The Simulator showed the missing-payload message and stayed running. The bridge state checks and iOS ABI verification passed. Physical touch and level completion remain open. [Build 8 and matching payload](../runtime/ios-game.md#validation)

Signed build 8 reached the iPhone title using the verified replacement payload. The user still could not advance. The title update polls Enter, the left mouse button, A and Start. The original touch callback handles menus and the level, while the title expects the release edge from its separate button state machine. Build 9 routes title-screen touches through the four guarded left-button reads and retains the build 8 touch-state mapping. The IPA bridge and replacement payload match the iOS preparation receipt. [Build 9 and matching payload](../runtime/ios-game.md#validation)

The signed build 9 installation initially selected the retained build 8 payload. Copied the matching ZIP and relaunched the app. The selection file matched the build 9 payload hash, and the user confirmed that tapping the title advanced on the physical iPhone.

Build 10 adopts the native landscape viewport and expands the camera projection and visibility bounds to cover it. The original UI stays centered, and touch uses the same transform. The iPhone 17 Simulator title filled the 2622×1206 screen from a 1044×480 render surface. The offline edition now allows the original full-game progression. Bridge checks cover the expanded surface on wide and tall displays and the entitlement setting. [Stage 6 validation](../runtime/ios-game.md#validation)

The user confirmed Stage 6 validation on physical iPhone hardware.

## 2026-11-27 Stage 7 iOS input, lifecycle, and saves

Build 14 uses a safe-area-aware UI with native display coverage, preserves multitouch contacts and drag coordinates, and cancels held touches on focus and orientation changes. The host coordinates native interruption state with the original music callbacks and refreshes its presentation resources on graphics resets. Saves preserve the original bytes at the game boundary, support legacy profiles, publish atomically, and can recover the previous valid copy. A broken replacement ZIP leaves the existing payload selected.

Locked DesktopGL and iOS preparation and all 22 Python tests passed. Bridge checks passed for touch mapping, save recovery and payload replacement. The unsigned ARM64 IPA passed its package audit. The physical iPhone updated in place to signed build 14 and opened the existing legacy profile with an unchanged hash. The iPhone Simulator reached the title, resumed the song after a foreground transition, and reopened the same profile after a force relaunch and a valid ZIP replacement. A corrupt ZIP left the previous payload selected. [Stage 7 validation](../runtime/ios-game.md#stage-7)

## 2026-11-28 iOS port closeout

The maintainer accepted the port based on stable gameplay, good performance, and good thermals. The plan closed with the local build, Sideloadly, and Files-based XAP workflow documented. The plan preserves the scope of the physical-device and Simulator results. [iOS port closeout](../plans/finished/2026-11-19-ios-port.md)

The existing local IPA was build 24 (`0.1.0`, `org.ilomilo.recompilation`). ZIP integrity and bundle metadata checks passed. The archive includes the FFmpeg license. A filename scan found zero XAPs, staged payloads, original game assemblies, or signing files. Its SHA-256 is `5bb7901202afab299f9e10d3fb3c73712584c200ba296f32212955f346e023a8`.

## 2026-11-28 Stage 10 Android smoke builds

The Windows AVD is `Medium_Phone_API_37.0` with an x86_64 image. It is the first runtime target. Meta Quest in flat-panel mode supplies physical ARM64 coverage. The smoke app uses the same Android activity on both targets. [Android validation plan](../plans/in-progress/2026-11-28-android-port.md) · [Smoke host guide](../foundation/smoke-hosts.md#android-smoke-hosts)

Restored .NET SDK 10.0.302's Android workload 36.1.2 in the workspace-local SDK and used Android API 36 revision 2, Build Tools 36.1.0, Platform Tools 37.0.3, and Temurin 21.0.11+10. Locked Debug builds passed with zero warnings and errors for both RIDs. The signed APKs use `org.ilomilo.recompilation.smoke`, version `0.1.0`, build `1`, and target SDK 36. Both passed APK signature and archive checks. Each contains OpenAL and the native libraries for its declared ABI.

| RID | Build SHA-256 |
| --- | --- |
| `android-x64` | `1155b0b1b946d54f445d961509f20a435570f401b66b21a0da8927756391e150` |
| `android-arm64` | `b16b00fd2cc1d06ef7694295f48c6bf46a7187ab3c31ba50778b8b0ce1dcc506` |

The signed APKs are in the SDK's per-RID Debug output folders. Build logs are under `out/smoke/android/`.

### Emulator runtime

The x64 Debug APK passed on `Medium_Phone_API_37.0` with Android 17 (API 37), emulator 37.3.10, WHPX, and the emulator's SwiftShader OpenGL ES 3.0 translator. The streaming APK install timed out. A non-streaming install registered the APK before the initial guest stopped responding to ADB. The successful run restarted the same AVD headless and read-only with `-no-snapshot -gpu swangle -memory 3072 -cores 3`.

The 480×270 render-target capture verifies the checkerboard and skinned mesh. Two display captures confirmed that the mesh pose changed. The app resumed in the same process after Android Home and accepted a tap after returning. The smoke report recorded 187 drawn frames, three simulated taps, four tone requests, and no graphics or audio errors. A separate emulator recording confirmed the checkerboard's touch tint and the 440 Hz tone in its audio track.

The 2400×1080 display capture shows the 1920×1080 smoke scene aligned to the left edge, with the remaining 480 pixels black on the right. Track centering this surface with the Stage 12 screen geometry work. The screenshot, report, logcat, and audiovisual evidence are under `out/smoke/android/android-x64/`.

### Quest runtime

The maintainer confirmed the flat-panel smoke test passed and supplied a headset screenshot showing the checkerboard, skinned mesh, and panel pointer. This closes Stage 10. The headset model, Horizon OS build, and instrumentation report were unavailable in this run.

## 2026-11-28 Stage 11 Android preparation and payload probes

The Android x64 and ARM64 profiles each verified the full ABI with zero diagnostics. Each applies 61 guarded patches and prepares the three game assemblies, five localization satellites, and matching Android bridge. All 497 XNB payloads stayed byte-identical after reader-table retargeting. The separate content preparation preserved the 497-XNB inventory and all 60 sound effect entries, converted 12 songs to AAC-LC, and converted the cubemap to RGBA8. FFprobe verified all 12 tracks, and the converted track hashes matched across the two profiles. [Android preparation](../foundation/preparation.md#android)

Both locked Debug APKs passed signature, manifest, native ABI, and archive checks. The packages contain the authored fixture and the same Android bridge bytes used for static verification. Both use `org.ilomilo.recompilation.payloadprobe`, version `0.1.0`, build `1`. Build and package records are under `out/android-stage11/`. [Android payload probe](../runtime/android-payload-probe.md)

| RID | Probe APK SHA-256 |
| --- | --- |
| `android-x64` | `59c7b4917b5ede8a937e3a7df8eb962f66c99f52d862502364300fc49b792429` |
| `android-arm64` | `58cb4b60f695a80cf8f44a0b728dfb8a35b015a257d4b95970f68f1b3fb4880d` |

All 22 Python tests and the authored ABI metadata checks passed on Windows. The authored fixture returned 42 on the x64 emulator and Quest 3. Both Debug probes verified all eight staged assembly hashes and resolved 317 types and five satellites on relaunch. The original level reader activated against its prepared target on both. These runs used the Mono interpreter. XNB deserialization, audio playback, and lifecycle checks remain open. [Runtime validation](../runtime/android-payload-probe.md#runtime-validation)

## 2026-11-28 Stage 11 Android content and audio probe

The signed Debug build 4 was installed on the x64 emulator and Quest 3. Both targets received all 925 private files and verified the eight assembly and 12 song hashes. Both reached MonoGame startup and produced no first frame or runtime report. Stage 11 remains open for the XNB, rendering, audio, and lifecycle checks. [Build 4 validation](../runtime/android-content-probe.md#build-4-validation)

## 2026-11-29 Stage 12 Android gameplay host

The Android gameplay APK uses the shared presentation, touch mapping, lifecycle and save code. The local staging flow publishes the prepared payload separately from saves. Both private archives matched their 925-file preparation receipts. The x64 emulator independently verified all 925 staged files and displayed the Retry screen when the payload was absent. DesktopGL bridge checks and the game runner build passed.

On the emulator, build 6 reached the MonoGame loop and timed out before drawing. The Java debugger sampled the main thread inside MonoGame's Android resume callback. The emulator still launches the Stage 10 smoke APK. Level completion, persistence during gameplay, and the Quest run remain open. [Emulator bring-up](../runtime/android-game.md#emulator-bring-up)

Build 6 also opened the verified ARM64 payload on Quest 3. The maintainer saw a blank panel. The app log shows the MonoGame loop started, and Horizon OS reported a pause and destroy timeout when closing the panel. [Quest 3 bring-up](../runtime/android-game.md#quest-3-bring-up)

The maintainer reproduced the blank panel on Quest build 6. Diagnostic build 8 used CoreCLR on the emulator and drew the Southend Interactive startup screen after several minutes. It continued loading game assets after the initial ADB timeout. The ARM64 version passed package validation and installed on Quest with all 925 staged files verified. [Android bring-up](../runtime/android-game.md#emulator-bring-up)

The maintainer reached the menu on Quest build 8 and found that pointer presses did not activate its controls. The Quest reports Android emulated touch, while the original engine enabled touch input only when MonoGame detected a physical touchscreen. Build 9 enables the existing touch path for devices that report emulated touch and makes CoreCLR the default for the Android gameplay APK. [Quest bring-up](../runtime/android-game.md#quest-3-bring-up)

The maintainer confirmed controller input worked in build 9 and reported a failed in-game exit followed by a failed launch. Build 10's Android payload uses the existing iOS patches to remove the Exit icon and its legacy quit actions. [Quest bring-up](../runtime/android-game.md#quest-3-bring-up)

Installed build 10 on Quest and verified all 925 files. The previous launch log showed the original engine rejected a second instance in the retained Android process before it created a graphics device manager. Build 11 keeps a single launcher task and ends the process after the panel finishes and the host completes teardown. [Quest bring-up](../runtime/android-game.md#quest-3-bring-up)

The build 11 install interrupted a build 10 level load. Android recorded the process exit as `PACKAGE UPDATED`. The next user run loaded the level in build 11, accepted controller input and committed the profile. The user reported black puzzle cubes. The level mesh merger populated only RGB in its vertex colors. Build 12 writes opaque alpha in the same guarded call and adds a foreground accelerometer listener for Android devices that advertise the sensor. The existing iOS host uses Core Motion and the shared Windows Phone motion bridge. [Quest bring-up](../runtime/android-game.md#quest-3-bring-up)

Build 12 reached the first level on the Android emulator after a clean boot and showed textures on the puzzle cubes. The emulator sensor service confirmed the game's listener, and changing simulated acceleration moved the in-game camera. The shared bridge tests passed. Physical iPhone tilt and Quest rendering for this build remain open. [Emulator bring-up](../runtime/android-game.md#emulator-bring-up)
