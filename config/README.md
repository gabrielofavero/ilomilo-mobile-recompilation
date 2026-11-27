# Version and dependency pins

Store supported XAP and assembly fingerprints, exact dependency and toolchain versions, and platform packaging settings here. Keep this folder metadata-only. [supported-versions.json](supported-versions.json) contains the exact package, main assembly and satellite fingerprints and verified inventory expectations. The root SDK pin and project package locks are documented in the [smoke host guide](../docs/foundation/smoke-hosts.md).

[preparation-targets.json](preparation-targets.json) pins the DesktopGL and iOS MonoGame files and runtime profiles. [deferred-abi.json](deferred-abi.json) ties each known Stage 3 diagnostic to the supported XAP and both targets.
