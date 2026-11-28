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

## Android ARM64

Install the pinned SDK packages from Google and the JDK from Microsoft. Set `ANDROID_SDK_ROOT` to the SDK root and `JAVA_HOME` to the JDK home directory. On macOS the JDK home ends in `Contents/Home`. [Android SDK packages](https://developer.android.com/tools/sdkmanager) · [Microsoft OpenJDK downloads](https://learn.microsoft.com/en-us/java/openjdk/download)

```sh
mkdir -p out/smoke/android
dotnet build src/Port.AndroidGame -c Debug -p:RestoreLockedMode=true \
  -p:AndroidSdkDirectory="$ANDROID_SDK_ROOT" -p:JavaSdkDirectory="$JAVA_HOME" \
  -p:_ApkDebugKeyStore="$PWD/out/smoke/android/debug.keystore"
```

With an authorized physical ARM64 device connected, install the signed Debug APK and launch **ilomilo smoke**. The Debug build permits `run-as` to retrieve the evidence. Confirm the two shapes, listen for the tone, and tap the screen.

```sh
adb -d install -r src/Port.AndroidGame/bin/Debug/net10.0-android36.0/android-arm64/org.ilomilo.recompilation.smoke-Signed.apk
adb -d exec-out run-as org.ilomilo.recompilation.smoke cat files/smoke-report.json > out/smoke/android/smoke-report.json
adb -d exec-out run-as org.ilomilo.recompilation.smoke cat files/smoke.png > out/smoke/android/smoke.png
```

## iOS ARM64

Use full Xcode 26.0.1 with its first-launch setup complete. Set `DEVELOPER_DIR` for this shell to select Xcode without changing the system default. Adjust the path for your installation. [Microsoft .NET 10 iOS release notes](https://github.com/dotnet/macios/wiki/.NET-10-release-notes)

```sh
export DEVELOPER_DIR=/Applications/Xcode_26.0.1.app/Contents/Developer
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
