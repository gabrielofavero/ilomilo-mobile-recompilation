# Plans

The [MonoGame mobile implementation plan](in-progress/2026-11-19-monogame-mobile-port.md) is in progress. Stage 0 established supported-input and static evidence. The Stage 1 DesktopGL and iPhone smoke runs passed, with Sideloadly used for iPhone installation. Stage 2 completed deterministic DesktopGL and iOS preparation. Stage 3 will implement the compatibility bridge and guarded patches. Android device work is deferred. The plan covers shared preparation tools, desktop development, mobile execution, packaging, and a future Quest 3 framework/OpenXR probe.

Use the same status folders as the sister project: `to-do/`, `in-progress/`, `done/`, and `cancelled/`. Move a plan into `in-progress/` when implementation begins. A build does not close a device execution gate.
