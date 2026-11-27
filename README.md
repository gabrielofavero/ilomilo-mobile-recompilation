# ilomilo mobile recompilation

A MonoGame port of the Windows Phone version of ilomilo for Android and iOS, with architecture and an early framework probe for future standalone Meta Quest 3 VR. A desktop host will support development and compatibility checks. MonoGame remains the provisional baseline while KNI and OpenXR integration are evaluated; a complete Quest port is later work.

The project follows the folder structure and local XAP preparation approach used by the sister Z0MB1ES recompilation project. The player's compiled game assemblies and assets remain local; authored compatibility code adapts them to MonoGame.

Start with the [in-progress implementation plan](docs/plans/in-progress/2026-11-19-monogame-mobile-port.md) and [documentation index](docs/README.md). Stage 0 provides verified read-only inspection, private metadata/content/IL inventories, and behavior/feature evidence. Stage 1 adds [authored smoke hosts](docs/foundation/smoke-hosts.md) for DesktopGL, Android, and iOS. The iPhone smoke test passed after Sideloadly installation. Android device testing is deferred. Stage 2 adds [local preparation](docs/foundation/preparation.md) and ABI validation for DesktopGL and iOS.

To inspect your supported local XAP, run `. ./dev.ps1` and then `inspect-game` (optionally `-XapPath <path>`). Requirements and validation commands are in the [inspection guide](docs/foundation/inspection.md). All original and derived game material stays ignored.

Authored port code will use the GNU General Public License, version 2, matching the sister project. See [LICENSE](LICENSE). The original game and third-party dependencies retain their own licenses and notices.
