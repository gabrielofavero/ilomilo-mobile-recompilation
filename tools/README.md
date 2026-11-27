# Developer tools

Stage 0 provides [inspect_game.py](inspect_game.py) and the [metadata inspector](inspect_assembly/README.md): exact input verification, all-assembly metadata/IL, content readers, fully parsed templates, music formats and call-site evidence. Use the [inspection guide](../docs/foundation/inspection.md); all reports stay ignored. The metadata-name helper is adapted from Zombies with GPL-2.0 attribution.

Stage 2 provides [prepare_game.py](prepare_game.py) and [prepare-cli](prepare-cli/Program.cs) for verified extraction, deterministic rewriting and destination ABI validation. See the [preparation guide](../docs/foundation/preparation.md). Future tools cover content probes and mobile bundle preparation. Reuse suitable sister-project code after removing Zombies and FNA assumptions and retaining attribution/notices.

Audio conversion must match ilomilo's actual files and MonoGame's selected playback path. The sister project's QOA output is not an assumed compatible format.
