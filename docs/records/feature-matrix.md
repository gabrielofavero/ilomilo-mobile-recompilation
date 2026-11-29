# Feature matrix

This matrix records the 2026-11-21 Stage 0 static baseline. Content classifications come from IL and game data. The original Windows Phone booted, but ilomilo did not launch and its installed version was unverified. Subsequent iOS runs verified content loading, gameplay, and save retention. [iOS content results](../runtime/ios-content-probe.md#recorded-validation) · [iOS gameplay results](../runtime/ios-game.md#validation)

## Content candidates

The catalog is derived from complete custom-template parsing and original index/path helpers, not the number of custom-reader assets alone. `generated/inspection/ilomilo-wp-1.2.0.0/level-catalog.json` contains every file, original index, object counts, mechanic membership and `not-run` state. See [behavior evidence](behavior-evidence.md) for method anchors and [inspection](../foundation/inspection.md) to reproduce it.

| Group | Assets | Count | Data-based classification | Required later check |
| --- | --- | --- | --- | --- |
| Tutorials | tutorial/tut01–tut06 | 6 | Tutorial puzzle candidates, indices 0–5. | Instructions, movement, switching and tutorial completion. |
| First story | world1/01–10, world2/01–10, world3/01–10 | 30 | Story puzzle candidates, indices 6–35. | Each level, collectibles and transitions. |
| First finale | world3/11 | 1 | Train finale scene, index 36; TRAIN/TRAINSEAT objects. | Interactive extent, ending and return flow. |
| First bonuses | world4/01–03 | 3 | Bonus puzzle candidates, indices 37–39. | Unlock requirements, selection and completion. |
| Second story | world5/01–10, world6/01–10 | 20 | Story puzzle candidates, indices 40–59. | Each level, new mechanics and story progression. |
| Second finale | world6/11 | 1 | Train finale scene, index 60; TRAIN/TRAINSEAT objects. | Interactive extent and final progression. |
| Second bonuses | world7/01–02 | 2 | Bonus puzzle candidates, indices 61–62. | Unlock requirements and completion. |

This gives **61 puzzle candidates and two separately identified train scenes**. All 63 templates contain ILO/MILO spawns and cube geometry. Interaction and selection behavior for the train scenes still need execution evidence.

## Coverage and acceptance backlog

| Feature | Static evidence | Execution work remaining |
| --- | --- | --- |
| Character movement/switching/reunion | ILO/MILO spawns; input and simulation call sites. | Verify actions and completion in every candidate. |
| Cubes, carpets, portable/chain/hole objects | CUBE, CARPET, P_CUBE, P_CHAIN, P_HOLE object families. | Exercise each mechanic on both mobile targets. |
| Bounce/switch/plunger/thief/muncher behavior | A_BOUNCE, A_SWITCH, A_PLUNGER, A_THIEF, MUNCHER and EDIBLE objects. | Validate animation, interactions, cameras and puzzle outcomes. |
| Collectibles and unlocks | PICKUP, KID, EGG, TEASER families; level-selection/profile branches. | Confirm quantities, persistence, bonus gates and intended meaning of each family. |
| Tutorial/info/scripted cameras | A_INFO, CAMERAPOSITION, CAMERALOOKAT and camera-script fields. | Verify instructions, camera transitions and accessible UI. |
| Train/finale presentation | TRAIN/TRAINSEAT in two templates; animation/audio assets. | Observe interaction, cutscenes, ending and return flow. |
| Menus, story pages, loading/results, credits | UI assets and SpriteBatch/text paths, localized text sidecars. | Inventory reachable screens and compare actual transitions. |
| Music and sound | 12 Song XNBs plus 12 WMA streams; 60 SoundEffect XNBs. | Load/decode/play every item, looping, pause/resume and interruption tests. |
| Models/materials/animation/font/cubemap | 134 Model, 226 Texture2D, one SpriteFont, one TextureCube; animation sidecars and skinning code. | Per-asset loading, skinning/material accuracy, font coverage and memory. |
| Localization | Default-language data plus five satellites (de-DE, es-ES, fr-FR, it-IT, sv-SE); six language modes in engine code. | Verify resource fallback, text/font coverage and all reachable localized flows. |
| Progress and preferences | Binary profile, isolated storage, lifecycle application state. | Save schema, migration, corruption/interruption, restart/update and reimport retention. |
| Achievements/leaderboards/trial/platform tasks | Gamer-service/Guide/phone-task calls and supplied wrapper behavior. | Map reachability and define supported offline behavior without assuming service success. |
| Touch/sensors/controllers | TouchPanel/gesture, accelerometer, keyboard and gamepad calls. | Actual bindings, safe areas, scaling, cancellation and lifecycle recovery. |
| Frame pacing and stereo seams | Fixed-step request, draw-time writes, multiple camera producers/effect consumers, UI and target switching. | Preserve simulation cadence; prove offscreen rendering before any stereo adaptation. |

For subsequent runs, record platform/build identity, device or emulator, reference provenance, exact case, expected/actual result and trace location. Keep proprietary captures and traces private. The iOS closeout records the scope of the maintainer's acceptance and the remaining per-level coverage. [iOS Stage 8](../plans/finished/2026-11-19-ios-port.md#stage-8-validate-the-complete-game-and-performance-on-ios)
