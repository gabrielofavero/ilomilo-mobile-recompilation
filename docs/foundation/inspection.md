# Stage 0 inspection

The inspector accepts only the exact XAP listed in [supported-versions.json](../../config/supported-versions.json). It reads the archive and managed PE metadata without extracting assemblies or executing game code. It neither prepares a runnable payload nor validates compatibility with MonoGame. Input bytes and modification time remain unchanged.

## Run

Requirements: Python 3.12 or later and a .NET 10 SDK/runtime with its reference pack installed. Validation used Python 3.12.1 and SDK 10.0.302/runtime 10.0.10 on Windows. No third-party Python or NuGet packages are needed; the metadata project's NuGet configuration disables feeds. Mobile toolchain selection remains Stage 1 work.

```powershell
. ./dev.ps1
inspect-game
inspect-game -XapPath 'path/to/ilomilo v1.2.0.0.xap'
```

The cross-platform equivalent is `python tools/inspect_game.py --xap 'path/to/input.xap'`. The default is `game/ilomilo v1.2.0.0.xap`, resolved from the workspace, independent of the invoking directory. The [Stage 1 hosts](smoke-hosts.md) run an authored scene. The original-game build command remains planned.

The front end verifies the complete package SHA-256 before building the authored inspector or creating reports, validates raw archive paths and case collisions, checks expansion totals and all three main assembly hashes, and reads ZIP entries with CRC verification. The metadata tool rechecks the bytes it reads against the verified fingerprint. A changed or unsupported input exits unsuccessfully with its actual hash. Content totals must match the catalog before reports are published. Report publication stages a complete directory and retains the prior report on ordinary failures; interrupted publication leaves a `.previous-*` directory for explicit review. Use the [Stage 2 preparation workflow](preparation.md) to create a private payload.

## Private reports

All reports are written beneath ignored `generated/inspection/ilomilo-wp-1.2.0.0/`. Do not copy reports or original strings/IL into tracked documentation. Public records contain authored conclusions, counts and method/token anchors only.

| Report | Contents |
| --- | --- |
| `summary.json` | Verified identity, package totals, manifest entry point, assembly identities, cultures, reader totals, extensions and inspector source hashes. |
| `assets.json` | Every file, including the empty file; path, size, SHA-256, and XNB headers, complete reader tables, actual serialized root-reader index and payload offsets. |
| `metadata.json` | All eight DLLs: identities/scopes, references, types, inheritance/interfaces, field constants, raw and decoded member signatures, resource metadata/hashes, method bodies, static constructors, IL offsets/tokens/operands, locals and exception regions. |
| `callsites.json` | Candidate lifecycle, input, save, service, audio, simulation, camera, culling, UI, presentation and reflection calls; matrix field reads/writes; direct draw writes; static draw/update call closures. |
| `levels.json` | All 63 custom payloads parsed to EOF using the IL-established layout; objects, character spawns, camera scripts, transforms, animation references and object-type totals. |
| `level-catalog.json` | Per-file original level index, tutorial/story/bonus/finale classification, mechanics-to-file mapping, and explicit untested execution state. |
| `music.json` | All 12 WMA files: ASF stream properties, codec tags, channels, sample rates, bitrate and declared duration. No decoding or playback is attempted. |
| `receipt.json` | Input identity and hashes of all other reports. No timestamps, absolute local paths or nondeterministic run identifiers. |

Candidate call categories overlap and can contain false positives. The complete IL is authoritative for reviewing an individual site. Closures follow named local `call`/`callvirt` targets; overrides, delegates, reflection, indirect calls and generic instantiations need further analysis. Metadata names and raw signatures are evidence, not a destination ABI compatibility result. Embedded resources are inventoried by manifest name, size and hash without deserializing resource objects.

The level parser is authored from the field-read order of `IloMilo.LevelDataReader.Read` (`IloMilo.dll`, `0x0600088c`), guarded by the supported package and assembly hashes. It requires version 1 and complete consumption of each payload. The catalog combines actual object data with the original index/path resolver (`0x06000200`) and count/mapping helpers. A candidate puzzle is not a claim of observed playability or menu accessibility.

## Validate

```powershell
python -m unittest discover -s tests -v
python tests/check_stage0.py
```

The first command uses only authored fixtures. The second needs the supported local XAP and Git: it reruns inspection twice, compares every report byte, checks receipt hashes and IL branch boundaries, confirms level parsing and unchanged input, rejects a modified copy before building, and checks preservation of previous reports. It audits the actual ignore rules in a temporary repository under ignored `out/`; it does not initialize or commit this workspace. The fixture also confirms authored files remain eligible for tracking.

The inspector includes one self-contained GPL-2.0 metadata-name helper adapted from Zombies, attributed in [the tool README](../../tools/inspect_assembly/README.md). It uses no sister-project binaries or runtime/build dependencies.
