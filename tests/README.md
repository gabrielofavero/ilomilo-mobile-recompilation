# Compatibility and acceptance checks

Run `python -m unittest discover -s tests -v` for authored Stage 0 fixtures. Run `python tests/check_stage0.py` for the local-XAP acceptance checks: report repeatability, input preservation, receipt integrity, IL branch targets, complete template parsing, modified-input rejection, preservation of previous reports and Git ignore rules. See the [inspection guide](../docs/foundation/inspection.md).

The authored ABI fixtures and local-XAP integration check cover both destinations. `Port.Bridge.Checks` tests lifecycle, motion, offline services, the graphics adapters and DesktopGL CLR type loading. `Port.IlFixture` is built separately and activated by `Port.IosPayloadProbe`. Checks that require the player's game use ignored local inputs. [Preparation guide](../docs/foundation/preparation.md), [bridge checks](../docs/compatibility/stage3-bridge.md#checks), [iOS imported IL probe](../docs/runtime/ios-payload-probe.md)

Stage 5 fixtures cover BC1 cubemap face and mip decoding and Song reference rewriting. The DesktopGL and iOS content probes exercise the verified XAP locally. [Content and audio checks](../docs/runtime/ios-content-probe.md)

Physical Android and iOS execution remains a separate acceptance requirement from automated builds.
