# Stage 2 ABI checks

The preparation command resolves the rewritten game and satellite metadata against the target MonoGame 3.8.6.1 assembly and pinned managed runtime files. DesktopGL uses .NET 10.0.10. iOS uses the iOS ARM64 Mono runtime and iOS 26 workload assembly. See the [target pins](../../config/preparation-targets.json).

`Port.Analysis` opens PE metadata through Mono.Cecil and System.Reflection.Metadata. It resolves assembly scopes and type forwarders, checks scoped method and field signatures, generic arity and instances, CLI signature class/value tags, inheritance, virtual slots, and event accessor methods. For imported framework signatures the resolver permits a signed .NET 8+ runtime dependency to bind to an installed version with matching name, culture, and signing token. Inspection uses a resolver limited to the assembly set supplied for that target. The signature table traversal is adapted from the sister project's GPL-2.0 ABI audit. Mono.Cecil has a separate [license notice](../../installer/notices/Mono.Cecil-NOTICE.txt).

The supported XAP currently produces the same Stage 3 backlog for DesktopGL and iOS.

| Diagnostic | Count per target |
| --- | ---: |
| Missing legacy assembly identities | 5 |
| Missing types under their legacy scopes | 29 |
| Member references whose declaring types are missing | 59 |
| MonoGame methods with different or absent signatures | 3 |

The pending Windows Phone and gamer-service APIs include accelerometer, lifecycle and task dependencies. The three MonoGame differences are two `SpriteBatch.Begin` signatures and the by-reference `Matrix.Transform` signature. The report records each requirement and explanation. The [deferral policy](../../config/deferred-abi.json) pins the full diagnostic by digest for this XAP and these targets. A new diagnostic or a deferral that no longer matches fails the ABI gate. Current output status is `deferred`. The original game remains pending Stage 3 adaptation and Stage 4 execution validation.

`abi.json` also inventories 58 static constructors, reflection, content and resource-manager activation candidates, type tokens, and entitlement and isolated-storage call sites. It resolves 37 distinct XNB reader or generic-argument type bindings from the reader tables. Dynamic activation, storage semantics, entitlement behavior, content decoding, and execution require later validation.
