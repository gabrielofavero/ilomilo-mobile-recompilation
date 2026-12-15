# Stage 1 smoke hosts

At Stage 1, the three smoke projects compiled the same authored scene against their own MonoGame packages. The iOS entry point now runs the original game. The iOS commands below document the Stage 1 checkout at `543bf7b`. [Current iOS game host](../runtime/ios-game.md) The scene draws a procedural checkerboard and a two-bone animated mesh to a render target, then presents it in a letterboxed viewport. It plays a short 440 Hz tone at startup and in response to touch, click, or Space. The checkerboard flashes on input. No XAP or content pipeline is required.

The app records render-target readback, frame and input counters, and whether MonoGame reported the tone playing. The PNG records the render target. On a device, verify the screen, touch response, and audible tone as well as the report.

## Toolchain

| Component | Version |
| --- | --- |
| .NET SDK and runtime | 10.0.302 and 10.0.10 |
| MonoGame DesktopGL, Android, and iOS | 3.8.6.1 |
| Android workload | 36.1.2 |
| Android platform and tools | API 36 revision 2, Build Tools 36.1.0, Platform Tools 37.0.3 |
| Java | Microsoft Build of OpenJDK 21.0.11+10 |
| iOS workload and Xcode | 26.0.11017 and Xcode 26.0.1 (17A400, iOS SDK 26.0) |

Install the exact SDK using Microsoft's installer or place it in `out/tooling/dotnet` with the install script's `--version 10.0.302 --install-dir out/tooling/dotnet` options. Run commands from the repository root. The examples use a POSIX shell. An existing installation that matches the pin works as well. [Microsoft .NET 10 downloads](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)

```sh
export PATH="$PWD/out/tooling/dotnet:$PATH"
export DOTNET_CLI_HOME="$PWD/out/dotnet-home"
dotnet --version
```

Install the workload for each mobile target you need. On a fresh SDK, `--skip-manifest-update` selects its bundled manifests. Check the installed versions afterward. Build by project when only one platform toolchain is available.

```sh
dotnet workload install android --skip-manifest-update
dotnet workload install ios --skip-manifest-update
dotnet workload list
```

Package restores use NuGet.org and the checked-in lock files. The commands below use locked mode so package changes fail the build. Each package carries its own license. [MonoGame 3.8.6.1 release](https://github.com/MonoGame/MonoGame/releases/tag/v3.8.6.1)

## DesktopGL

```sh
dotnet build src/Port.Smoke -c Release -p:RestoreLockedMode=true
dotnet run --project src/Port.Smoke -c Release --no-build -- \
  --frames 120 --report out/smoke/desktopgl/smoke-report.json \
  --capture out/smoke/desktopgl/smoke.png
```

The bounded run exits with code 1 if the rendering or audio checks fail. Omit `--frames` for interactive testing. Click or press Space to replay the tone, and press Escape to quit.

## Android smoke hosts

Use `android-x64` for the Windows PC's x86_64 AVD and `android-arm64` for the Quest flat Android panel. The current AVD is `Medium_Phone_API_37.0`; its image ABI is x86_64. Verify the running target's ABI and API before installation. The compile SDK remains API 36. [Android Emulator acceleration](https://developer.android.com/studio/run/emulator-acceleration) · [Meta Horizon OS Android apps](https://developers.meta.com/vr/documentation/android-apps/horizon-os-apps/)

Run the build from the repository root after restoring the Android workload above. On Windows, use the same dotnet executable for the workload install and build, including when using a workspace-local SDK. Use the same debug keystore for both RIDs. This PowerShell example uses the standard Android Studio SDK location and a JDK selected by `JAVA_HOME`.

```powershell
$androidSdk = Join-Path $env:LOCALAPPDATA 'Android/Sdk'
$smokeOut = New-Item -ItemType Directory -Force 'out/smoke/android'
$debugKey = Join-Path $smokeOut.FullName 'debug.keystore'
dotnet build src/Port.AndroidGame -c Debug -r android-x64 -p:RestoreLockedMode=true `
  "-p:AndroidSdkDirectory=$androidSdk" "-p:JavaSdkDirectory=$env:JAVA_HOME" "-p:_ApkDebugKeyStore=$debugKey"
dotnet build src/Port.AndroidGame -c Debug -r android-arm64 -p:RestoreLockedMode=true `
  "-p:AndroidSdkDirectory=$androidSdk" "-p:JavaSdkDirectory=$env:JAVA_HOME" "-p:_ApkDebugKeyStore=$debugKey"
```

Each build replaces `org.ilomilo.recompilation.smoke-Signed.apk` in `src/Port.AndroidGame/bin/Debug/net10.0-android36.0/<rid>/`. Verify the signature with SDK Build Tools `apksigner verify` and inspect the APK's native libraries for the target ABI, including `libopenal.so`.

After obtaining permission to run the smoke app, use `adb devices -l` and select the exact serial. For Quest, enable developer mode, connect a USB data cable, and accept the USB debugging prompt in the headset. The commands below use a POSIX shell with the SDK's `platform-tools` on `PATH`. Set `rid=android-arm64` for Quest, or use `android-x64` for the emulator. [Meta sideload setup](https://developers.meta.com/vr/essentials/quick-start/)

```sh
serial=SERIAL_FROM_ADB
rid=android-x64
app=org.ilomilo.recompilation.smoke
evidence="out/smoke/android/$rid"
mkdir -p "$evidence"
adb -s "$serial" shell getprop ro.product.cpu.abilist
adb -s "$serial" shell getprop ro.build.version.sdk
adb -s "$serial" install -r "src/Port.AndroidGame/bin/Debug/net10.0-android36.0/$rid/$app-Signed.apk"
```

Open **ilomilo smoke**. Confirm both shapes, the startup tone, and a flash and tone after simulated touch or a Quest controller pointer press. Background and resume the app and repeat the input check. On Quest, also resize the panel and repeat after headset sleep/wake. The Debug build permits `run-as` to retrieve the evidence. Keep the binary PNG redirection in a shell that preserves bytes.

```sh
adb -s "$serial" exec-out run-as "$app" cat files/smoke-report.json > "$evidence/smoke-report.json"
adb -s "$serial" exec-out run-as "$app" cat files/smoke.png > "$evidence/smoke.png"
```

## iOS ARM64

The Stage 1 results above used Xcode 26.0.1. For the commands below, select the installed full Xcode after completing its first-launch setup. Set `DEVELOPER_DIR` for this shell to select Xcode without changing the system default. Adjust the path for your installation. [Microsoft .NET 10 iOS release notes](https://github.com/dotnet/macios/wiki/.NET-10-release-notes)

```sh
export DEVELOPER_DIR=/Applications/Xcode.app/Contents/Developer
xcodebuild -version
dotnet build src/Port.IosGame -c Release -p:RestoreLockedMode=true \
  -p:EnableCodeSigning=false -p:BuildIpa=true \
  -p:UseInterpreter=true -p:MtouchUseLlvm=false
```

The command produces an unsigned `ios-arm64` IPA in `src/Port.IosGame/bin/Release/net10.0-ios26.0/ios-arm64/`. The build uses the Mono interpreter for the authored smoke scene. Open the IPA in Sideloadly, select the paired iPhone, and use Apple ID Sideload. Click **Start** and complete any sign-in or verification prompts in Sideloadly. [Sideloadly instructions](https://sideloadly.io/)

Launch **ilomilo smoke** from the Home Screen. Confirm the two shapes, listen for the tone, and tap the screen. Retrieve `Documents/smoke-report.json` and `Documents/smoke.png` from the app container with Xcode or `xcrun devicectl device copy from`. Use the installed bundle identifier reported by Xcode if Sideloadly changed `org.ilomilo.recompilation.smoke`.

### iOS simulator

With an iOS 26 simulator booted on Apple silicon, build and install the simulator target. It has its own package lock for `iossimulator-arm64`.

```sh
dotnet build src/Port.IosGame -c Debug -r iossimulator-arm64 -p:RestoreLockedMode=true
xcrun simctl install booted src/Port.IosGame/bin/Debug/net10.0-ios26.0/iossimulator-arm64/Port.IosGame.app
xcrun simctl launch booted org.ilomilo.recompilation.smoke
```
