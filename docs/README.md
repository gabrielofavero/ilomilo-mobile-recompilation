# Documentation

- Platform milestones, acceptance gates, and work status. [iOS, Android, and Meta Quest 3 plans](plans/README.md)
- Supported input, folder ownership, and preparation and runtime boundaries. [Shared port architecture](foundation/architecture.md)
- [Implementation log](records/implementation-log.md): completed work and validation results.
- [Inspection guide](foundation/inspection.md): supported input, read-only tools, private report schemas and validation.
- [Smoke hosts](foundation/smoke-hosts.md): pinned toolchains, build commands and on-device smoke checks.
- [Local preparation](foundation/preparation.md) and [ABI checks](compatibility/stage2-abi.md) cover the private payload workflow and destination validation.
- [Compatibility bridge](compatibility/stage3-bridge.md) records platform call behavior, guarded rewrites and DesktopGL CLR validation.
- [iOS imported IL probe](runtime/ios-payload-probe.md) records the Simulator and physical iPhone execution gates.
- [Android payload probe](runtime/android-payload-probe.md) covers runtime assembly loading and reader activation on the emulator and Quest.
- [Android content probe](runtime/android-content-probe.md) covers XNB loading, scene rendering, music, and sound effects.
- [Android gameplay host](runtime/android-game.md) covers the Stage 12 APK, private payload staging, and gameplay checks.
- Build, sideload, and import the XAP on iOS. The guide also records gameplay, presentation, and device validation. [iOS original game host](runtime/ios-game.md)
- [iOS content and audio probe](runtime/ios-content-probe.md) records XNB compatibility, conversions, playback checks and the physical Stage 5 gate.
- [Original phone diagnosis](foundation/phone-recovery.md): connected Lumia, observed license failures and recovery state.
- [Behavior evidence](records/behavior-evidence.md): package facts, IL inference, reference phone status and stereo risks.
- [Feature matrix](records/feature-matrix.md): data-based content classification and execution backlog.

The `foundation/`, `compatibility/`, `runtime/`, and `records/` folders follow the sister project's documentation structure. Implementation stages will add focused guides there.
