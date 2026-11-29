# Authored runtime projects

The shared architecture defines `Port.Analysis`, `Port.Prepare`, `Port.Content`, `Port.Host`, `Port.Bridge`, `Port.Hooks`, `Port.Smoke`, `Port.Launcher`, `Port.AndroidGame`, and `Port.IosGame`. [Shared port architecture](../docs/foundation/architecture.md)

`Port.Smoke` runs the DesktopGL probe. `Port.AndroidGame` builds the shared authored smoke scene. `Port.AndroidPlayer`, `Port.IosGame`, and the DesktopGL game runner use `Port.Host` to run the prepared entry point. [Smoke hosts](../docs/foundation/smoke-hosts.md) · [Android gameplay host](../docs/runtime/android-game.md) · [iOS gameplay host](../docs/runtime/ios-game.md)

`Port.Analysis` verifies managed ABI contracts using metadata. `Port.Prepare` retargets and re-verifies the managed assemblies. See the [preparation guide](../docs/foundation/preparation.md).

`Port.Bridge` compiles against DesktopGL. `Port.IosBridge` compiles the shared bridge source against MonoGame iOS. `Port.AndroidBridge` compiles it against MonoGame Android. All three projects emit `Port.Bridge.dll`. The preparation tool stages the destination-specific bridge with the game assemblies. [Compatibility bridge](../docs/compatibility/stage3-bridge.md)

The shared `Port.Content` source supplies exact content lookup and original reader registration to the DesktopGL and iOS probes. [Content probe](../docs/runtime/ios-content-probe.md)

Projects that expose MonoGame types must compile against the destination platform's framework package. Framework-independent preparation and analysis stay separate from platform hosts. Original game source is not a project input.

The Quest 3 plan reserves `Port.Presentation`, `Port.OpenXR`, and `Port.QuestGame` for the standalone headset host. Keep simulation, per-eye rendering, input translation, and presentation ownership distinct. The headset probe compares KNI against a MonoGame/OpenXR adapter. Each candidate needs compatible bridges, a prepared payload, and ABI validation. [Meta Quest 3 port plan](../docs/plans/to-do/2026-11-28-meta-quest-3.md)
