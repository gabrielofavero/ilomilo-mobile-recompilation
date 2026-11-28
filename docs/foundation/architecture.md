# Shared port architecture

DesktopGL supports development and compatibility checks across iOS, Android, and Meta Quest 3. [Platform plans](../plans/README.md)

## Scope and decisions

- Follow the sister Z0MB1ES recompilation project’s top-level layout and `Port.*` project naming. Use GNU GPL version 2 for authored port code. Preserve attribution and the separate licenses of MonoGame, Mono.Cecil, codecs, and other dependencies. Original game material retains its license.
- Start with one exact supported XAP. Verify additional releases independently. Keep all original assemblies, localization satellites, and assets local. Preserve original bytes and publish separate versioned preparation outputs. Exclude original and derived game data from source control and public packages.
- Preserve gameplay, progression, music, and saves. Match the original touch model on phones and translate platform inputs through focused hooks. Desktop keyboard, mouse, and controller support serves development.
- Use MonoGame for DesktopGL and the mobile ports. Keep framework-facing assemblies isolated by target. Select the headset backend during the device probe. [Quest Stage 15](../plans/to-do/2026-11-28-meta-quest-3.md#stage-15-validate-a-standalone-quest-backend)
- Prefer public hosts that import the player’s XAP locally. Each target must prove persisted execution, content handling, and installation on the actual device.

## Inspected input

The local `ilomilo v1.2.0.0.xap` contains 986 ZIP entries, 929 nonempty files, and 45,825,853 uncompressed bytes. The phone manifest identifies an XNA application for Windows Phone 7.1. `AppManifest.xaml` names `WPGame.Game1`, which derives from `IloMilo.GameEngine`.

| Input | SHA-256 |
| --- | --- |
| XAP | `98ac2b70cf870a7180778fda437657055838a14015a6f2a22f205eb024d24607` |
| `WPGame.dll` | `09a6a66c4bdf3787fcd4064bc79deb60d768dd6af43d3ba750ec641f685367c5` |
| `IloMilo.dll` | `348ba006b7edbd686e292c25013b6757c1680bfc46c8d03d7966351db64f9ff4` |
| `SkinnedModel.dll` | `5ab8db6059e687f194109f5947cb1971a61ea33a85212054b6c4471efcb64a82` |

The 497 XNB files all have the `XNBm`, version 5, uncompressed header. Their first registered content readers identify 226 Texture2D, 134 Model, 63 custom level, 60 SoundEffect, 12 Song, one SpriteFont, and one TextureCube asset. The custom reader is `IloMilo.LevelDataReader`. These counts describe content metadata, not successful loading or the number of playable levels.

There are 12 WMA music files and five localized `IloMilo.resources.dll` satellites (de-DE, es-ES, fr-FR, it-IT and sv-SE). Stage 0 corrected the earlier six-satellite count by inspecting the archive. Framework references include XNA 4.0, the Windows Phone profile of `mscorlib` and `System`, `Microsoft.Phone`, and `Microsoft.Devices.Sensors`. Referenced graphics types include `BasicEffect`, `SkinnedEffect`, `EnvironmentMapEffect`, and `AlphaTestEffect`; confirm actual usage and material behavior during content bring-up.

## Folder structure

Preserve the sister project's complete top-level split. Create executable projects only when their stage needs them.

```text
README.md
LICENSE
.gitignore
dev.ps1                            # inspect-game and prepare-game implemented
IlomiloPort.sln                     # authored solution
global.json                        # selected and pinned SDK
Directory.Build.props              # shared build settings
assets/                            # authored host and installer artwork
config/                            # fingerprints and dependency/toolchain pins
docs/
  foundation/                      # architecture, dependencies, preparation
  compatibility/                   # ABI, bridge, rewrite contracts
  runtime/                         # content, input, saves, lifecycle, audio
  records/                         # evidence, feature matrix, implementation log
  plans/{to-do,in-progress,done,cancelled}/
game/                              # ignored input XAP; tracked README
generated/                         # ignored inventories and compatibility reports
installer/
  android/                         # APK/AAB packaging and installation guide
  ios/                             # IPA packaging, signing and installation guide
  quest/                           # standalone Quest installation guide when implemented
  src/                             # setup helpers when required
  notices/                         # dependency license notices
patches/                           # authored guarded patch specifications
scripts/                           # bootstrap, build, staging and audits
src/
  Port.Analysis/                   # framework-independent metadata and IL analysis
  Port.Prepare/                    # verified extraction and guarded rewriting
  Port.Content/                    # content inventory and conversion
  Port.Host/                       # preparation/import orchestration and paths
  Port.Bridge/                     # phone and gamer-service compatibility APIs
  Port.Hooks/                      # focused runtime adaptations
  Port.Smoke/                      # authored MonoGame rendering probe
  Port.Launcher/                   # desktop original-game host
  Port.AndroidGame/                # Android activity and MonoGame host
  Port.IosGame/                    # iOS application and MonoGame host
  Port.QuestGame/                  # future standalone Android ARM64 OpenXR host
tests/                             # authored fixtures and focused checks
tools/
  extract_xap.py                   # optional developer extractor
  inspect_assembly/                # metadata inventory
  inspect_il/                      # targeted read-only IL inspection
  prepare-cli/                     # managed assembly preparation and ABI validation
  content-probe/                   # per-platform content loading probe
  content-prepare/                 # local content conversion command
  audio-converter/                 # only if a dedicated converter is needed
  android-bundle-prepare/           # personal APK payload preparation
  ios-bundle-prepare/               # fallback personal IPA preparation
out/                               # ignored caches, builds and public artifacts
private/
  original-xap/                    # immutable local extraction
  preparation/                     # staging and preparation receipts
  prepared/<platform>/             # rewritten assemblies and converted content
  run/current/                     # staged desktop build
  android/                         # personal builds, signing material and traces
  ios/                             # personal builds, signing material and traces
```

Additional `Port.AndroidBridge`, `Port.AndroidHooks`, or iOS equivalents are allowed if separate project outputs are necessary, as in Zombies. Prefer shared source with platform-specific builds over copying implementations. Never reference a DesktopGL-built bridge from an Android or iOS host merely because its namespaces match.

## Runtime and preparation boundaries

```mermaid
flowchart LR
    X[Player supplied XAP] --> V[Fingerprint and safe extraction]
    V --> O[Private original assemblies and assets]
    O --> R[Platform specific assembly preparation]
    O --> C[Content validation and conversion]
    B[Authored bridge and hooks] --> R
    R --> G[Prepared original gameplay]
    G --> H[Desktop, iOS, Android or Quest host]
    C --> H
    M[Selected platform framework - MonoGame baseline] --> H
```

`Port.Analysis` must not execute the inspected game. `Port.Prepare` owns extraction, reference retargeting, patch guards, output verification, and receipts. `Port.Content` owns XNB and media handling. `Port.Host` provides framework-independent import state and data paths. Platform hosts own OS lifecycle, surfaces, pickers, safe areas, sensor access, and audio-session integration.

Treat assembly compatibility as an exact contract: inheritance, member signatures, generic arguments, value types, interfaces, and assembly scopes must resolve against the destination runtime and selected framework package (MonoGame by default). Retarget `WPGame`, `IloMilo`, and `SkinnedModel` together, including relevant references and embedded content type names. Account for localized satellite loading and any strong-name validation policy. Namespace or type-name matching alone is insufficient.

Use shared bridge and hook source, compiled for each framework target. Stage 1 established MonoGame `3.8.6.1` as the DesktopGL and iOS smoke baseline and built the initial Android APK with the same version. Prefer one tested release across targets where packages permit it. See the [smoke host guide](smoke-hosts.md) for the toolchain pins.

Keep platform input translation, gameplay updates, world and UI drawing, and final presentation distinct. Preserve the original camera and normal MonoGame runner for flat hosts. Expose offscreen render destinations and view overrides through focused, guarded hooks that follow the inspected IL. The Quest host owns frame pacing and per-eye views. [Draw and camera evidence](../records/behavior-evidence.md) · [Quest Stage 17](../plans/to-do/2026-11-28-meta-quest-3.md#stage-17-make-the-original-game-playable-in-full-vr)

## Reuse from Zombies

| Component | Planned adaptation |
| --- | --- |
| Safe XAP extraction and receipts | Reuse archive validation, hashing, staging and rollback patterns; replace package fingerprints and entry lists. |
| Metadata inspector and Mono.Cecil rewriter | Reuse framework-independent code with attribution; extend the contract from one game assembly to all three ilomilo assemblies. |
| ABI validator | Resolve against each MonoGame platform assembly and runtime profile; replace FNA-specific resolution and game assumptions. |
| Host import and storage boundaries | Reuse transactional import and explicit path patterns; define ilomilo save behavior independently. |
| Content inspection | Reuse binary inventory utilities; validate phone XNB texture, model, sound and custom-reader support on MonoGame. |
| Audio conversion | Inspect all 12 WMA streams before reusing a decoder. Zombies' converter accepts a specific ASF layout and emits QOA for FNA; do not assume either is suitable here. |
| Packaging and audits | Reuse manifests, payload verification, private signing storage and artifact audits; replace native dependencies and application identities. |
| Gameplay patches and service shims | Use as references only until original ilomilo IL establishes the corresponding behavior and signatures. |

Keep copied authored code self-contained in this workspace. Do not require the sister checkout to build, modify that checkout, or import its generated/private game material. Preserve third-party notices when copying vendored code.

## Planned developer commands

Preserve the sister project's dot-sourced `. ./dev.ps1` workflow. Stage 0 implemented `inspect-game` and Stage 2 added `prepare-game`. The remaining commands are planned interfaces. Platform packaging commands live in the corresponding plans.

| Command | Expected behavior |
| --- | --- |
| `inspect-game -XapPath <path>` | Read-only input verification and metadata/content reports. |
| `prepare-game -XapPath <path> -Platform <target>` | Deterministic private preparation for the matching framework. |
| `build-game -XapPath <path>` | Build authored desktop projects, prepare and verify inputs, then atomically replace `private/run/current/`. |
| `run-game` | Launch the last successfully staged desktop build with explicit persistent data paths. |
| `build-installer -Platform <target>` | Package the implemented public host/importer for that platform. |
| `audit-release -ArtifactPath <path>` | Check the actual package contents, notices and exclusion rules. |

Once `build-game` exists, run it before delivering runtime changes alongside the checks for the affected targets. Record checks that require other hardware. Close each stage with commands, tool and input identities, results, remaining failures, and the next experiment. [Implementation log](../records/implementation-log.md)

## References

- [MonoGame supported platforms](https://docs.monogame.net/articles/getting_started/platforms.html) and the [MonoGame 3.8.6.1 release](https://github.com/MonoGame/MonoGame/releases/tag/v3.8.6.1) used by the smoke hosts.
- Sister project design references include `../z0mb1es-rec0mp1led/docs/foundation/architecture.md`, `docs/plans/`, `installer/android/README.md`, `docs/runtime/ios-execution.md`, and `LICENSE`.
