# Android content and audio probe

The Android activity runs the shared content probe used on iOS against the Android build of MonoGame. It loads all 497 XNBs, checks the 60 sound effects, and runs seek, pause, resume and loop checks for all 12 converted songs. The scene uses the prepared character, tutorial cube, font, and cubemap. The report records render readback, audio states, playback clocks, and peak process and managed memory.

The prepared music stays in app storage. The Android reader resolves each Song XNB reference to a local file URI and preserves its serialized duration for the playback probe. [MonoGame Song reader](https://raw.githubusercontent.com/MonoGame/MonoGame/v3.8.6.1/MonoGame.Framework/Content/ContentReaders/SongReader.cs)

## Build and stage

Use the pinned Android SDK, JDK and .NET workload from the smoke host guide. Reuse the debug keystore and build the probe in Debug with its checked-in package lock. Use `android-x64` for the emulator and `android-arm64` for Quest. [Android smoke build setup](../foundation/smoke-hosts.md#android-smoke-hosts)

```powershell
$rid = 'android-x64'
$debugKey = Join-Path $PWD 'out/smoke/android/debug.keystore'
dotnet build tests/Port.AndroidContentProbe -c Debug -r $rid -p:RestoreLockedMode=true "-p:_ApkDebugKeyStore=$debugKey"
```

The signed APK is `org.ilomilo.recompilation.contentprobe-Signed.apk` under `tests/Port.AndroidContentProbe/bin/Debug/net10.0-android36.0/<rid>/`. Prepare the matching Android version and pass its directory to the content preparation tool. Keep each ZIP in its fixed private location. [Android preparation](../foundation/preparation.md#android)

```sh
python tools/content-prepare/prepare.py --prepared "$prepared" --ffmpeg "$ffmpeg" \
  --probe-zip "private/android/$rid/ContentProbe.zip"
```

On an approved target, set `serial` to its exact ADB serial and `payload` to the prepared content directory printed by the preparation tool. Stage the files from that verified directory. Use a POSIX shell for the binary transfer.

```sh
app=org.ilomilo.recompilation.contentprobe
apk="tests/Port.AndroidContentProbe/bin/Debug/net10.0-android36.0/$rid/$app-Signed.apk"
archive="private/android/$rid/ContentProbe.zip"
sha=$(sha256sum "$archive" | cut -d ' ' -f 1)
stage="files/ContentProbe/.stage-$sha"
destination="files/ContentProbe/$sha"
adb -s "$serial" install -r "$apk"
adb -s "$serial" shell am force-stop "$app"
if ! adb -s "$serial" shell run-as "$app" test -d "$destination"; then
    adb -s "$serial" shell run-as "$app" mkdir -p "$stage" || exit 1
    tar -C "$payload" -cf - . | adb -s "$serial" exec-in "run-as $app toybox tar -x -f - -C $stage" || exit 1
    count=$(adb -s "$serial" shell "run-as $app sh -c 'find $stage -type f | wc -l'")
    [ "$count" -eq 925 ] || exit 1
    adb -s "$serial" shell run-as "$app" mv "$stage" "$destination" || exit 1
fi
printf '%s\n' "$sha" | adb -s "$serial" exec-in "run-as $app sh -c 'cat > files/ContentProbe.sha256.tmp'"
adb -s "$serial" shell run-as "$app" mv files/ContentProbe.sha256.tmp files/ContentProbe.sha256
```

If the emulator's streaming install stalls, retry it with `--no-streaming`. The report identifies the prepared input by its archive fingerprint. Open **ilomilo content probe** and keep the app foregrounded while the automatic playlist runs. Tap the scene after the checks to replay a track, then exercise background and foreground transitions. Android lifecycle entries carry an event timestamp and a separate sample timestamp because the game thread reads the playback clock when it processes the event. On Quest, check sound from the headset and exercise headset sleep/wake.

```sh
mkdir -p "out/android-stage11/$rid"
adb -s "$serial" exec-out run-as "$app" cat files/content-probe.json > "out/android-stage11/$rid/content-probe.json"
adb -s "$serial" exec-out run-as "$app" cat files/content-probe.png > "out/android-stage11/$rid/content-probe.png"
```

## Build 4 validation

Both Debug APKs passed signature, manifest, native ABI, and archive checks. The x64 emulator and Quest 3 each received the matching 925-file private payload. The staged hashes matched for all eight assemblies and 12 songs.

| Target | APK SHA-256 |
| --- | --- |
| PC emulator, Android 17 (API 37) | `0feb0d51fb59801ad6f307f5c09f95a83ebd1a570c5d1390a52f0aa9bc943d57` |
| Quest 3, Android API 34 | `d9ecc37e04a97e1e479558aede6d1107cc0c0f940de62702f11340481908f402` |

Both targets opened the staged directory and reached the call to `Game.Run()`. Neither produced a first frame or a content report. The awake Quest also timed out while ADB waited for launch. XNB loading, scene rendering, audio playback, and lifecycle checks remain open. Startup logs and staged file hashes are under `out/android-stage11/android-x64/` and `out/android-stage11/android-arm64/`.
