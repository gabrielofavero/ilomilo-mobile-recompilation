# Behavior evidence

Stage 0, 2026-11-21. Supported input: `ilomilo-wp-1.2.0.0`, fingerprinted in [the catalog](../../config/supported-versions.json). Reproduce with [the inspection workflow](../foundation/inspection.md). Full original metadata, strings, IL and parsed game data remain in ignored reports.

## Evidence classes and reference hardware

**Observed package facts** below are read directly from the supplied bytes. **IL/data inference** describes likely behavior from code or data and has not been observed running. **Execution evidence** requires a usable original or port runtime.

The connected Windows Phone was identified on 2026-11-21 as a **Lumia 640 XL (RM-1066), Windows 10 Mobile 15063.1868**. Both installed retail games fail process creation with **`0xC0EA0001`, no applicable app licenses found**, in SDK-triggered ETW captures. The same failures persist after the user corrected its 2015 clock to 2026 and after a normal restart. See [phone diagnosis](../foundation/phone-recovery.md) for evidence and access limitations. Neither retail original has been replaced. Both original installations and their app data have now been exported, independently verified against second phone reads and archived privately. Separate recovery copies made from the supplied XAPs are installed; both original saves were restored into those copies and verified by readback. Separate per-game launch captures show each copy loading XNA content and emitting Update/Draw/DevicePresent events without the previous licensing error. Visual gameplay checks still await renewed projection permission after the final filesystem-access restart, so this is not yet a usable gameplay comparison. No working emulator has been reported. The installed retail version has not been matched to the supported XAP; its compiled files differ from the supplied assemblies. Reference gameplay and version identification remain open tasks without preventing static inspection.

## Observed package facts

| Evidence | Result |
| --- | --- |
| Package | SHA-256 matches the plan; 986 ZIP entries, 930 files including one empty file, 929 nonempty files, 45,825,853 uncompressed bytes. |
| Entry point | `AppManifest.xaml` names `WPGame.Game1`; metadata confirms inheritance through `IloMilo.GameEngine` to XNA `Game`. Phone manifest declares version 1.2.0.0, Windows Phone 7.1, XNA. This identifies the supplied package, not retail authenticity. |
| Assemblies | Three main DLLs plus **five** localization satellites: de-DE, es-ES, fr-FR, it-IT and sv-SE. The earlier plan's six-satellite count was incorrect. |
| Metadata coverage | 325 type definitions, 2,271 method definitions, 2,264 IL bodies, 58 static constructors and 10 embedded manifest resources across all eight DLLs. |
| Content | 497 uncompressed `XNBm` v5 files: 226 Texture2D, 134 Model, 63 custom templates, 60 SoundEffect, 12 Song, one SpriteFont and one TextureCube. Every reader table and root index is inventoried; no framework loader has been run. |
| Music | 12 ASF streams, all codec tag `0x0161`, stereo, 44,100 Hz, 16-bit declared format, 12,003 average encoded bytes/second. Header duration ranges from 8.683 to 172.895 seconds. These are format/header facts, not decoding or playback evidence. |
| Template objects | Every custom template parses to EOF, contains one ILO and one MILO spawn and cube geometry. Two additionally contain TRAIN and TRAINSEAT objects. |

## IL/data inference and integration anchors

Tokens in this table refer to `IloMilo.dll` unless another assembly is specified. Offsets are decimal IL byte offsets. Consult `metadata.json` and `callsites.json` for exact signatures and original-body hashes before making patches; obfuscated names are not stable across releases.

| Area | Evidence and inference | Still unverified |
| --- | --- | --- |
| Frame timing | `GameEngine..ctor`, `0x06000143`, offsets 181–199, requests 666,666 TimeSpan ticks and fixed stepping: approximately 66.667 ms / 15 simulation updates per second. Preserve this request until execution establishes actual cadence. | Device scheduling, observed update/draw rates, slowdown behavior. |
| Lifecycle | The same constructor subscribes Activated, Deactivated, Closing and Launching through `PhoneApplicationService`. The Deactivated handler accesses application state; service calls and handlers are inventoried. | Save timing, recovery, callback threading and interrupted writes. |
| Input | `GameEngine.ProcessInput` reads touch/gesture, keyboard and gamepad APIs; `a.am` initializes and handles accelerometer readings. | Which bindings are reachable during play, gesture thresholds, sensor dependence and focus cancellation. |
| Saves | `a.y` contains isolated-storage/file-stream operations and references the save filename; `a.bi` reads/writes binary profile data and has version-handling branches. | Exact schema migration, durability, corruption handling and progress after restart. |
| Services/entitlement | `a.bs` references gamer services, achievements and leaderboards; Guide trial and marketplace paths are present. `WPGame.Game1.Update` changes profile/login state after a counter threshold and calls into the base engine. The entire supplied entry wrapper needs review. | Reachability and expected offline behavior; do not replace service or entitlement results with blanket success stubs. |
| Content activation | `LevelDataReader.Read`, `0x0600088c`, reads template version 1 and the recorded binary field order. `SkinnedModel` contains animation and skinning helpers. | MonoGame reader activation, target ABI, rendering semantics and AOT/interpreter behavior. |
| Level addressing | Path resolver `a.as.a(Int32)`, `0x06000200`, and count/mapping helpers (`0x060002ee–0x060002f4`, `0x06000205–0x06000206`) map 63 supplied templates to tutorial, story, bonus and finale groups. | Actual selection/unlocks, level completion, train interaction and final progression. |
| Audio | MediaPlayer state/song events and SoundEffect calls are present; both call sites and format headers are inventoried. | Codec decoding, loops, streaming memory, interruptions and synchronization. |

## Future stereo risks established now

`GameEngine.Draw` (`0x06000159`) is not pure rendering. It writes static fields at offsets 1, 13, 61, 67 and 73, including a counter and timing values, and calls helpers that also write state. The generated report records direct writes for draw methods and the named local call closure, alongside the update closure. A second eye must not blindly call the whole draw path again. Virtual/delegate dispatch remains an analysis limitation.

Camera production is distributed: `a.an.j(Single, a.l)` (`0x060004a6`) creates multiple look-at matrices and a perspective projection; `a.an.i` variants and `a.as.a` (`0x0600021b`) also create views. Matrix field access records identify reads/writes rather than treating a single global camera field as sufficient. `a.bj.d(Matrix, Matrix)` (`0x06000738`) distributes view/projection to BasicEffect, SkinnedEffect, AlphaTestEffect and EnvironmentMapEffect. The debug BasicEffect helper `a.bm.g` (`0x06000446`) sets its own matrices. Any view hook must reach each applicable effect consumer and account for cached transforms.

`a.bm` constructs/sets rasterizer states; candidates are in the culling inventory. Actual front-face conventions and geometry rejection have not been observed. UI/text paths use SpriteBatch and SpriteFont, including the `GameEngine.a` text helpers (`0x0600016e–0x06000175`). World-camera overrides must preserve their screen coordinates.

The constructor requests a backbuffer based on 800 × 480 multiplied by an engine scale. `GameEngine.Draw` switches render targets at offsets 95 and 1731, then draws a final texture through SpriteBatch. `a.cc.a` (`0x0600037d`) changes/restores the viewport. Offscreen presentation therefore needs explicit target/viewport ownership and restoration; no claim of safe OpenXR texture submission or stereo rendering follows from these calls.

Stage 0 used read-only inspection. iOS Stage 6 recorded an offscreen draw with a view override. The cancelled Quest plan documented matrix conventions and units, asymmetric eye projection, world/UI separation, culling and billboards, render-target color/depth formats, state restoration, transitive draw mutations, delegate/virtual calls, and original-game visual comparisons. [iOS Stage 6](../plans/finished/2026-11-19-ios-port.md#stage-6-reach-the-original-menu-and-one-complete-level-on-ios) · [Quest Stage 17](../plans/cancelled/2026-11-28-meta-quest-3.md#stage-17-make-the-original-game-playable-in-full-vr)
