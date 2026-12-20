# Build and release scripts

The [smoke host guide](../docs/foundation/smoke-hosts.md) covers toolchain bootstrap and direct project builds. The root `dev.ps1` exposes `inspect-game`, `prepare-game`, `build-ios`, `build-android`, and `build-quest`. The [preparation guide](../docs/foundation/preparation.md) covers the equivalent Python workflow. Desktop launch staging, packaging audits, and clean-install checks remain planned.

Each local build replaces the previous artifact at the same output path. iOS device builds write the game to `out/builds/ios/ilomilo.ipa` and the probes to their project-named IPAs in the same directory. Use the SDK's normal output paths for Android, simulator and desktop builds. See the [local build rules](../AGENTS.md).

Release builds also export the game for distribution as `ilomilo-<version>-<arch>-<platform>` with the platform’s package extension. The iOS IPA export is in `out/builds/ios/`. Android exports the signed APK into the SDK’s Release directory for the chosen RID. The shared release version is set in `Directory.Build.props`.
