# iOS imported IL probe

The development probe builds a content-free iOS app against the pinned MonoGame and iOS bridge. It enables the .NET Mono interpreter and retains the managed framework surface for reflection. Build 3 accepts `Documents/Import.xap`, verifies the archive and assembly hashes, and uses the same guarded rewriter and ABI validator as Mac preparation against the app's bundled framework and runtime. It publishes the three game assemblies, five localization satellites and receipt together in Application Support. On later launches it verifies the stored hashes and loads the persisted assemblies. The probe covers assembly execution and level reader activation. Content preparation and XNB deserialization are Stage 5 work. [Microsoft Mono interpreter documentation](https://learn.microsoft.com/en-us/dotnet/maui/macios/interpreter?view=net-maui-10.0)

## Build and run

Use .NET SDK 10.0.302, iOS workload 26.0.11017 and Xcode 26.0.1, as for the smoke host. Build the fixture separately from the app.

```sh
export DEVELOPER_DIR=/Applications/Xcode_26.0.1.app/Contents/Developer
dotnet build tests/Port.IlFixture -c Release -p:RestoreLockedMode=true
dotnet build tests/Port.IosPayloadProbe -c Release -p:PayloadProbeSimulator=true -p:RestoreLockedMode=true
```

The app bundle is under `tests/Port.IosPayloadProbe/bin/Release/net10.0-ios26.0/iossimulator-arm64/`. Install it on a booted Apple silicon simulator. The probe and smoke host share the official iOS bundle identifier `org.ilomilo.recompilation.smoke`, defined in `Directory.Build.props`.

```sh
xcrun simctl install booted tests/Port.IosPayloadProbe/bin/Release/net10.0-ios26.0/iossimulator-arm64/Port.IosPayloadProbe.app
probe_data=$(xcrun simctl get_app_container booted org.ilomilo.recompilation.smoke data)
cp 'game/ilomilo v1.2.0.0.xap' "$probe_data/Documents/Import.xap"
cp tests/Port.IlFixture/bin/Release/net10.0/Port.IlFixture.dll "$probe_data/Documents/"
xcrun simctl launch booted org.ilomilo.recompilation.smoke
```

Read `Documents/payload-probe.json` after the check completes. The first launch with the XAP reports `GameSource` as `xap-import`. It records the original XAP fingerprint, applied patch count and eight output hashes. Force quit, move the staged XAP out of Documents and launch again. Expect a new `Launch` identifier, `GameSource` of `persisted-xap` and the same hashes. For the earlier Mac-prepared path, place the three prepared game DLLs and five culture subdirectories under `Documents/CompatibilityPayload/` in a container without an XAP or persisted import.

## Physical device gate

```sh
dotnet build tests/Port.IosPayloadProbe -c Release -p:RestoreLockedMode=true \
  -p:EnableCodeSigning=false -p:BuildIpa=true
```

The unsigned IPA is at `out/builds/ios/Port.IosPayloadProbe.ipa`. Sign it with the same team and final bundle identifier as the installed smoke app so it can replace that app. Build 3 uses Mono interpreter startup and bundles Mono.Cecil, the preparation code, MonoGame, the iOS bridge, and the catalog and patch specification. Its verified unsigned IPA had SHA-256 `3e5c5bd213449c11ea9d6468caf318ef76976aea866e5108cd36873cf403e5db`. [iPhone smoke installation](../foundation/smoke-hosts.md#ios-arm64)

Use the installed bundle identifier reported by Xcode. Sideloadly can append a signing suffix.

```sh
xcrun devicectl device copy to --device "$probe_device" --domain-type appDataContainer \
  --domain-identifier "$probe_bundle" --source 'game/ilomilo v1.2.0.0.xap' \
  --destination Documents/Import.xap
```

Optionally stage `Port.IlFixture.dll` at `Documents/Port.IlFixture.dll`. Open the probe and retrieve `Documents/payload-probe.json` with `xcrun devicectl device copy from`. For the reboot check, restart the iPhone, unlock it and open the probe from the Home Screen. Retrieve the new report and check for `persisted-xap`, a fresh launch identifier and the same eight hashes.

The arm64 iPhone 17 simulator on iOS 27.2 ran the imported value-type fixture through a reflected generic list and activated `IloMilo.LevelDataReader` with `SkinnedModel.LevelTemplate` through MonoGame. It resolved 317 game types and all five satellites. The device IPA uses Mono interpreter startup and contains the bridge and MonoGame. The build 2 IPA SHA-256 is `22674fc648d953f6e33f0723e59c6befc65ba329acb1d34075e4693d39ce2a0c`.

Build 2 passed both checks on a physical iPhone 16 Pro running iOS 27.2.1 and .NET 10.0.10. Xcode's `devicectl device copy to` staged the fixture and game assemblies in the app's data container. A fresh launch executed the fixture through a reflected generic list, resolved 317 game types and all five satellites, and activated the original level reader. The report identifies `ios-arm64` and `IsDynamicCodeCompiled=false`. The verified fixture and game hashes match the inputs used on the Simulator. The device reports are under ignored `out/payload-probe/`.

Build 3 rejected an unsupported XAP on the arm64 iPhone 17 Simulator. It then imported the verified local XAP, applied 16 guarded replacements, passed ABI validation and resolved 317 game types and all five satellites. All eight output hashes match Mac iOS preparation. The next launch, after the source XAP was removed and with no staged Mac payload, ran from the persisted import and produced the same results. The three reports are under `out/payload-probe/simulator-xap-*.json`.

The physical iPhone 16 Pro upgraded to build 3 through Sideloadly and reran both checks using the fixture and Mac-prepared assemblies carried forward from build 2. The iOS 27.2.1 report records `GameSource=mac-prepared`, fixture result 42 and 317 game types. The report is under `out/payload-probe/iphone-build3-initial.json`.

After staging the supported XAP, a fresh physical launch reported `GameSource=xap-import`, 16 guarded patches and all 317 game types. The fixture returned 42 and the original level reader activated. All eight output hashes match both the Simulator and Mac outputs. After reboot, the user opened the probe from the Home Screen. The new report shows `GameSource=persisted-xap`, matching hashes, both checks passed and `IsDynamicCodeCompiled=false`. This closes the Stage 4 physical gate for the content-free interpreter host with local XAP import. The reports are under `out/payload-probe/iphone-build3-import.json` and `out/payload-probe/iphone-build3-reboot.json`.
