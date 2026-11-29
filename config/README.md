# Version and dependency pins

Store supported XAP and assembly fingerprints, exact dependency and toolchain versions, and platform packaging settings here. Keep this folder metadata-only. [supported-versions.json](supported-versions.json) contains the exact package, main assembly and satellite fingerprints and verified inventory expectations. The root SDK pin and project package locks are documented in the [smoke host guide](../docs/foundation/smoke-hosts.md).

The preparation profiles pin the DesktopGL, iOS, and Android MonoGame files, runtime profiles, and bridge projects. Android x64 and ARM64 use separate profiles because their managed runtime packs have different binary hashes. The deferral policy has no entries for the current supported XAP. [Preparation targets](preparation-targets.json), [deferral policy](deferred-abi.json)
