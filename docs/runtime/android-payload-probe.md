# Android payload probe

The probe copies the authored IL fixture from the APK to app-private storage and loads it through the default assembly load context. It checks reflection and a closed generic list containing the imported value type. With the Android-prepared assemblies staged in app storage, it also resolves the game types and five localization satellites and activates the level reader against its cross-assembly generic target. It writes the results to `files/payload-probe.json`.

## Build

Use the same .NET executable, Android workload, SDK and JDK as the Android smoke host. Use Debug for ADB access to the probe's private storage. [Android smoke toolchain](../foundation/smoke-hosts.md#android-smoke-hosts)

```powershell
$env:AndroidSdkDirectory = Join-Path $env:LOCALAPPDATA 'Android/Sdk'
$env:JavaSdkDirectory = $env:JAVA_HOME
$androidBuild = New-Item -ItemType Directory -Force 'out/smoke/android'
$debugKey = Join-Path $androidBuild.FullName 'debug.keystore'
dotnet build tests/Port.AndroidPayloadProbe -c Debug -r android-x64 -p:RestoreLockedMode=true "-p:_ApkDebugKeyStore=$debugKey"
dotnet build tests/Port.AndroidPayloadProbe -c Debug -r android-arm64 -p:RestoreLockedMode=true "-p:_ApkDebugKeyStore=$debugKey"
```

The signed APK is `org.ilomilo.recompilation.payloadprobe-Signed.apk` under `tests/Port.AndroidPayloadProbe/bin/Debug/net10.0-android36.0/<rid>/`. It includes the authored fixture as an asset. The local game assemblies are staged separately from a verified preparation for the matching RID. [Android preparation](../foundation/preparation.md#android)

## Run on an approved target

The examples use a POSIX shell. Set `serial` to the target listed by `adb devices -l`. Use `android-x64` on the PC AVD or `android-arm64` on Quest. Set `prepared` to the version directory printed by the preparation command.

```sh
serial=SERIAL_FROM_ADB
rid=android-x64
prepared=private/prepared/android-x64/PREPARED_VERSION
app=org.ilomilo.recompilation.payloadprobe
apk="tests/Port.AndroidPayloadProbe/bin/Debug/net10.0-android36.0/$rid/$app-Signed.apk"
adb -s "$serial" install --no-streaming -r "$apk"
```

Open **ilomilo payload probe**. With empty app data, the fixture should report **passed** and prepared game code should report **waiting**. For the prepared game check, stop the probe and stage the eight assembly files.

```sh
adb -s "$serial" shell am force-stop "$app"
for file in IloMilo.dll SkinnedModel.dll WPGame.dll \
    de-DE/IloMilo.resources.dll es-ES/IloMilo.resources.dll \
    fr-FR/IloMilo.resources.dll it-IT/IloMilo.resources.dll sv-SE/IloMilo.resources.dll
do
    directory=$(dirname "$file")
    adb -s "$serial" shell run-as "$app" mkdir -p "files/CompatibilityPayload/$directory" || break
    adb -s "$serial" exec-in "run-as $app sh -c 'cat > files/CompatibilityPayload/$file'" < "$prepared/payload/$file" || break
done
```

Open the probe again and retrieve its report. Expect `Fixture.Details.Result=42`, passed fixture and game statuses, and successful activation of `IloMilo.LevelDataReader` for `SkinnedModel.LevelTemplate`. Match the reported architecture and assembly hashes against the prepared payload.

```sh
mkdir -p "out/android-stage11/$rid"
adb -s "$serial" exec-out run-as "$app" cat files/payload-probe.json > "out/android-stage11/$rid/payload-probe.json"
```

## Runtime validation

The authored fixture returned `42` on both targets. The maintainer's headset screenshot captured the Quest before staging, with the fixture passed and the prepared game code waiting. After staging, all eight file hashes matched the preparation receipt on each target. Relaunch generated a fresh report, resolved 317 game types and all five localization satellites, and activated `IloMilo.LevelDataReader` for `SkinnedModel.LevelTemplate`.

| Target | Runtime evidence |
| --- | --- |
| Windows x86_64 AVD | `Medium_Phone_API_37.0`, Android API 37. The package registered after the initial installer command timed out. Both probe phases passed. |
| Meta Quest 3 | ARM64 flat panel, Android API 34, Android display build `UP1A.231005.007.A1`. Both probe phases passed. |

Both reports identify .NET 10.0.10 and MonoGame 3.8.6.1. The Debug probe uses the Mono interpreter and reported `IsDynamicCodeSupported=true` and `IsDynamicCodeCompiled=false` on both targets. The per-target directories under `out/android-stage11/` contain both launch reports, the staged file hashes, and app logcat. Runtime XNB deserialization and audio playback remain open. [Android interpreter build property](https://learn.microsoft.com/dotnet/android/building-apps/build-properties#androiduseinterpreter)
