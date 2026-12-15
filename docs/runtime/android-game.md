# Android gameplay host

The `Port.AndroidPlayer` activity opens a locally prepared payload through the shared game host. The gameplay APK uses a standard resizable landscape activity and the CoreCLR runtime that reached the menu on Quest 3. CoreCLR on Android is experimental in .NET 10. The Stage 10 smoke APK remains available under its own package ID. [CoreCLR on .NET 10 Android](https://learn.microsoft.com/dotnet/maui/deployment/runtimes-compilation?view=net-maui-10.0#coreclr-on-android-and-ios)

## Build and stage

Build 13 and later require the WMA decoder for the selected RID. Set `ANDROID_NDK_HOME` to the Android NDK directory and run the following from the repository root in Bash with GNU Make. The script verifies the FFmpeg source archive and writes the shared library under `out/android-wma/<rid>/`. Use the same RID for the decoder and APK. [FFmpeg source releases](https://ffmpeg.org/releases/) · [Android NDK toolchain](https://developer.android.com/ndk/guides/other_build_systems)

```sh
mkdir -p out/deps/cache
curl -fL https://ffmpeg.org/releases/ffmpeg-8.0.1.tar.xz -o out/deps/cache/ffmpeg-8.0.1.tar.xz
bash src/Port.AndroidPlayer/Native/build-wma.sh android-x64
```

Use the pinned Android SDK and debug keystore from the smoke host guide. Build each target into its normal SDK output path. [Android smoke build setup](../foundation/smoke-hosts.md#android-smoke-hosts)

```powershell
$rid = 'android-x64' # Use android-arm64 for Quest.
$debugKey = Join-Path $PWD 'out/smoke/android/debug.keystore'
dotnet build src/Port.AndroidPlayer -c Debug -r $rid -p:RestoreLockedMode=true "-p:_ApkDebugKeyStore=$debugKey"
```

The SDK resolves the CoreCLR runtime pack for the selected RID. Build 8 used the same runtime through an explicit build option.

The Release SDK output for each RID contains the signed `org.ilomilo.recompilation-Signed.apk`. The distribution export uses the filename `ilomilo-<version>-<arch>-android.apk` in the same directory.

## First-launch import

When the app cannot find a playable XAP, tap **Choose XAP** and select the verified ilomilo v1.2.0.0 XAP. **Choose Textures** accepts the ilomilo Plus PC ZIP, Xbox 360 base package, or Xbox 360 Autumn Tale package. Starting with build 15, you can select these files in either order and start the import with **Begin Import**. Android converts the 12 original WMA tracks and any supported enhanced songs to PCM WAV. The same optional packages can also supply enhanced textures and sound effects.

The importer follows Android’s rotation setting, stacks its buttons in narrow windows, and opens the system document picker. The game requests landscape when it starts. Android can override its orientation in some windowing modes. [Android activity orientation](https://developer.android.com/reference/android/app/Activity#setRequestedOrientation(int))

To use the directory scan, put the XAP and any optional packages directly in `Android/data/org.ilomilo.recompilation/files/Documents/` and tap **Rescan Documents**. A Documents XAP offers **Keep XAP** and **Delete XAP** after import. A file selected through the picker stays in its original location. Further launches load installed content from app storage and offer any new enhancements found in Documents.

The app checks for enhancements silently at startup. If it finds new upgrades, it offers to import them before the game starts.

Build 16 applies the same four main-menu patches to on-device imports as developer-staged Android payloads. They remove the X icon and suppress the quit action, confirmation, and Back shortcut. Imports created by earlier builds require a fresh XAP import to apply these patches.

## Developer payload staging

Prepare the matching RID and convert its content as described in the preparation guide. Build a fresh gameplay archive from that preparation so it includes the current main-menu patches. The APK and private payload are separate files. [Android preparation](../foundation/preparation.md#android)

```sh
python tools/content-prepare/prepare.py --prepared "$prepared" --ffmpeg "$ffmpeg" \
  --probe-zip "private/android/$rid/GamePayload.zip"
```

On an approved target, set `serial` to its exact ADB serial and `rid` to the target RID. Use a POSIX shell and set `payload` to the prepared content `payload` directory. Transfer the payload as a TAR with `adb push` and verify its hash inside app storage before extracting it. Use the matching ZIP fingerprint for the version directory. [Android Debug Bridge](https://developer.android.com/tools/adb#copyfiles)

```sh
app=org.ilomilo.recompilation
apk="src/Port.AndroidPlayer/bin/Debug/net10.0-android36.0/$rid/$app-Signed.apk"
archive="private/android/$rid/GamePayload.zip"
transfer="private/android/$rid/GamePayload.tar"
sha=$(sha256sum "$archive" | cut -d ' ' -f 1)
root=files/GamePayload
stage="$root/.stage-$sha"
version="$root/$sha"
adb -s "$serial" install --no-streaming -r "$apk" || exit 1
adb -s "$serial" shell am force-stop "$app"
if ! adb -s "$serial" shell run-as "$app" test -d "$version"; then
    tar --format=ustar -C "$payload" -cf "$transfer" . || exit 1
    expected=$(sha256sum "$transfer" | cut -d ' ' -f 1)
    upload=$(adb -s "$serial" shell mktemp '/data/local/tmp/ilomilo-stage12.XXXXXXXX') || exit 1
    trap 'adb -s "$serial" shell rm -f "$upload"' EXIT
    adb -s "$serial" shell run-as "$app" mkdir -p "$stage" || exit 1
    adb -s "$serial" push "$transfer" "$upload" || exit 1
    adb -s "$serial" shell "cat $upload | run-as $app sh -c 'cat > $root/staging.tar'" || exit 1
    actual=$(adb -s "$serial" shell run-as "$app" sha256sum "$root/staging.tar" | cut -d ' ' -f 1)
    [ "$actual" = "$expected" ] || exit 1
    adb -s "$serial" shell run-as "$app" toybox tar -xf "$root/staging.tar" -C "$stage" || exit 1
    adb -s "$serial" shell run-as "$app" rm -f "$root/staging.tar"
    count=$(adb -s "$serial" shell "run-as $app sh -c 'find $stage -type f | wc -l'")
    [ "$count" -eq 925 ] || exit 1
    adb -s "$serial" shell run-as "$app" mv "$stage" "$version" || exit 1
fi
adb -s "$serial" shell "echo $sha | run-as $app sh -c 'cat > $root/current.tmp'" || exit 1
adb -s "$serial" shell run-as "$app" mv "$root/current.tmp" "$root/current"
```

Open **ilomilo**. If the app was opened before the payload was staged, tap **Rescan Documents** in build 13 or **Retry** in build 12. Saves live in `Android/data/org.ilomilo.recompilation/files/Documents/Saves/`. On the first launch after updating, the game copies valid saves from its old internal `files/Saves/` directory and preserves the originals. A valid save already in Documents takes priority. Close the game before copying the folder to or from another device.

```sh
adb -s "$serial" shell run-as "$app" cat files/game.log
adb -s "$serial" shell ls -l "/sdcard/Android/data/$app/files/Documents/Saves"
```

## Gameplay checks

**Options → FPS limit** cycles through **30**, **60**, **120** and **unlocked**. The default is **unlocked** and the selection is saved on the device. **Audio** opens the original sound effects and music volume sliders. Gameplay timing is independent of rendering, and `game.log` reports the average rendered FPS every five seconds of play. [Android display refresh rates](https://developer.android.com/games/optimize/display-refresh-rate-change)

Start on the emulator. Open the menu, check that it has no Exit icon, complete a level with character switching, and close the app through the system. Cold-launch again and verify the completion is retained. Exercise Android Back, Home and resume, and a change in display dimensions. Check the game's title, touch hit targets, and audio after each return. To trace presses and releases or capture the presentation viewport, create `files/ProbeTouch` or `files/ProbePresentation` in app storage before launch.

On Quest, run the same level with the controller pointer. Check press, drag, release and cancellation, then resize the panel and test resume after sleep. Record actual effects and music audibility on the headset. [Stage 12 acceptance checks](../plans/in-progress/2026-11-28-android-port.md#stage-12-reach-one-complete-level-and-finish-android-platform-integration)

Android devices that advertise an accelerometer feed the original tilt camera. The host converts Android readings to the portrait-axis g values expected by the Windows Phone game and pauses sensor delivery when the app loses focus. The Quest 3 tested here advertises no Android accelerometer for the flat app. Test phone tilt with the Android emulator's accelerometer or a handset. [Android accelerometer conventions](https://developer.android.com/reference/android/hardware/SensorEvent#values) · [Emulator sensor controls](https://developer.android.com/studio/run/emulator-console#sensors)

## Emulator bring-up

Both Debug build 6 APKs passed signature, archive, and native ABI checks. The packages use Android target SDK 36. The current SDK output paths contain build 12 for x64 and ARM64.

| RID | APK SHA-256 |
| --- | --- |
| `android-x64` | `f5ab3addba56d4e2e1a9381310cc3129ed79c3dc27ee10a2d8bef85cad7ea48e` |
| `android-arm64` | `99e0f8bae2ffb4ac17239cb0d73d95df8afd55401879322de2f0d0e9089794bb` |

On Android 17 (API 37), the gameplay host displays the native Retry screen with no payload. Tapping Retry after staging opens the payload. The staged copy matches all 925 file hashes in the preparation receipt. The Stage 10 smoke app still opens on the same emulator.

During the gameplay start, build 2 recorded the MonoGame loop start and remained in the activity creation callback. Deferring startup until the view attached in builds 3 and 4 reached the same first-frame blocker with the JIT and interpreter, respectively. Build 6 returned from `Game.Run()`, then ADB timed out waiting for a first frame. The Android main thread was in MonoGame's `AndroidGameActivity.n_onResume` when sampled with the Java debugger. The startup logs, Java stack, and package records are under `out/android-stage12/`.

The managed debugger sampled the UI thread waiting in `EventWaitHandle.Set()` from `MonoGameAndroidGameView.Resume()`. The MonoGame long-running worker was in `Debugger` initialization and `AppContext.GetData()` in the same sample. The managed capture was taken on the emulator and is under `out/android-stage12/android-x64/managed-stack.log`.

Diagnostic build 7 initialized the debugger switch and signaled an auto-reset event from the main thread before MonoGame or the payload opened. It stalled on `AutoResetEvent.WaitOne(0)` with the main thread again waiting for the `WaitSubsystem` lock. The ordinary launcher source omits this experiment. The diagnostic stack is under `out/android-stage12/android-x64/warmup-stack.log`.

Diagnostic build 8 used the unchanged game host with `UseMonoRuntime=false`. The x64 APK passed signature and ABI checks, and its native libraries confirmed it carried CoreCLR. Android completed resume, created the game's surface, and drew the Southend Interactive startup screen. Startup took several minutes on the emulator. The initial ADB launch and capture commands timed out before the app progressed. The game then continued loading its own models and effects. The capture and log are under `out/android-stage12/android-x64/`. [CoreCLR on .NET 10 Android](https://learn.microsoft.com/dotnet/maui/deployment/runtimes-compilation?view=net-maui-10.0#coreclr-on-android-and-ios)

Build 12 installed on the Android 17 x64 emulator and all 925 staged files matched their hashes. The first level in the first story rendered textured cubes. The game registered an accelerometer listener at a 20 ms sampling interval. Switching between two simulated acceleration vectors moved the camera around the stationary characters. The level and tilt captures are under `out/android-stage12/android-x64/`.

## Quest 3 bring-up

Build 6 installed as **ilomilo**, and all 925 staged file hashes matched the preparation receipt. The maintainer launched the app and saw a blank panel. The game log shows the ARM64 payload opened and `Game.Run()` returned. Horizon OS later logged an activity pause timeout and killed the process after a destroy timeout. The launch log and install record are under `out/android-stage12/android-arm64/`.

CoreCLR build 8 passed signature, archive, and ARM64 checks and installed as **ilomilo**. The device reverified all 925 staged files and selected the same payload. The maintainer reached the menu in the headset and reported that controller pointer presses did not activate its controls. The APK SHA-256 is `f74816f94dc26dfc0602bb2480a96f4484ad25fc62fc8cfdaa4b6ab90f83a112`.

The Quest reports `android.hardware.faketouch` and lacks `android.hardware.touchscreen`. MonoGame's Android touch capability checks the touchscreen feature, and the original engine uses that result to enable its touch input. Build 9 enables the engine's existing touch mode on Android devices that report emulated touch. Controller presses can then use the shared touch mapping also used on iOS. [Horizon OS panel input](https://developers.meta.com/vr/documentation/android-apps/features-overview/#input)

The signed build 9 update was installed on the Quest under the label `ilomilo`. All 925 staged payload files passed hash verification. The maintainer confirmed gameplay responded to the controller and reported that the main menu's X failed to close the app. The next launch also failed.

Build 10's matching payload applies the same guarded main-menu patches as iOS. It omits the Exit icon and disables the legacy quit action, confirmation and Back shortcut. Close the app from the Quest panel or Android's system controls.

Build 10 passed APK signature and ABI checks for ARM64 and x64. Each matching archive passed all 925 file hash checks, and both preparation reports recorded the four main-menu patches.

The build 9 log captured before the update shows the original engine refused to create another instance in the same process. Its constructor returned before registering the graphics device manager. The original engine also retains its loaded-game flags in static fields. Build 11 uses Android's `singleTask` launch mode and ends the game process after an explicit activity finish and teardown. Backgrounding the panel lets the current session resume. Build 11 uses the same private payload as build 10. [Android activity lifecycle](https://developer.android.com/guide/components/activities/activity-lifecycle) · [Activity launch modes](https://developer.android.com/guide/topics/manifest/activity-element#lmode)

Build 11 installed on Quest as **ilomilo**, and all 925 staged files were verified again. Closing and reopening from the Quest panel remains to be tested on the headset.

The maintainer loaded a level in build 11 and reported black puzzle cubes while the characters, sky and HUD rendered. The original mesh merge assigns baked red, green and blue values and leaves alpha at zero. Build 12 sets alpha to opaque at that guarded site. Its signed ARM64 and x64 APKs and matching payloads passed verification.

Level completion and save and restart during gameplay remain open on both targets.
