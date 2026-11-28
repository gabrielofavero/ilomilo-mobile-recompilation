# Local preparation

Use Python 3.12 or later and the pinned .NET 10.0.302 SDK on PATH. Restore the corresponding smoke project to populate the locked MonoGame package. iOS preparation uses the installed .NET iOS workload and ARM64 runtime packs documented in the [smoke host guide](smoke-hosts.md).

```sh
dotnet restore src/Port.Smoke -p:RestoreLockedMode=true
dotnet restore src/Port.IosGame -p:RestoreLockedMode=true
python tools/prepare_game.py --platform desktopgl
python tools/prepare_game.py --platform ios --xap 'game/ilomilo v1.2.0.0.xap'
```

```powershell
. ./dev.ps1
prepare-game -Platform desktopgl
prepare-game -Platform ios -XapPath 'game/ilomilo v1.2.0.0.xap'
```

The default input resolves from the workspace. The command prints the prepared directory and ABI status. Add `--fresh` or `-Fresh` to rewrite from the verified snapshot and compare every output with an existing version.

## Private versions

The shared archive verifier checks the exact XAP fingerprint, path spelling, entry types, expansion totals, and the SHA-256 fingerprints of all eight assemblies. It detects case and Unicode collisions at each path segment. Extraction checks each file's length and CRC and publishes the snapshot to `private/original-xap/<xap-sha256>/`. The tool reads and verifies existing snapshots by receipt.

Each prepared version lives at `private/prepared/<platform>/<input-key>/` and contains `payload/`, `abi.json`, and `receipt.json`. The key covers the XAP, target, MonoGame DLL, managed runtime files, SDK, dependency locks, source files, compiled platform bridge and patch specification. Receipts record hashes of all files and link to the original receipt. The tool verifies identical retries against the receipt and publishes new versions by renaming a complete staging directory. A failed ABI check writes its report to `generated/abi/<platform>/` and leaves published versions available.

The rewrite preserves the three game assembly identities and five satellite cultures, verifies the embedded resources byte for byte and applies the guarded call replacements recorded in `abi.json`. The payload includes the target's `Port.Bridge.dll`. Preparation updates qualified XNB reader and generic argument identities in the reader table. The XNB payload, indexes, reader versions, platform header tag and other assets are preserved. [ABI contract](../compatibility/stage2-abi.md), [compatibility bridge](../compatibility/stage3-bridge.md)

## Verification

```sh
python -m unittest discover -s tests -v
dotnet build tests/Port.Analysis.Checks -c Release -p:RestoreLockedMode=true
dotnet run --project tests/Port.Analysis.Checks -c Release --no-build
python tests/check_stage2.py
```

The integration check uses the supported local XAP. It forces two complete builds per target, verifies receipts and XNB payload bytes, and confirms a changed input and an injected unknown ABI diagnostic leave earlier versions intact. The authored fixtures exercise archive rejection, a retry collision, strict deferral matching, generic method instantiation, nested and scoped types, virtual slots, and enum signature kinds.
