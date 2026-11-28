# Version and dependency pins

Store supported XAP and assembly fingerprints, exact dependency and toolchain versions, and platform packaging settings here. Keep this folder metadata-only. [supported-versions.json](supported-versions.json) contains the exact package, main assembly and satellite fingerprints and verified inventory expectations. The root SDK pin and project package locks are documented in the [smoke host guide](../docs/foundation/smoke-hosts.md).

The preparation profiles pin the DesktopGL and iOS MonoGame files, runtime profiles and bridge projects. The deferral policy has no entries for the current supported XAP. [Preparation targets](preparation-targets.json), [deferral policy](deferred-abi.json)
