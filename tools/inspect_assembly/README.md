# Metadata-only assembly inspector

Invoked by `inspect-game`; reads all DLL ZIP entries using .NET's `PEReader` and `MetadataReader`. It does not load or execute inspected assemblies. The JSON includes assembly identities, references, types/inheritance/interfaces, field constants, exact member signatures, manifest resource hashes, method signatures, IL offsets/operands/tokens, local signatures and exception regions. This is evidence collection, not destination ABI validation.

`MetadataNames.cs` is adapted from the sister Z0MB1ES recompilation project's `src/Port.Analysis/MetadataNames.cs` under GPL version 2. The copied helper is self-contained; building does not require that checkout. Other inspector code is authored for this port. No external NuGet packages are required. The tool targets .NET 10; the mobile runtime and SDK pins are selected in Stage 1.

Run the verified front end described in [the inspection guide](../../docs/foundation/inspection.md). The low-level executable takes the verified fingerprint from its caller, rechecks the bytes it parses, and restricts its output to `generated/inspection/` beneath the working directory. Always invoke it through the front end so the supported-version catalog is enforced.
