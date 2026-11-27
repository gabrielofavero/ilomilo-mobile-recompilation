# Compatibility and acceptance checks

Run `python -m unittest discover -s tests -v` for authored Stage 0 fixtures. Run `python tests/check_stage0.py` for the local-XAP acceptance checks: report repeatability, input preservation, receipt integrity, IL branch targets, complete template parsing, modified-input rejection, preservation of previous reports and Git ignore rules. See the [inspection guide](../docs/foundation/inspection.md).

Stage 2 adds authored ABI fixtures and local-XAP checks for both destinations. Use the [preparation guide](../docs/foundation/preparation.md) to run them. Add focused checks for guarded rewriting, content loading, storage, and lifecycle behavior as those features are implemented. Use synthetic fixtures for committed tests; checks that require the player's game use ignored local inputs.

Physical Android and iOS execution remains a separate acceptance requirement from automated builds.
