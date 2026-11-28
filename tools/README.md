# Developer tools

Stage 0 provides [inspect_game.py](inspect_game.py) and the [metadata inspector](inspect_assembly/README.md): exact input verification, all-assembly metadata/IL, content readers, fully parsed templates, music formats and call-site evidence. Use the [inspection guide](../docs/foundation/inspection.md); all reports stay ignored. The metadata-name helper is adapted from Zombies with GPL-2.0 attribution.

Stage 2 provides [prepare_game.py](prepare_game.py) and [prepare-cli](prepare-cli/Program.cs) for verified extraction, deterministic rewriting and destination ABI validation. See the [preparation guide](../docs/foundation/preparation.md). Stage 5 adds [content-prepare](content-prepare/prepare.py) for private, receipt-backed staging and [content-probe](content-probe/content-probe.csproj) for DesktopGL diagnosis. [Content and audio workflow](../docs/runtime/ios-content-probe.md)

The Stage 6 `game-runner` launches the original entry point on DesktopGL from a private prepared content payload. [Original game workflow](../docs/runtime/ios-game.md)
