# ilomilo MonoGame mobile implementation plan with future Quest support

Date: 2026-11-19. Status: in progress as of 2026-11-21; Stage 0 complete. Stage 1 is next.

Architecture revision: 2026-11-21. Android and iOS remain the release scope; standalone Meta Quest 3 is a future target that informs framework selection and runtime boundaries now.

Port the supplied Windows Phone ilomilo XAP to Android and iOS using MonoGame. Keep the original compiled gameplay implementation, prepare it locally from the player's XAP, and adapt platform dependencies through authored bridges and guarded assembly rewriting. Use a desktop host to diagnose compatibility problems, while testing both mobile targets early.

## Scope and decisions

- Match the sister Z0MB1ES recompilation project's top-level folder structure and `Port.*` project naming.
- Use GNU GPL version 2 for authored port code, matching the sister project. Copy its `LICENSE` unchanged. Preserve attribution for reused tools and the separate licenses of MonoGame, Mono.Cecil, codecs, and other dependencies. This does not relicense original game material.
- Keep all three original game assemblies, localization satellites, and assets local. Do not commit decompiled source or prepared game binaries. Preserve original input bytes and produce separate versioned outputs.
- Use MonoGame platform packages as the provisional desktop, Android, and iOS baseline. Evaluate KNI and a narrow MonoGame/OpenXR integration in Stage 1A before locking the framework architecture. FNA and FNA.NET are comparison candidates, not planned dependencies; reopen that choice only with stronger device evidence. Keep framework implementations isolated by host/build target.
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
dev.ps1                            # inspect-game implemented; other commands planned
IlomiloPort.sln                     # planned authored solution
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
  abi_check/                      # full-signature compatibility validation
  prepare-cli/                     # local preparation command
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

Use shared bridge and hook source, compiled for each framework target. Select one tested MonoGame release across targets where packages permit it. The upstream `3.8.6.1` release is a candidate; Stage 1 must confirm package availability and the compatible SDK/workload combination before writing exact pins. The sister project's .NET 10 setup is a starting reference, not an automatic toolchain requirement.

## Framework choice with Quest 3 in view

The following is a source-based assessment as of 2026-11-21, not a claim of successful local builds or headset execution. Recommendations are engineering judgments; Stage 1A must supply device evidence.

| Option | Evidence and implications | Decision for this plan |
| --- | --- | --- |
| Upstream MonoGame | Officially supports Android and iOS. Its May 2026 board minutes leave OpenXR integration to community enabling work rather than an embedded framework feature. Mobile support alone does not provide XR frame scheduling, tracking, or swapchains. | Retain as the mobile baseline while testing the required extension points early. |
| KNI (`kniEngine/kni`) | A MonoGame/XNA Touch derivative advertising mobile and native Oculus VR/AR support. Its changelog records a native Oculus backend, an XR library, and recent LibOXR updates. It also records assembly splits/renames and shader-format changes. | Primary fork candidate for the Quest experiment. Verify exact OpenXR implementation, current .NET iOS tooling, native dependencies, licenses, XNB readers and full ABI compatibility before selecting it. Its platform list does not prove this imported game works. |
| Upstream FNA | Official documentation excludes Android support. Existing sister-project reuse is valuable, but does not establish an upstream standalone Quest route. | No framework switch for VR alone. |
| FNA.NET (`FNA-NET/FNA`) | An independent FNA fork advertising ARM64 Android OpenGL/Vulkan and Apple support. That establishes a candidate mobile backend, not a validated OpenXR integration. | Fallback research option if measured compatibility favors it; it still needs a Quest host, graphics interop and device validation. |
| MonoGame plus authored OpenXR adapter | Khronos `hello_xr` and Meta's native SDK provide implementation references. C# bindings such as Silk.NET expose API calls, but do not integrate MonoGame's device, game loop or render targets. | Prefer a small adapter and, only where needed, a narrowly maintained framework patch/fork. Prove GPU texture transfer or swapchain binding, state restoration and frame ownership on Android before committing. |
| StereoKit / MonoXR | StereoKit provides C#/OpenXR and Quest support but is a separate renderer/API rather than an XNA binary replacement. MonoXR currently documents a Windows D3D11 overlay implementation. | Useful reference material; neither is a demonstrated drop-in standalone Quest backend for these assemblies. |

Prefer one framework family across hosts if it passes the mobile and Quest gates. A separate KNI-based Quest host remains possible, with separately prepared assemblies, content, bridges and ABI reports. Do not load MonoGame and KNI as interchangeable XNA type providers in one process. Do not undertake a custom XNA implementation: replacing content readers, effects, skinning and graphics semantics would greatly expand the preservation work.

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

Run stages in order, including Stage 1A between Stages 1 and 2. Each stage ends with an implementation-log entry containing commands, tool/input identities, results, remaining failures, and the next experiment. Use focused tests for compatibility and data integrity; avoid tests that merely repeat configuration values. A stage can record successful static checks while leaving its device gate open, but cannot be marked complete until its stated acceptance passes.

### Stage 0 Establish evidence and supported input

Status: complete, 2026-11-21. Delivered the [inspection workflow](../../foundation/inspection.md), [behavior evidence](../../records/behavior-evidence.md), and [feature matrix](../../records/feature-matrix.md). All eight DLLs and 63 templates are inventoried; data/IL classify 61 puzzle candidates and two train finale scenes. Repeatability, input integrity, unsupported-input rejection and ignore rules are checked by `python tests/check_stage0.py`. The connected original Windows Phone boots, but ilomilo does not launch; behavioral comparisons remain open and are not required to close this static-inspection stage.

Create machine-readable `config/supported-versions.json` from the fingerprints above. Generate inventories of all assemblies, references, entry types, resources, content readers, assets, music streams, and original lifecycle/input/save/service call sites. Include simulation/draw side effects, camera matrix producers/consumers, culling, UI drawing and backbuffer assumptions needed to assess future stereo hooks. Create `docs/records/behavior-evidence.md` and `feature-matrix.md`, separating observed original behavior from IL-based inference. Identify actual playable content from game data rather than treating all 63 custom files as levels.

Acceptance: inspection reproduces the recorded inventory without executing or changing original game code; a modified or unsupported XAP is rejected clearly; every proprietary output remains ignored. Record whether an original phone/emulator is available as a behavioral reference.

### Stage 1 Bootstrap MonoGame and platform smoke hosts

Create the authored solution, SDK pin, build settings, package locks, dependency configuration, and bootstrap instructions. Start with DesktopGL for Windows development and the supported Android/iOS package targets. Prove an authored triangle or textured sprite, a skinned mesh where practical, touch input, and audio on the selected backends. Select exact .NET, MonoGame, Java/Android SDK, and Xcode/iOS workload versions from successful builds. Install toolchains locally where practical instead of changing unrelated global tooling.

Acceptance: a reproducible desktop smoke host runs; Android and iOS smoke projects build with the pinned compatible tools; each physical mobile device renders and produces input/audio evidence. If a Mac or device is unavailable, record the external blocker and leave that target's execution gate open. SDK installation or an emulator screenshot does not establish physical-device support.

### Stage 1A Validate the future Quest architecture before framework lock

Run a bounded authored-code experiment, without attempting a full VR port. First reproduce a native OpenXR sample on standalone Quest 3 with pinned tools and Android ARM64 dependencies. Compare KNI's native Oculus path against the smallest practical MonoGame/OpenXR adapter. Inspect the actual binding/loader and maintained source rather than inferring OpenXR support from an Oculus package name. Prefer an OpenGL ES probe if it matches the proven mobile backend; Vulkan is an option only after the selected framework's Android backend and image interop are demonstrated.

Render an authored animated scene with two asymmetric eye views from one simulation state; include skinned rendering where practical. Exercise offscreen UI and controller ray/button input, and inspect session focus loss, recentering and suspend/resume. Prove framework-to-runtime GPU image submission and identify any framework changes required. Use the Stage 0 IL inventory to specify the original camera/draw hooks and remaining risks; do not claim original-game stereo compatibility from the authored scene alone. When the Stage 6 original-game slice exists, validate those hook assumptions before closing the integration risk.

Record a decision in `docs/foundation/quest-architecture.md`: selected candidate and revisions, mobile/iOS compatibility consequences, framework/native dependency licenses, adapter ownership, required patches, rendering limitations, performance measurements and unresolved gates. Keep Android and iOS as the release requirements. If no Quest device is available, continue reversible mobile work against the seams above, leave the Quest gate open and label the framework choice provisional; desktop PCVR success is useful supporting evidence only.

Acceptance: a standalone Quest 3 trace demonstrates stereo authored rendering, one simulation advance sequence shared by both eyes, GPU image submission, controller actions and session recovery. Record CPU/GPU frame times at a supported refresh rate negotiated with the runtime, with headroom for original gameplay; the display interval is `1000 / refreshHz` ms (about 13.9 ms at 72 Hz or 11.1 ms at 90 Hz). A virtual-screen probe may be an intermediate result, but cannot close the stereo gate. Framework selection is final only when its mobile gates and this architectural probe pass, with the original-game hook risk tracked separately until Stage 6.

### Stage 2 Implement deterministic preparation and ABI validation

Adapt extraction and preparation tools for all three assemblies and localization satellites. Reject archive traversal, duplicate/case-colliding destinations, excessive expansion, missing files and hash mismatches. Preserve immutable originals, use temporary staging, and publish complete prepared versions atomically. Key caches by input, patch set, tools and destination framework identities.

Retarget old framework references and report every unresolved type/member before attempting game startup. Implement synthetic fixtures for generic methods, nested types, virtual overrides, enum/value types, cross-assembly references, and references that differ between targets. Inventory static constructors and reflection/content reader activation paths that need runtime validation.

Acceptance: repeat preparation with identical inputs produces identical gameplay/content bytes; receipts identify all inputs and outputs. The destination ABI check reports no unexplained unresolved references in the complete assembly set. Failed preparation leaves the previous prepared build intact and never executes game code during inspection.

### Stage 3 Implement the compatibility bridge and guarded patches

Map the actual reachable Windows Phone API surface: `PhoneApplicationService` lifecycle, accelerometer events, phone tasks, isolated storage, Xbox gamer services, achievements/leaderboards, and media interactions. Decide per call whether to preserve it through MonoGame, implement an OS adapter, provide an explicit offline equivalent, or remove an unreachable platform flow with a narrowly guarded patch. Inspect trial checks and game entitlement behavior explicitly before adapting service results.

Create `patches/` specifications with original assembly hashes, exact signatures, expected IL structure, transformation reasons, and validation. Avoid broad success-returning stubs. Route sensor and lifecycle events onto the correct game thread and retain the original mobile update/draw behavior, with the explicit frame-ownership seams required for a future XR host.

Acceptance: synthetic bridge contract checks pass; unsupported reachable APIs fail with actionable diagnostics; guarded rewrites reject unexpected method bodies. All game types and their dependencies can load under the desktop runtime without unexplained missing references.

### Stage 4 Prove iOS execution before full gameplay work

Use the matching MonoGame iOS host and runtime configuration to test loading a small locally prepared IL payload and then the actual ilomilo assembly set. Test reader activation and cross-assembly generic/reflection paths, not only a trivial delegate. For the preferred content-free host, import the XAP after installation, persist the prepared payload, and execute it on a normal launch after a force quit and reboot without a debugger or per-launch JIT service.

Start by investigating the supported .NET interpreter configuration; do not select NativeAOT for a runtime-import design. A successful Zombies probe is useful precedent but does not prove this MonoGame host. If imported-code execution fails or performance becomes unacceptable, investigate a personal Mac build that prepares the player's assemblies before iOS compilation. Validate that fallback's AOT compatibility and reader rooting rather than merely adding DLLs as bundle resources.

Acceptance: record the exact IPA/runtime identity and physical-device trace for the selected path. The imported-code path must execute persisted ilomilo code after reboot. The personal-build fallback must execute game code included in the compilation inputs. Document the chosen installation workflow and keep any unproven route experimental. Rendering and full gameplay remain later gates.

### Stage 5 Load original content and establish audio conversion

Probe all 497 XNBs with the appropriate per-platform content manager. Validate phone-specific texture formats, cubemaps, sound encodings, font data, model tags and skinning information, custom level reader layout, and material/animation sidecar paths. Preserve case-sensitive names and external-reference relationships. Use a case-aware resolver only with collision detection and recorded mappings.

Reuse XNB bytes that load correctly. Convert only unsupported payloads, recording the original hash, format, conversion, output hash, and destination platform. Do not assume MGCB can rebuild compiled XNBs without source assets. Investigate built-in effect/model deserialization first; recover or replace custom shader content only if the inventory and loading evidence require it.

Inspect/decode all WMA streams and choose a proven MonoGame playback path for each platform. WAV/PCM is a diagnostic baseline; choose streaming music containers/codecs after device playback, memory and seeking tests. Adapt Song references or use a focused music adapter if required. Do not ship QOA without an explicit decoder integration. Keep any reused codec's source and notices as required by its license.

Acceptance: every asset either loads or has a documented, tested conversion; required model, animation, font, level and material data render in probes. All 12 songs and 60 sound assets load and play through their intended path. Verify looping, timing, pause/resume, interruption recovery, and bounded audio memory on both mobile targets.

### Stage 6 Reach the original menu and one complete level

Construct `WPGame.Game1` through a host that preserves original initialization and game-loop behavior. Resolve failures one at a time with exact logs. Verify aspect ratio, viewport, coordinate systems, depth/culling, transparency, skinned animation, lighting, and camera behavior using representative original assets. Add basic desktop mouse/keyboard controls for repeatable diagnosis.

Acceptance: cold launch reaches a stable title/menu, enters a playable level, switches characters, completes the level, and returns through the expected screens. Verify a save and a full process restart. Capture Android and iOS device evidence of this vertical slice before broadening feature coverage. Also verify offscreen presentation and the identified camera/draw seams with the actual original-game slice: rendering must preserve simulation state and allow the view override to reach world effects while UI remains usable. Record unresolved stereo-specific restrictions for the future Quest plan; this check does not require a complete VR adaptation. Record rendering or behavior conclusions as inferred when no original reference exists.

### Stage 7 Finish mobile input lifecycle and persistence

Preserve the original touch model while mapping window coordinates to the game's viewport. Validate multi-touch, gestures, accelerometer use or an explicit alternative, safe areas, high-DPI screens, supported orientations, Android Back, and controller availability. Handle backgrounding, interruptions, focus loss, surface/device recreation, and iOS audio-session changes without duplicate loops or subscriptions.

Implement atomic app-private saves and durable preferences separately from replaceable imported content. Preserve the original serialization contract where practical. Test corrupt saves, interrupted writes, reimport, app updates, restart and OS termination. Define offline achievement/leaderboard behavior clearly and verify that service changes do not prevent progression.

Acceptance: playable touch controls and correct hit targets on different device sizes; repeated suspend/resume and rotation where supported; audio recovery; successful save/reload after forced termination; import/update retains progress. Logs explain failures without exposing personal device data in committed records.

### Stage 8 Validate the complete game and performance

Expand the feature matrix to all levels, chapters, tutorials, puzzles, collectibles, cutscenes, unlocks, menus and localized flows actually found in this XAP. Validate progression and final completion against available original evidence. Check all five localization satellites and the default language, including font coverage.

Set a concrete performance budget from the original timing configuration and measured representative devices. Record frame-time distribution, peak memory, cold-start/import time, thermal behavior and battery impact. Include demanding animated scenes and long play sessions. Revisit the iOS interpreter/personal-build decision if measured performance misses that budget.

Acceptance: every inventoried feature has a passing result or an explicit release-blocking issue; complete representative start-to-finish progression on both device platforms. A desktop method-preparation sweep or a passing compile does not substitute for mobile execution.

### Stage 9 Package and rehearse player installation

Implement Android's system file picker and a transactional first-launch XAP import with progress, cancellation, failure recovery, and reimport. For iOS, implement the selected Stage 4 workflow: system picker and on-device preparation for the validated import host, or a guided Mac command for a personal compiled IPA. The public importer route needs a working on-device audio converter; invoking a developer-machine FFmpeg process is not a mobile solution.

Provide `build-apk` for personal Android testing, `build-ipa` for the validated iOS route, and public packaging commands with clearly different output locations. Keep personal game-bearing APKs/IPAs and signing keys in ignored `private/`. Public outputs under `out/` must contain only authored host code and permitted dependencies; include dependency notices and the applicable source materials for reused components. Desktop installation is optional after both mobile workflows work.

Acceptance: a new Android installation and a newly installed iOS build reach gameplay using the documented player workflow, with no hidden dependency on this developer checkout. Rehearse cancellation, wrong XAP, low storage, corrupted import, replacement, and app update. Audit final archives, assemblies, resources and symbols for original game bytes, prepared binaries, signing secrets and personal paths. A signed APK/IPA alone does not pass gameplay acceptance or establish store availability.

## Planned developer commands

Preserve the sister project's dot-sourced `. ./dev.ps1` workflow. `inspect-game` is implemented in Stage 0; the remaining commands below are planned interfaces. Add cross-platform shell entry points for iOS/Mac operations where needed.

| Command | Expected behavior |
| --- | --- |
| `inspect-game -XapPath <path>` | Read-only input verification and metadata/content reports. |
| `prepare-game -XapPath <path> -Platform <target>` | Deterministic private preparation for the matching framework. |
| `build-game -XapPath <path>` | Build authored desktop projects, prepare and verify inputs, then atomically replace `private/run/current/`. |
| `run-game` | Launch the last successfully staged desktop build with explicit persistent data paths. |
| `build-apk -XapPath <path>` | Prepare, validate and package a personal Android test APK. |
| `build-ipa -XapPath <path>` | Build the personal iOS route selected by the execution gate, requiring a compatible Mac/Xcode setup. |
| `build-installer -Platform <target>` | Package the implemented public host/importer for that platform. |
| `audit-release -ArtifactPath <path>` | Check the actual package contents, notices and exclusion rules. |

Once `build-game` exists, require a successful `. ./dev.ps1; build-game` before delivering runtime code changes, together with checks appropriate to the affected platform. A desktop success does not satisfy an Android or iOS build/execution requirement. Record platform checks that cannot run on the current machine explicitly.

## Completion criteria

The port is ready for a playable mobile release when both physical Android and iOS devices can install through a documented workflow, run the original game offline, complete the inventoried progression, play music/SFX, preserve progress across restart/update, and recover correctly from platform lifecycle events. Repository and public package audits must exclude original game content and personal signing material. Leave failed device gates open and describe the smallest next experiment instead of calling a build playable.

Quest is a separate future release gate. This plan establishes evidence and extension points for it; it does not promise an immersive build. If the Quest probe remains blocked, mobile release readiness can still be assessed independently, but describe the architecture as designed for future VR with unvalidated Quest support. A later Quest plan must validate original-game stereo, headset input/UI, sustained frame-time and thermal budgets, comfort, import/install workflow and headset lifecycle on the actual device.

## Reference sources

- [MonoGame supported platforms](https://docs.monogame.net/articles/getting_started/platforms.html): Android and iOS package/host boundaries.
- [MonoGame May 2026 board minutes](https://monogame.net/blog/2026-05-13-meeting/): upstream OpenXR scope and extension policy.
- [KNI repository](https://github.com/kniEngine/kni) and [changelog](https://github.com/kniEngine/kni/blob/main/CHANGELOG.md): advertised mobile/native Oculus targets, XR work and compatibility changes; device support still requires the probe above.
- [FNA FAQ](https://fna-xna.github.io/docs/0%3A-FAQ/) and [FNA.NET fork](https://github.com/FNA-NET/FNA): distinguish upstream Android policy from independent fork support claims.
- [Khronos OpenXR hello_xr](https://github.com/KhronosGroup/OpenXR-SDK-Source/tree/main/src/tests/hello_xr) and [Meta OpenXR SDK](https://github.com/meta-quest/Meta-OpenXR-SDK): native Android session, graphics-binding and frame-submission references. Review licenses per reused component rather than assuming every Meta SDK file has the same terms.
- [Silk.NET](https://github.com/dotnet/Silk.NET): candidate C# OpenXR bindings; not a MonoGame presentation backend.
- [StereoKit](https://github.com/StereoKit/StereoKit) and [MonoXR](https://github.com/Mattlekim/MonoXR): alternative XR/reference implementations with different renderer/platform boundaries.
- [MonoGame 3.8.6.1 release](https://github.com/MonoGame/MonoGame/releases/tag/v3.8.6.1): candidate framework release, subject to Stage 1 toolchain validation.
- [Microsoft interpreter documentation for .NET 10](https://learn.microsoft.com/en-us/dotnet/maui/macios/interpreter?view=net-maui-10.0): iOS interpreter behavior and performance tradeoffs; validate properties on the selected non-MAUI game host.
- [Microsoft NativeAOT limitations](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/): dynamic assembly loading restrictions for the runtime-import decision.
- Sister-project local references: `../z0mb1es-rec0mp1led/docs/foundation/architecture.md`, `docs/plans/`, `installer/android/README.md`, `docs/runtime/ios-execution.md`, and `LICENSE`. These are design references, not runtime/build dependencies.
