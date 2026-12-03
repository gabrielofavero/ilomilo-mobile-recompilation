# Compatibility bridge and guarded calls

The supported Windows Phone XAP prepares with zero ABI diagnostics for DesktopGL and iOS. Each payload includes an authored `Port.Bridge.dll` built against the target's locked MonoGame 3.8.6.1 package. The iOS project compiles the shared bridge source against the iOS framework. The preparation receipt records the bridge hash and patch specification.

## Mapped platform calls

| Surface | Compatibility behavior |
| --- | --- |
| Phone application service | A host opens a `BridgeSession` on the game thread before constructing the game. The session supplies launch and activation modes, application state and lifecycle events. A host can dispatch directly on the game thread or post callbacks for `Pump`. |
| Accelerometer | The host advertises source availability and posts readings in the Windows Phone coordinate convention. The bridge delivers the latest valid reading on the game thread while active and discards samples on deactivation. Platform motion subscriptions and axis verification belong to the game host. |
| Gamer-service component and sign-in | The bridge exposes an offline session with no Xbox sign-in events. The entry wrapper uses its original offline profile, and the leaderboard reader displays that profile’s saved personal scores. Xbox achievement calls raise an unavailable-service diagnostic. |
| Trial checks | The game reads `Guide.IsTrialMode` and caches the result. It can request trial simulation, which the bridge honors. Without simulation or a verified entitlement provider, the bridge reports the missing provider. The original trial branches and profile logic are preserved. |
| Guide and phone tasks | Guide visibility reflects the absence of a system overlay. Guide dialogs, gamer cards, Xbox Marketplace, Windows Phone Marketplace and email composition report the missing service. A game host can add native dialogs and email composition when those flows are brought up. |
| Storage | The save opener at `IloMilo.dll` token `0x060006cb` uses `GetUserStoreForApplication` and isolated streams with the original file modes. These signatures bind to the pinned .NET runtime. Save location, migration and interruption behavior still require an iOS game-host run. |
| Media | The original `MediaPlayer` and `SoundEffect` references bind to MonoGame. WMA decoding and playback belong to the content phase. |

The phone bridge accepts lifecycle notifications and motion samples independently of frame scheduling. It does not own MonoGame's update or draw loop. The guarded transformations leave camera, timing and draw ownership with the original engine. The existing draw-side effects remain relevant to additional views. [Behavior evidence](../records/behavior-evidence.md)

## Guarded call replacements

The [supported release specification](../../patches/ilomilo-wp-1.2.0.0.json) enumerates 16 call sites in five methods. Preparation checks the original DLL hash, method token and signature, raw IL SHA-256, offset, opcode, member signature and declaring assembly identity before writing the rewritten assembly set. The replacement must consume the same arguments and return the same type. The emitted ABI check resolves every replacement. A changed signature, body or call site produces a diagnostic with the method and offset when available.

Two static adapters forward the old `SpriteBatch.Begin` signatures to the MonoGame overload with its optional defaults. The matrix adapter composes the input matrix with the quaternion rotation on the right and preserves the by-reference call ABI. The desktop fixture checks rotation order and input/output aliasing. [MonoGame matrix implementation](https://github.com/MonoGame/MonoGame/blob/develop/MonoGame.Framework/Matrix.cs), [FNA XNA-compatible transform](https://github.com/FNA-XNA/FNA/blob/master/src/Matrix.cs)

## Checks

```sh
python tests/check_stage2.py
dotnet build tests/Port.Bridge.Checks -c Release -p:RestoreLockedMode=true
dotnet run --project tests/Port.Bridge.Checks -c Release --no-build -- <desktopgl-prepared-directory>/payload
```

The integration check validates deterministic output on both platforms and rejects deliberately mismatched original assembly fingerprints, IL fingerprints and call sites. The CLR check uses the identical DesktopGL bridge bytes to resolve all 317 non-module game types, their member signatures and five localization satellites. The synthetic bridge checks exercise lifecycle ordering and callback threading, motion coalescing, unavailable services and the graphics adapters.
