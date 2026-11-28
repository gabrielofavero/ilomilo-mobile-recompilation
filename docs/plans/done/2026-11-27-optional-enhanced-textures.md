# Optional enhanced textures and audio from PC and Xbox 360

Build 19 introduced native-resolution rendering for enhanced installations. The current importer also reads Xbox wave banks, upgrades eight sound effects from either donor edition, and imports six additional Windows achievement icons.

## Player workflow

The original Windows Phone XAP supplies the game and its default assets. On iOS, put the complete XAP and any optional donors in **Files → On My iPhone → ilomilo**. The app recognizes the verified ilomilo Plus PC ZIP, Xbox 360 base package, and Xbox 360 Autumn Tale package by their file fingerprints. Donors can have any filename. PC supplies 41 textures, six songs, and eight effects. The Xbox base package supplies 33 textures, six songs, and eight effects. Autumn Tale supplies two textures and one additional song.

| Startup state | Result |
| --- | --- |
| First import with the XAP and any supported donors | Prepare the full XAP, automatically import all available mapped upgrades, then show the existing choice to keep or delete the XAP. |
| First import with only the XAP | Prepare the phone assets. The app can pick up donors on a later launch. |
| Existing install with a donor that offers missing upgrades | Show an iOS alert before the game starts. **Import** installs the offered textures and audio. **Not Now** starts the game with the assets already installed. A donor left in Documents can be offered again on the next launch. |
| Existing install with donors whose upgrades are already installed | Start normally. Equivalent textures from a different edition count as already installed. PC can still offer its achievement icons after Xbox textures are installed. |
| Both PC and Xbox copies offer an equivalent upgrade in the same scan | Use the PC copy. The shared texture XNB bytes are identical for either source. |
| A donor cannot be read or verified | Use any usable upgrades from other donors and keep the available phone or previously imported assets. |

The game can relaunch after the source files are removed. The donor files remain in Documents until the player removes them. Save data lives in its existing separate directory. [iOS staging workflow](../../runtime/ios-game.md)

## 1. Detect donors and prepare content

- [x] Discover packages on iOS at startup after finding or preparing a usable XAP payload. Read the verified PC ZIP and single-copy Xbox LIVE packages. Follow the Xbox file table and verified block chains to the mapped DDS files or the embedded Autumn Tale archive. The Xbox title update has no mapped textures. [Package detection](../../../src/Port.Prepare/EnhancedTextures.cs) · [Xbox package reader](../../../src/Port.Prepare/StfsTextureArchive.cs)
- [x] Import 30 larger diffuse maps for characters, cubes, props, and cutscenes, including seven 1024×1024 donors. Decode and resample the five matched donor skyboxes into 2048×1024 atlases aligned to the phone models' inset UVs. Keep the smaller phone mip levels. The donor weave and colors remain visible. Earlier imports recover the original faces from the cached BC1 blocks and rebuild the atlases at startup. Verify original, DDS, and generated XNB hashes. [Asset catalog](../../../config/enhanced-assets.json) · [Texture converter](../../../src/Port.Prepare/EnhancedTextureCatalog.cs) · [Local sky alignment](../../../out/ios-enhanced-textures/sky-alignment.log)
- [x] Prepare and persist six aligned PC songs as Apple Lossless in Application Support. Use the phone cues for edits without an aligned donor. Keep earlier PC music receipts readable. [Enhanced audio importer](../../../src/Port.Prepare/EnhancedAudio.cs) · [Local song comparison](../../../out/asset-review/phone-music-map.csv)
- [x] Stage accepted textures in the versioned overlay. Retain the four textures already imported by build 18. Verify fingerprints and use the normal game content paths. Log actual opens of enhanced textures and songs. [Content manager](../../../src/Port.Content/ExactContentManager.cs)
- [x] Render at the native viewport pixel resolution for all iOS installs, including XAP-only imports. Scale the original logical UI, clipping rectangles, and touch mapping together. [Presentation](../../../src/Port.Host/GamePresentation.cs)
- [x] Auto-import on the initial XAP preparation. On established installations, prompt with the count and source editions only if discovery found a valid missing upgrade. Keep the previous selection if publishing fails. [iOS startup](../../../src/Port.IosGame/Program.cs)
- [x] Import the six corresponding Xbox base songs and Autumn Attic from the Xbox wave banks. Import eight matching mono effects from either PC WAVs or Xbox wave banks, using PCM in the existing SoundEffect XNB paths. Commit audio per asset so a failed conversion can be retried independently. [Audio importer](../../../src/Port.Prepare/EnhancedAudio.cs) · [Xbox wave-bank reader](../../../src/Port.Prepare/XboxWaveBank.cs)
- [x] Import the six strongest Windows achievement icon matches at 128×128. Convert straight-alpha BC3 to premultiplied color for the phone’s sprite blend, and use the existing full-texture draw path that divides the destination rectangle by the input dimensions. [Asset catalog](../../../config/enhanced-assets.json) · [Local achievement comparison](../../../out/asset-review/phone-achievement-art.csv)

The inventory compares 227 phone texture XNBs against the local donor DDS files by path, dimensions, face layout, and image similarity. Build 19 uses 15 maps at 512×512, seven at 1024×1024, five 2048×1024 skies, and eight other larger textures. The other phone assets include same-resolution matches, unmatched artwork, and resources that require layout or shader changes. [Local candidate inventory](../../../out/asset-review/texture-candidates.csv)

## 2. Verify the first batch

- [x] Recheck real donors after expanding the catalog. Verify Windows and Xbox audio conversion, icon dimensions and premultiplication, donor priority, incremental Autumn Tale import, legacy PC receipts, recovery after a damaged track, and donor-free reload. [File-based validation](../../../out/enhanced-import-check/validation.log)
- [x] Exercise the shared importer with real XAP, PC, Xbox base, Autumn Tale, and title update inputs. Verify identical XNBs for equivalent donors, PC priority on the same scan, incremental import, no duplicate offers, persistent reload without donors, and fallback after a rejected donor, a corrupt overlay, or a failed write.
- [x] iPhone 17 Simulator passed the startup matrix for build 19. The test covered missing XAP and **Retry**, first import with both donor editions available, keep and delete XAP, phone-only launch, **Not Now**, later Xbox import, failed Autumn Tale publication, retry, PC songs after equivalent Xbox textures, retained and removed donors, and recovery from a damaged overlay. [XCTest result](../../../out/ios-enhanced-textures/ui.xcresult) · [Matrix log](../../../out/ios-enhanced-textures/matrix.log)
- [x] Capture and compare the phone and enhanced title and menu on iPhone 17 Simulator. The game loaded the upgraded characters, skyboxes, and six song references. The render surface went from 1159×533 to 2622×1206. [Phone title](../../../out/ios-enhanced-textures/cases/xap-only-title.png) · [Enhanced title](../../../out/ios-enhanced-textures/cases/pc-first-title.png) · [ALAC format check](../../../out/ios-enhanced-textures/music-formats.log)
- [x] Open **Meet Up** and compare phone-only, native resolution with phone skies, and native resolution with enhanced skies. The initial sky packing produced wedges at the edge of the scene. Reimport the revised 2:1 atlases and replay the same level to verify the wedges are gone. The real-donor conversion matrix passed again with the revised hashes. [Phone level](../../../out/ios-enhanced-textures/cases/phone-gameplay-5.png) · [Corrected enhanced level](../../../out/ios-enhanced-textures/cases/final-gameplay-5.png) · [Final XCTest replay](../../../out/ios-enhanced-textures/final-gameplay.xcresult)
- [x] Verify the build 25 sky resampling with the PC, Xbox base, and Autumn Tale donors. All five existing skies migrate without donor files and match fresh imports byte for byte. [Donor checks](../../../out/texture-compatibility/donor-check.log) · [Cache migration](../../../out/texture-compatibility/migration.log)

## Follow-ups

- [ ] Review remaining atlases, normal maps, and the other audio edits. The 360 tutorial textures are the same size as the phone textures and several illustrations differ. Other song candidates include alternate edits or individual layers of the phone mix. Keep the phone versions until a higher-quality replacement preserves the layout or cue.
- [ ] Expose the shared importer in DesktopGL preparation and in the Android host when it can import the XAP. Use each host's normal startup and file workflow.
- [ ] Add a way to restore the phone textures on an existing installation by removing the overlay while retaining progress.
- [ ] Add synthetic coverage for broken mip sizes, truncated members, invalid STFS chains, and duplicate or case-colliding paths.
- [ ] Compare full-level rendering on a physical iPhone. Inspect UV seams, colors, and distant mip behavior. Exercise level completion, force quit, and retained progress. Measure peak memory and load times. Apply the same content and performance checks as DesktopGL and Android support lands. [Existing content probe](../../runtime/ios-content-probe.md)
