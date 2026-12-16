# Simulator and gameplay

- Obtain the user's explicit permission before launching or operating a simulator, or before launching or interacting with the game on any target. A request to build or package the game does not grant this permission.

# Local builds

- On macOS, build Android APKs only when the user explicitly requests an Android build or APK.
- Give each local build artifact a fixed output path. Rebuild into that path and replace the previous artifact. Keep build numbers in package metadata and validation records, and use stable names for local packages, payload ZIPs, and routine build logs.
- For iOS device packages, use `out/builds/ios/ilomilo.ipa` for the game and `out/builds/ios/Port.IosContentProbe.ipa` or `out/builds/ios/Port.IosPayloadProbe.ipa` for the probes. Use `private/ios/stage6/GamePayload.zip` for the game's matching private payload.
- For Android, simulator and desktop builds, use the project's normal SDK output path for the chosen configuration and target. Reuse any export path for subsequent builds of that target.

# Local build and scratch cleanup

- Check free space on the project and system temp drives before builds, content
  preparation, and tests. Use an ignored project directory for temporary
  imports, probe exports, and captures.
- After success, failure, or cancellation, remove each run's disposable XAP
  imports, decoded audio and texture copies, staged APK and IPA copies, raw
  captures, and logs from `out/` and any system temp path the run used. Retain
  only the evidence needed for open work. Verify that a test emulator image is
  disposable and shut down before removing its snapshots.
- Keep the original XAP, source assets, signing material, player data, and the
  current packages and matching payload at their documented paths. Remove
  superseded derived packages after the replacement is verified, with an
  exception for copies explicitly kept for release or rollback.
