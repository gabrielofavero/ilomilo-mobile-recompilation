# Simulator and gameplay

- Obtain the user's explicit permission before launching or operating a simulator, or before launching or interacting with the game on any target. A request to build or package the game does not grant this permission.

# Local builds

- On macOS, build Android APKs only when the user explicitly requests an Android build or APK.
- Give each local build artifact a fixed output path. Rebuild into that path and replace the previous artifact. Keep build numbers in package metadata and validation records, and use stable names for local packages, payload ZIPs, and routine build logs.
- For iOS device packages, use `out/builds/ios/ilomilo.ipa` for the game and `out/builds/ios/Port.IosContentProbe.ipa` or `out/builds/ios/Port.IosPayloadProbe.ipa` for the probes. Use `private/ios/stage6/GamePayload.zip` for the game's matching private payload.
- For Android, simulator and desktop builds, use the project's normal SDK output path for the chosen configuration and target. Reuse any export path for subsequent builds of that target.
