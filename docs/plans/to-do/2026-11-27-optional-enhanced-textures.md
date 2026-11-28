# Optional enhanced textures from PC and Xbox 360

Status: to do

## Player workflow

The supported Windows Phone XAP supplies the game and its default textures. Players can optionally supply an ilomilo Plus PC ZIP, the Xbox 360 base package, or both. The Xbox 360 Autumn Tale package can supply additional matches independently. Supplying a donor enables the approved upgrades it contains. Preparing again with only the XAP restores the original phone textures.

| Inputs | Result |
| --- | --- |
| Phone XAP | Prepare the standard phone payload, including the existing target-specific compatibility conversions. |
| Phone XAP and PC ZIP or Xbox 360 package | Apply each approved higher-resolution texture available from that donor. Unmatched paths use their phone textures. |
| Phone XAP and both donors | Select the best approved candidate for each texture. Prefer PC when the candidates are equivalent. |
| Phone XAP and a missing, unsupported, or invalid optional donor | Report the affected donor and use any other valid donor. Use the phone texture for every unresolved path. |

## 1. Add optional inputs to content preparation

- [ ] Add explicit `--pc-package PATH` and repeatable `--xbox-package PATH` options to the existing content preparation command. A future importer can expose the same choices as optional file inputs. For the current iOS workflow, select donors on the computer that produces the private payload. [Content preparation tool](../../../tools/content-prepare/prepare.py) · [iOS staging workflow](../../runtime/ios-game.md)
- [ ] Read the PC ZIP directly. Read the Xbox base and Autumn Tale STFS file tables and the ZIP-format `.par` archives needed by the mapping. Identify the inputs by package metadata and verified content. The supplied title update contains only an executable patch. Read the mapped asset entries within bounded archive limits and reject ambiguous paths, invalid block chains and integrity failures.
- [ ] Create a versioned texture mapping for the supported XAP. Each row should name the exact phone XNB path and its expected format and dimensions, eligible donor package and member paths, expected donor hash and texture metadata, and candidate priority when the artwork differs. Derive rows from the local asset review and validate them against the phone materials and mesh UVs. The mapping and tests can be tracked. Store donor files and derived texture data in ignored local directories. [Local texture shortlist](../../../out/asset-review/texture-swap-shortlist.csv) · [Local PC and Xbox DDS comparison](../../../out/asset-review/desktop-console-textures.csv)

## 2. Convert and select textures

- [ ] Start with Ilo, Milo, and the tree. Each phone diffuse texture is 256×256 and each verified donor uses the same 512×512 BC1 data in both editions. Add the other shortlisted diffuse maps in batches after checking their scenes. Include at least one 1024×1024 prop and the Autumn Tale cube in the expansion. The DesktopGL loader probe already loaded and rendered synthetic BC1 textures with the larger mip counts. [Local loader probe log](../../../out/asset-review/loader-probe-render.log)
- [ ] Validate that a candidate is an approved 2D texture, has a larger base mip with the expected aspect ratio, and satisfies the target's format and mip limits. For compatible linear BC1 DDS files, keep the compressed blocks and write a Texture2D XNB with the donor dimensions and one length-prefixed block payload per mip. Read the result back before replacing the staged phone XNB at its exact path. Treat other formats or layouts as separate conversion work.
- [ ] Evaluate candidates per asset. Skip entries that fail validation and try the next approved donor before keeping the phone XNB. When donors differ, prefer the entry ranked for that asset after artwork and device validation. Choose PC for equivalent entries regardless of input order and record the final source.
- [ ] Keep UI, sprite sheets, prop atlases, skyboxes, and normal maps on the phone path for the first release. Each needs its own validation of pixel rectangles, UV regions, face orientation, or shader behavior. Meshes, animations, levels, and audio can be evaluated as separate enhancements.

## 3. Publish and restore payloads

- [ ] Apply the selected XNBs inside the content preparer's temporary staging directory. Publish a complete version through the existing receipt and atomic export workflow. The game reads the selected textures through the normal content paths. It can relaunch from the persisted payload after the donor files are removed. [Content manager](../../../src/Port.Content/ExactContentManager.cs) · [iOS persisted payload](../../../src/Port.IosGame/StagedGame.cs)
- [ ] Include the donor package fingerprints, mapping and converter identities, and target in the enhanced preparation key. Record the original XNB hash, selected package and member, donor and output hashes, dimensions, format, mip count, and reason for any fallback. Summarize upgrades by donor and report skipped inputs in the tool output. Keep the previous prepared version available if staging or publication fails.
- [ ] Verify the enhanced payload against the iOS import limits, including the current 64 MiB uncompressed limit. Replace `private/ios/stage6/GamePayload.zip` at its fixed path for both enhanced and phone-only exports. Use the existing DesktopGL payload workflow. Restoring the phone edition means preparing without donor options and staging that payload. The profile and in-level save are stored independently of the selected payload. [Local build paths](../../../AGENTS.md) · [Runtime staging and saves](../../runtime/ios-game.md)

## 4. Verify the first release

- [ ] Extend the existing content preparation tests with synthetic DDS, ZIP, and STFS fixtures. Cover mip sizes and ordering, invalid or truncated members, duplicate and case-colliding paths, deterministic selection, repeat preparation, and recovery after a failed publication. [Content preparation tests](../../../tests/test_content_preparation.py)
- [ ] Run the real input matrix with XAP only, PC only as a donor, Xbox base only as a donor, both, and Xbox base plus Autumn Tale. Also test a rejected donor alongside a valid donor. Compare each result against the prepared phone baseline for the same target. Every difference must be an approved texture substitution recorded in the receipt. Equivalent PC and Xbox selections must produce identical XNB bytes.
- [ ] Load the full payload on DesktopGL, iOS Simulator, and a physical iPhone. Capture the same character and level views with the phone and enhanced textures. Inspect UV seams, colors, alpha where present, and distant mip behavior. Exercise level completion and app relaunch. Compare peak memory and load times against the phone baseline before expanding the approved list. Apply the same content and performance checks when the Android game host is ready. [Existing content probe](../../runtime/ios-content-probe.md)
- [ ] Re-stage the phone-only payload on a device that has run the enhanced version. Verify original texture hashes, successful startup without either donor, and continued progress from the same save.
