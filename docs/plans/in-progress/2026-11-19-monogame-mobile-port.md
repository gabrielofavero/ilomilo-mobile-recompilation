# ilomilo MonoGame mobile implementation plan with future Quest support

Date: 2026-11-19. Status as of 2026-11-27. Stages 0 through 6 are complete. The physical iPhone passed persisted execution, content and audio validation, and the user confirmed the Stage 6 gameplay gate. Stage 7 is in progress. [iOS game host](../../runtime/ios-game.md) · [Stage 5 evidence](../../runtime/ios-content-probe.md)

Architecture revision: 2026-11-21. The mobile release scope covers iOS and Android. Standalone Meta Quest 3 is a future target that informs runtime boundaries now.

Complete the iOS port through full gameplay, physical-device validation, and a documented installation workflow before resuming Android work. Use DesktopGL to diagnose compatibility problems during iOS development. Keep the original compiled gameplay implementation, prepare it locally from the player's XAP, and adapt platform dependencies through authored bridges and guarded assembly rewriting. Reuse the shared implementation when bringing up Android.

## Scope and decisions

- Match the sister Z0MB1ES recompilation project's top-level folder structure and `Port.*` project naming.
- Use GNU GPL version 2 for authored port code, matching the sister project. Copy its `LICENSE` unchanged. Preserve attribution for reused tools and the separate licenses of MonoGame, Mono.Cecil, codecs, and other dependencies. This does not relicense original game material.
- Keep all three original game assemblies, localization satellites, and assets local. Do not commit decompiled source or prepared game binaries. Preserve original input bytes and produce separate versioned outputs.
- Use MonoGame for DesktopGL and iOS first, then validate the Android backend during the Android phase. Evaluate KNI and a narrow MonoGame/OpenXR integration in the future Quest probe. Keep framework implementations isolated by host/build target.
- Design for future standalone Quest 3 VR. PC streaming through Quest Link, a normal Android app displayed in a headset window, and an immersive standalone application are different targets. Only the last establishes the intended future VR path. Full VR gameplay and Quest release packaging belong to a later plan.
- Preserve original gameplay, progression, touch interaction, music, and saves. Desktop keyboard, mouse, and controller support serves development; enhanced artwork, new levels, and unrelated features are deferred.
- Start with one exact supported XAP. Additional releases require independent fingerprints and compatibility checks.
- Prefer public hosts that import the player's XAP locally. Validate iOS execution after import before committing to that delivery model. A personal build with prepared code included before iOS compilation is the fallback, with its different player requirements documented.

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
    G --> H[Desktop Android or iOS host]
    C --> H
    M[Selected platform framework - MonoGame baseline] --> H
```

`Port.Analysis` must not execute the inspected game. `Port.Prepare` owns extraction, reference retargeting, patch guards, output verification, and receipts. `Port.Content` owns XNB and media handling. `Port.Host` provides framework-independent import state and data paths. Platform hosts own OS lifecycle, surfaces, pickers, safe areas, sensor access, and audio-session integration.

Treat assembly compatibility as an exact contract: inheritance, member signatures, generic arguments, value types, interfaces, and assembly scopes must resolve against the destination runtime and selected framework package (MonoGame by default). Retarget `WPGame`, `IloMilo`, and `SkinnedModel` together, including relevant references and embedded content type names. Account for localized satellite loading and any strong-name validation policy. Namespace or type-name matching alone is insufficient.

Use shared bridge and hook source, compiled for each framework target. Stage 1 established MonoGame `3.8.6.1` as the DesktopGL and iOS smoke baseline and built the initial Android APK with the same version. Prefer one tested release across targets where packages permit it. See the [smoke host guide](../../foundation/smoke-hosts.md) for the toolchain pins.

## Framework choice with Quest 3 in view

The following framework assessment reflects the sources reviewed on 2026-11-21. The future Quest probe will supply headset evidence.

| Option | Evidence and implications | Decision for this plan |
| --- | --- | --- |
| Upstream MonoGame | Officially supports Android and iOS. Its May 2026 board minutes leave OpenXR integration to community enabling work rather than an embedded framework feature. Mobile support alone does not provide XR frame scheduling, tracking, or swapchains. | Use for the mobile ports and validate the presentation seams during iOS bring-up. |
| KNI (`kniEngine/kni`) | A MonoGame/XNA Touch derivative advertising mobile and native Oculus VR/AR support. Its changelog records a native Oculus backend, an XR library, and recent LibOXR updates. It also records assembly splits/renames and shader-format changes. | Primary fork candidate for the Quest experiment. Verify exact OpenXR implementation, current .NET iOS tooling, native dependencies, licenses, XNB readers and full ABI compatibility before selecting it. Its platform list does not prove this imported game works. |
| Upstream FNA | Official documentation excludes Android support. Existing sister-project reuse is valuable, but does not establish an upstream standalone Quest route. | No framework switch for VR alone. |
| FNA.NET (`FNA-NET/FNA`) | An independent FNA fork advertising ARM64 Android OpenGL/Vulkan and Apple support. That establishes a candidate mobile backend, not a validated OpenXR integration. | Fallback research option if measured compatibility favors it; it still needs a Quest host, graphics interop and device validation. |
| MonoGame plus authored OpenXR adapter | Khronos `hello_xr` and Meta's native SDK provide implementation references. C# bindings such as Silk.NET expose API calls, but do not integrate MonoGame's device, game loop or render targets. | Prefer a small adapter with narrowly scoped framework patches where needed. Prove GPU texture transfer or swapchain binding, state restoration and frame ownership on standalone Quest before selecting its backend. |
| StereoKit / MonoXR | StereoKit provides C#/OpenXR and Quest support but is a separate renderer/API rather than an XNA binary replacement. MonoXR currently documents a Windows D3D11 overlay implementation. | Useful reference material; neither is a demonstrated drop-in standalone Quest backend for these assemblies. |

Prefer one framework family across hosts when it meets each host's acceptance criteria. Select the Quest backend during the Quest probe. A separate KNI-based Quest host remains possible, with separately prepared assemblies, content, bridges and ABI reports. Do not load MonoGame and KNI as interchangeable XNA type providers in one process. Do not undertake a custom XNA implementation: replacing content readers, effects, skinning and graphics semantics would greatly expand the preservation work.

### Runtime seams required for future VR

Preserve the original compiled gameplay and expose only the seams established by IL inspection. Do not create an abstract replacement for every XNA graphics call. `Port.Host` and preparation tools stay independent of MonoGame, KNI and OpenXR; framework-facing adapters and guarded game hooks remain explicit.

- **Simulation and frame ownership:** separate advancing gameplay from rendering a view. Mobile may retain the normal MonoGame runner; the future XR host must own frame pacing and session events. Preserve original fixed-step/timing behavior while allowing zero or multiple simulation updates per display frame. Rendering two eyes must not advance gameplay, animations, input edges, audio or save side effects twice. Inspect `Draw` and drawable components for state changes before assuming they can be called twice.
- **Views and camera:** allow an external view/projection, viewport and render destination to reach the actual world-draw path. Preserve the original camera by default. A future tabletop presentation can compose the game's camera/world transform with tracked per-eye poses, measured world scale and a recenterable origin. Define units, handedness, matrix conventions, near/far planes and asymmetric projection handling in the hook contract; a single global camera override is insufficient if effects cache their own matrices.
- **Presentation and graphics ownership:** support rendering the flat game to an offscreen target independently of the OS backbuffer. The XR adapter owns session/swapchain lifetimes and acquired-image synchronization. Establish how the selected framework shares the graphics device/context and either draws into runtime images or copies a GPU texture into them, including framebuffer/state restoration, MSAA resolve, depth and color-space handling. A second unrelated graphics context or per-frame CPU readback is not the planned shipping path.
- **Input:** translate platform events into the original game's expected input through focused hooks. Keep gameplay actions (move, select, switch character, pause) separate from their touch/controller bindings. Preserve screen-space pointers for existing menus and gestures; a future controller ray can produce those coordinates, with explicit press/release/cancel and focus-loss behavior. OpenXR actions and tracked aim/grip poses stay in the XR adapter. Do not assume a tracked Quest controller appears as a normal MonoGame gamepad.
- **UI and comfort:** keep screen-space UI separate from world camera overrides so it can later occupy a readable world-space panel. Head pose controls the viewpoint independently of puzzle movement. Plan seated play, recentering and bounded world scale; hand tracking, passthrough and spatial audio are optional later features, not prerequisites for the mobile port.
- **Lifecycle and preparation:** OS lifecycle and XR session visibility/focus are distinct signals. Define who pauses simulation/audio, cancels held input and recreates graphics resources. Retain shared save/content-import services. Include framework family/version, native backend and patch identity in preparation/cache keys; an Android-phone payload is not automatically valid for a Quest host.

Conceptual flow: platform input -> input adapter -> original simulation -> world/UI draw hooks -> flat or XR presentation adapter. These are ownership boundaries, not a requirement to move original game logic into authored source.

### Future VR presentation modes

1. **Virtual screen:** render the original game once to a texture and display it on a positioned panel in an immersive application. This proves import, rendering interop and pointer mapping with minimal gameplay changes, but the game image remains flat.
2. **Stereoscopic tabletop:** render the actual level geometry from two tracked views, with a stable table/world origin and separate menu panels. This is the preferred initial hypothesis for ilomilo's eventual VR adaptation, subject to camera, interaction and comfort experiments.
3. **Other immersive viewpoints:** defer first-person conversion, tracked-hand gameplay and free locomotion to explicit future design work.

A panel-only result does not prove stereo readiness. Full VR requires inspection and guarded adaptation of the original camera, effects, culling, billboards, transparency and screen-space passes. Record unresolved draw-path restrictions now instead of promising that switching the host will automatically convert gameplay to VR.

Reserve `Port.Presentation` for shared contracts/source, `Port.OpenXR` for XR integration, and `Port.QuestGame` for the future Android ARM64 immersive host. Create projects only when the probe or later implementation needs them. Framework-facing presentation source must be built against the selected host's framework. Keep any experimental dependency tree and payload private until dependency selection and public packaging rules are established.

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

## Ordered implementation stages

Complete the iOS phase through Stage 9 before starting Android Stage 10. The Quest probe follows the mobile phases and has its own acceptance criteria. Each stage ends with an implementation-log entry containing commands, tool/input identities, results, remaining failures, and the next experiment. Use focused tests for compatibility and data integrity. Mark each stage complete when its stated acceptance criteria pass.

### iOS full port

#### Stage 0 Establish evidence and supported input

Status: complete, 2026-11-21. Delivered the [inspection workflow](../../foundation/inspection.md), [behavior evidence](../../records/behavior-evidence.md), and [feature matrix](../../records/feature-matrix.md). All eight DLLs and 63 templates are inventoried; data/IL classify 61 puzzle candidates and two train finale scenes. Repeatability, input integrity, unsupported-input rejection and ignore rules are checked by `python tests/check_stage0.py`. The connected original Windows Phone boots, but ilomilo does not launch; behavioral comparisons remain open and are not required to close this static-inspection stage.

Create machine-readable `config/supported-versions.json` from the fingerprints above. Generate inventories of all assemblies, references, entry types, resources, content readers, assets, music streams, and original lifecycle/input/save/service call sites. Include simulation/draw side effects, camera matrix producers/consumers, culling, UI drawing and backbuffer assumptions needed to assess future stereo hooks. Create `docs/records/behavior-evidence.md` and `feature-matrix.md`, separating observed original behavior from IL-based inference. Identify actual playable content from game data rather than treating all 63 custom files as levels.

Acceptance: inspection reproduces the recorded inventory without executing or changing original game code; a modified or unsupported XAP is rejected clearly; every proprietary output remains ignored. Record whether an original phone/emulator is available as a behavioral reference.

#### Stage 1 Bootstrap MonoGame and verify DesktopGL and iOS smoke hosts

Complete as of 2026-11-27. The solution, SDK pin, build settings, package locks, and bootstrap instructions support the smoke hosts. DesktopGL and the physical iPhone rendered the authored scene, including the sprite and skinned mesh, and played audio. The iPhone also verified touch input. The Android smoke APK built during this work and its physical-device check moves to Stage 10.

See the [smoke host build and device guide](../../foundation/smoke-hosts.md) and the [implementation log](../../records/implementation-log.md) for the tested pins and remaining execution gates.

#### Stage 2 Implement deterministic preparation and ABI validation

Complete as of 2026-11-27. Both targets passed exact-input, determinism, rollback and ABI checks. The matching reports identify 96 explained Stage 3 diagnostics per target and zero unexplained references. The outputs carry deferred ABI status pending the bridge and guarded patches. See the [preparation guide](../../foundation/preparation.md) and [ABI checks](../../compatibility/stage2-abi.md).

Adapt extraction and preparation tools for all three assemblies and localization satellites. Reject archive traversal, duplicate/case-colliding destinations, excessive expansion, missing files and hash mismatches. Preserve immutable originals, use temporary staging, and publish complete prepared versions atomically. Key caches by input, patch set, tools and destination framework identities.

Retarget old framework references for DesktopGL and iOS and report every unresolved type/member before attempting game startup. Implement synthetic fixtures for generic methods, nested types, virtual overrides, enum/value types, cross-assembly references, and references that differ between targets. Inventory static constructors and reflection/content reader activation paths that need runtime validation.

Acceptance: repeat preparation with identical inputs produces identical gameplay/content bytes; receipts identify all inputs and outputs. The destination ABI check reports no unexplained unresolved references in the complete assembly set. Failed preparation leaves the previous prepared build intact and never executes game code during inspection.

#### Stage 3 Implement the compatibility bridge and guarded patches

Status: complete, 2026-11-27. The shared bridge covers the platform ABI and reports unavailable services explicitly. Both targets verified 16 guarded call replacements. The DesktopGL CLR resolved 317 game types and five localization satellites, and the synthetic bridge checks passed. Platform motion and lifecycle integration in a running game remains part of iOS bring-up. [Compatibility bridge](../../compatibility/stage3-bridge.md)

Map the actual reachable Windows Phone API surface: `PhoneApplicationService` lifecycle, accelerometer events, phone tasks, isolated storage, Xbox gamer services, achievements/leaderboards, and media interactions. Decide per call whether to preserve it through MonoGame, implement an OS adapter, provide an explicit offline equivalent, or remove an unreachable platform flow with a narrowly guarded patch. Inspect trial checks and game entitlement behavior explicitly before adapting service results.

Create `patches/` specifications with original assembly hashes, exact signatures, expected IL structure, transformation reasons, and validation. Avoid broad success-returning stubs. Route sensor and lifecycle events onto the correct game thread and retain the original mobile update/draw behavior, with the explicit frame-ownership seams required for a future XR host.

Acceptance: synthetic bridge contract checks pass; unsupported reachable APIs fail with actionable diagnostics; guarded rewrites reject unexpected method bodies. All game types and their dependencies can load under the desktop runtime without unexplained missing references.

#### Stage 4 Prove iOS execution before full gameplay work

Status: complete, 2026-11-27. Build 3 imports the XAP on the arm64 Simulator and a physical iPhone 16 Pro. After reboot, the iPhone executed the persisted assemblies and activated the original reader on a normal Home Screen launch. The verified route uses the content-free Mono interpreter host with local XAP import. [iOS imported IL probe](../../runtime/ios-payload-probe.md)

Use the matching MonoGame iOS host and runtime configuration to test loading a small locally prepared IL payload and then the actual ilomilo assembly set. Test reader activation and cross-assembly generic/reflection paths, not only a trivial delegate. For the preferred content-free host, import the XAP after installation, persist the prepared payload, and execute it on a normal launch after a force quit and reboot without a debugger or per-launch JIT service.

Start by investigating the supported .NET interpreter configuration; do not select NativeAOT for a runtime-import design. A successful Zombies probe is useful precedent but does not prove this MonoGame host. If imported-code execution fails or performance becomes unacceptable, investigate a personal Mac build that prepares the player's assemblies before iOS compilation. Validate that fallback's AOT compatibility and reader rooting rather than merely adding DLLs as bundle resources.

Acceptance: record the exact IPA/runtime identity and physical-device trace for the selected path. The imported-code path must execute persisted ilomilo code after reboot. The personal-build fallback must execute game code included in the compilation inputs. Document the chosen installation workflow and keep any unproven route experimental. Rendering and full gameplay remain later gates.

#### Stage 5 Load original content and establish iOS audio conversion

Probe all 497 XNBs with the iOS content manager, using DesktopGL for diagnosis. Validate phone-specific texture formats, cubemaps, sound encodings, font data, model tags and skinning information, custom level reader layout, and material/animation sidecar paths. Preserve case-sensitive names and external-reference relationships. Use a case-aware resolver only with collision detection and recorded mappings.

Reuse XNB bytes that load correctly. Convert only unsupported payloads, recording the original hash, format, conversion, output hash, and destination platform. Do not assume MGCB can rebuild compiled XNBs without source assets. Investigate built-in effect/model deserialization first; recover or replace custom shader content only if the inventory and loading evidence require it.

Inspect and decode all WMA streams and choose a proven MonoGame playback path on iOS. Use WAV/PCM for diagnosis and choose streaming music containers and codecs after device playback, memory, and seeking tests. Adapt Song references or use a focused music adapter if required. Do not ship QOA without an explicit decoder integration. Keep any reused codec's source and notices as required by its license.

On a physical iPhone, every asset must load or have a documented, tested conversion. Required model, animation, font, level, and material data must render in probes. Verify playback of all 12 songs and 60 sound assets, including looping, timing, pause and resume, interruption recovery, and bounded audio memory.

Build 4 passed on iPhone 16 Pro running iOS 27.2.1. All 497 XNBs loaded and matched the Simulator hashes. The render capture, playback and memory report, and manual interruption check close Stage 5. [Physical device results](../../runtime/ios-content-probe.md#recorded-validation)

#### Stage 6 Reach the original menu and one complete level on iOS

Status: complete, 2026-11-27. The user completed one level with sound on DesktopGL and later confirmed Stage 6 validation on the physical iPhone. [Host and validation](../../runtime/ios-game.md)

Construct `WPGame.Game1` through a host that preserves original initialization and game-loop behavior. Resolve failures one at a time with exact logs. Verify aspect ratio, viewport, coordinate systems, depth/culling, transparency, skinned animation, lighting, and camera behavior using representative original assets. Add basic desktop mouse/keyboard controls for repeatable diagnosis.

On a physical iPhone, verify that a cold launch reaches a stable title and menu, enters a playable level, switches characters, completes the level, and returns through the expected screens. Verify a save and a full process restart. Also exercise offscreen presentation and the identified camera and draw hooks with the original-game slice. Rendering must preserve simulation state and allow the view override to reach world effects while the UI stays usable. Record unresolved stereo restrictions for the Quest probe and label rendering or behavior conclusions as inferred when no original reference exists.

#### Stage 7 Finish iOS input, lifecycle, and persistence

Status: in progress, 2026-11-27. Build 14 implements safe-area touch mapping, focus and audio lifecycle handling, and recoverable saves. The signed update loaded the unchanged iPhone profile. The remaining hands-on input, audio and persistence checks keep device acceptance open. [Stage 7 validation](../../runtime/ios-game.md#stage-7)

Preserve the original touch model while mapping window coordinates to the game's viewport. Validate multi-touch, gestures, accelerometer use or an explicit alternative, safe areas, high-DPI screens, supported orientations, and controller availability. Handle backgrounding, interruptions, focus loss, graphics resource recreation, and iOS audio-session changes without duplicate loops or subscriptions.

Implement atomic app-private saves and durable preferences separately from replaceable imported content. Preserve the original serialization contract where practical. Test corrupt saves, interrupted writes, reimport, app updates, restart and OS termination. Define offline achievement/leaderboard behavior clearly and verify that service changes do not prevent progression.

Acceptance: playable touch controls and correct hit targets on different device sizes; repeated suspend/resume and rotation where supported; audio recovery; successful save/reload after forced termination; import/update retains progress. Logs explain failures without exposing personal device data in committed records.

#### Stage 8 Validate the complete game and performance on iOS

Expand the feature matrix to all levels, chapters, tutorials, puzzles, collectibles, cutscenes, unlocks, menus and localized flows actually found in this XAP. Validate progression and final completion against available original evidence. Check all five localization satellites and the default language, including font coverage.

Set a concrete performance budget from the original timing configuration and measured representative devices. Record frame-time distribution, peak memory, cold-start/import time, thermal behavior and battery impact. Include demanding animated scenes and long play sessions. Revisit the iOS interpreter/personal-build decision if measured performance misses that budget.

Record a passing result or an explicit release-blocking issue for every inventoried feature. Complete representative start-to-finish progression on physical iOS hardware and verify the performance budget there.

#### Stage 9 Package iOS and rehearse player installation

Implement the Stage 4 workflow. For the import host, implement the system picker and transactional on-device preparation with progress, cancellation, failure recovery, reimport, and a working on-device audio converter. For the personal compiled IPA, provide a guided Mac command that prepares the player's XAP as part of the build. Document the tested signing and installation steps, including Sideloadly if it is used for the selected workflow.

Provide `build-ipa` for the validated iOS route. Keep personal game-bearing IPAs and signing keys in ignored `private/`. Package the public host under `out/` if the importer route passes. Public builds must contain only authored host code and permitted dependencies, with dependency notices and applicable source materials for reused components.

A fresh installation on a physical iPhone must reach gameplay using the documented player workflow without relying on this developer checkout. Rehearse cancellation, wrong XAP, low storage, corrupt input, replacement, and app update as applicable to the selected route. Audit final archives, assemblies, resources, and symbols. Public packages must exclude original game bytes, prepared binaries, signing secrets, and personal paths. Close all iOS release blockers before starting Android.

### Android full port

#### Stage 10 Verify the Android smoke host on hardware

After iOS acceptance, restore the Android toolchain using the smoke host guide and rebuild the locked ARM64 APK. Install it on a physical Android device and record the toolchain, device, rendering, touch, and audio results. The device must display the authored sprite and skinned mesh, respond to touch, and play the test tone before original-game bring-up.

#### Stage 11 Prepare Android assemblies, content, and audio

Reuse the iOS preparation pipeline, guarded patches, bridges, and hooks. Build the framework-facing code against MonoGame's Android package and validate the full assembly set and localization satellites against the Android ABI. Verify execution of the prepared assembly set on a physical device, including content reader activation and cross-assembly generic and reflection paths.

Repeat the Stage 5 content and audio checks on Android. Reuse compatible XNBs and conversions, record any Android-specific conversions, and verify all 12 songs and 60 sound assets with the same playback, interruption, and memory checks.

#### Stage 12 Reach one complete level and finish Android platform integration

Repeat the Stage 6 original-game checks on physical Android hardware, from cold launch through level completion and save/restart. Adapt the Stage 7 input, lifecycle, and persistence work for Android. Validate Android Back, touch across screen sizes, supported orientations, background and resume, audio interruptions, surface recreation, and progress retention after process termination, reimport, and app update.

#### Stage 13 Validate the complete game and performance on Android

Repeat Stage 8 on physical Android hardware. Record Android results for every inventoried feature, localization, and representative start-to-finish progression. Measure frame times, peak memory, cold startup and import times, thermal behavior, and battery impact during sustained play. Resolve all Android release blockers.

#### Stage 14 Package Android and rehearse player installation

Implement Android's system file picker and transactional first-launch XAP import, including progress, cancellation, recovery, reimport, and on-device audio conversion. Provide `build-apk` for personal testing and a public installer build for the validated importer. Keep personal game-bearing packages and signing keys in ignored `private/` and audited public artifacts under `out/`.

A fresh installation on physical Android hardware must reach gameplay through the documented workflow without relying on this developer checkout. Rehearse the Stage 9 import and update failure cases and apply the same public package audit and dependency notice requirements.

### Future Quest architecture probe

#### Stage 15 Validate a standalone Quest backend

Run a bounded experiment with authored code. Reproduce a native OpenXR sample on standalone Quest 3 with pinned tools and Android ARM64 dependencies. Compare KNI's native Oculus path with a small MonoGame/OpenXR adapter. Inspect the binding, loader, and maintained source. Prefer OpenGL ES if it matches the proven mobile backend. Evaluate Vulkan after demonstrating the selected Android backend and its image interop.

Render an authored animated scene with two asymmetric eye views from one simulation state and include skinned rendering where practical. Exercise offscreen UI, controller ray and button input, session focus loss, recentering, and suspend and resume. Verify GPU image submission and identify required framework changes. Use the Stage 0 IL inventory and Stage 6 original-game presentation checks to validate assumptions about camera and draw hooks. Track original-game stereo validation for the later Quest port.

Record the backend decision in `docs/foundation/quest-architecture.md`, including candidate revisions, consequences for the mobile ports, framework and native dependency licenses, adapter ownership, required patches, rendering limitations, performance measurements, and unresolved gates. Leave the Quest gate open if a headset is unavailable.

A standalone Quest 3 trace must demonstrate authored stereo rendering, one simulation update sequence shared by both eyes, GPU image submission, controller actions, and session recovery. Record CPU and GPU frame times at a supported refresh rate with headroom for original gameplay. The display interval is `1000 / refreshHz` ms, about 13.9 ms at 72 Hz or 11.1 ms at 90 Hz. A virtual-screen probe can precede the stereo test.

## Planned developer commands

Preserve the sister project's dot-sourced `. ./dev.ps1` workflow. Stage 0 implemented `inspect-game` and Stage 2 added `prepare-game`. The remaining commands are planned interfaces. Add cross-platform shell entry points for iOS/Mac operations where needed.

| Command | Expected behavior |
| --- | --- |
| `inspect-game -XapPath <path>` | Read-only input verification and metadata/content reports. |
| `prepare-game -XapPath <path> -Platform <target>` | Deterministic private preparation for the matching framework. |
| `build-game -XapPath <path>` | Build authored desktop projects, prepare and verify inputs, then atomically replace `private/run/current/`. |
| `run-game` | Launch the last successfully staged desktop build with explicit persistent data paths. |
| `build-ipa -XapPath <path>` | Build the personal iOS route selected by the execution gate, requiring a compatible Mac/Xcode setup. |
| `build-apk -XapPath <path>` | Prepare, validate and package a personal Android test APK during the Android phase. |
| `build-installer -Platform <target>` | Package the implemented public host/importer for that platform. |
| `audit-release -ArtifactPath <path>` | Check the actual package contents, notices and exclusion rules. |

Once `build-game` exists, require a successful `. ./dev.ps1; build-game` before delivering runtime code changes, together with checks appropriate to the affected platform. A desktop success does not satisfy an Android or iOS build/execution requirement. Record platform checks that cannot run on the current machine explicitly.

## Completion criteria

The iOS port is complete when physical iPhones pass the gameplay, performance, and installation checks through Stage 9. This includes offline play, full inventoried progression, music and sound effects, progress retained across restart and update, and recovery from lifecycle events. Apply the same completion criteria on physical Android hardware through Stage 14. Repository and public package audits must exclude original game content and personal signing material. Record any open device checks and the next experiment.

The future Quest architecture probe has its own completion criteria. A later Quest release plan must validate original-game stereo, headset input and UI, sustained frame times and thermal budgets, comfort, import and installation, and headset lifecycle on the actual device. Describe Quest support as unvalidated while its device checks remain open.

## Reference sources

- [MonoGame supported platforms](https://docs.monogame.net/articles/getting_started/platforms.html): Android and iOS package/host boundaries.
- [MonoGame May 2026 board minutes](https://monogame.net/blog/2026-05-13-meeting/): upstream OpenXR scope and extension policy.
- [KNI repository](https://github.com/kniEngine/kni) and [changelog](https://github.com/kniEngine/kni/blob/main/CHANGELOG.md): advertised mobile/native Oculus targets, XR work and compatibility changes; device support still requires the probe above.
- [FNA FAQ](https://fna-xna.github.io/docs/0%3A-FAQ/) and [FNA.NET fork](https://github.com/FNA-NET/FNA): distinguish upstream Android policy from independent fork support claims.
- [Khronos OpenXR hello_xr](https://github.com/KhronosGroup/OpenXR-SDK-Source/tree/main/src/tests/hello_xr) and [Meta OpenXR SDK](https://github.com/meta-quest/Meta-OpenXR-SDK): native Android session, graphics-binding and frame-submission references. Review licenses per reused component rather than assuming every Meta SDK file has the same terms.
- [Silk.NET](https://github.com/dotnet/Silk.NET): candidate C# OpenXR bindings; not a MonoGame presentation backend.
- [StereoKit](https://github.com/StereoKit/StereoKit) and [MonoXR](https://github.com/Mattlekim/MonoXR): alternative XR/reference implementations with different renderer/platform boundaries.
- MonoGame release used by the Stage 1 smoke hosts. [MonoGame 3.8.6.1 release](https://github.com/MonoGame/MonoGame/releases/tag/v3.8.6.1)
- [Microsoft interpreter documentation for .NET 10](https://learn.microsoft.com/en-us/dotnet/maui/macios/interpreter?view=net-maui-10.0): iOS interpreter behavior and performance tradeoffs; validate properties on the selected non-MAUI game host.
- [Microsoft NativeAOT limitations](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/): dynamic assembly loading restrictions for the runtime-import decision.
- Sister-project local references: `../z0mb1es-rec0mp1led/docs/foundation/architecture.md`, `docs/plans/`, `installer/android/README.md`, `docs/runtime/ios-execution.md`, and `LICENSE`. These are design references, not runtime/build dependencies.
