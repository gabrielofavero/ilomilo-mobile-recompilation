# Authored runtime projects

The implementation plan defines `Port.Analysis`, `Port.Prepare`, `Port.Content`, `Port.Host`, `Port.Bridge`, `Port.Hooks`, `Port.Smoke`, `Port.Launcher`, `Port.AndroidGame`, and `Port.IosGame`.

`Port.Smoke` runs the DesktopGL probe. `Port.AndroidGame` and `Port.IosGame` compile that same authored scene against their respective MonoGame packages. See the [smoke host guide](../docs/foundation/smoke-hosts.md) for builds and evidence collection.

`Port.Analysis` verifies managed ABI contracts using metadata. `Port.Prepare` retargets and re-verifies the managed assemblies. See the [preparation guide](../docs/foundation/preparation.md).

Projects that expose MonoGame types must compile against the destination platform's framework package. Framework-independent preparation and analysis stay separate from platform hosts. Original game source is not a project input.

The plan also reserves `Port.Presentation`, `Port.OpenXR`, and `Port.QuestGame` for the early VR architecture probe or future Quest implementation. Keep simulation, per-view rendering, input translation and presentation ownership distinct. MonoGame is provisional pending the KNI/OpenXR comparison; any alternate framework host needs its own compatible bridges, prepared payload and ABI validation.
