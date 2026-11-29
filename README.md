# Outpost Zero

A Last War-style squad runner. Steer Rook's squad up the road, shoot the numbered gates until they turn blue, grab weapon crates, and take down the boss.

**Play the browser prototype:** [https://orazr.github.io/runner-game-/](https://orazr.github.io/runner-game-/)

Drag left or right to steer. The shield button is Rook's Shield Wall. Tap **Play** to start (that also turns sound on). Add `?demo` for an auto-steer attract mode.

![Outpost Zero title screen](screenshots/01-title.png)

## Project status & workflow (checkpoint: Nov 29, 2026, post round 6)

### Overview
- Outpost Zero (also "Outpost Zero: Squad Rush") is a Last War-style 3D squad runner for iOS and Android, built in Unity 2022.3.62f1 on the Built-in Render Pipeline (not URP - Packages/manifest.json has no render-pipelines package; materials are Standard/Unlit/additive shaders via Prims).
- Steer Rook's squad up the road, shoot numbered gates, fight zombie packs, pick up gift-box weapon crates and barrels, and fight an end-of-level boss.
- Heroes: Rook is the starting hero. Scout and Heavy remain planned locked unlocks.
- Weapons: rifle, shotgun, flamethrower.
- Art pipeline: Meshy image-to-3D (or Meshy GLB) models, cleaned up and decimated in Blender, animated with Mixamo-style rigs.

### Current state (PR #34 / feature/round6, merged into main at 0637ce8, 2026-11-29)
- Modeled and in-game: Rook, the three weapons, the squad soldiers, zombies and the boss.
- Shot-open barrels no longer grant recruits or show a green +N label; they still deal a 4.5 m blast that kills nearby zombies. Walking into a standing barrel is still a mild squad penalty that does not stop the run.
- The Meshy gift box (weapon crate) lost its blown-out whole-model emissive pulse in favor of a readable additive gold/white star-sparkle ring at gameplay distance.
- The boss's slams and lunges now reliably land damage on the squad, and its authored HP was raised (~1.77x) to stay challenging at that lower per-hit cost.
- The last pre-boss charging zombie horde now spawns already running at full size and speed, rather than idling small and then suddenly snapping to full speed near the squad.

### To do
- Models for Scout and Heavy (still locked/unimplemented heroes).
- Scene environment upgrade (ruined building, wrecked car, watchtower, billboard, crashed helicopter; dusk lighting; cracked road; sandbags and fires) is planned but not started, pending Or's approval. Planned integration point is a new `RoadsideProps.cs` placing the five Meshy props.
- Last War study ideas, future and not started: boss danger zones, stronger Last-War-style damage-number presentation (basic `-N` popups already exist), shorter levels, and a new camera.

### Round history (merged)
- [PR #32](https://github.com/OrAzr/runner-game-/pull/32) "Upright barrels, tighter squad, original audio, level start/win lines" (merged 2026-11-29): Y-up barrels at ~1.9 m, a tighter squad formation, 25 original audio clips with a pooled AudioManager, and a mission-start banner plus victory lines.
- [PR #33](https://github.com/OrAzr/runner-game-/pull/33) "Barrel explosions, speed setting, Meshy gift box, tougher boss" (merged 2026-11-29): upright barrel lids, 4.5 m barrel explosions with a proper fireball, ~22% faster run speed plus a Settings speed slider, the Meshy gift box stood up and yawed to face the squad, and the first ComputeHp/slam-cadence/enrage pass on the boss.
- [PR #34](https://github.com/OrAzr/runner-game-/pull/34) "Round 6: barrel blast only, gift box sparkles, harder boss, last horde fix" (merged 2026-11-29, merge commit `0637ce8`): removed the barrel recruit reward (blast kept), replaced the gift box's blown-out emissive pulse with a readable sparkle ring, made boss slams/lunges actually land and raised authored boss HP (~1.77x) to compensate, and fixed the last pre-boss horde spawning small/slow and then snapping to full speed.

### Known caveats
- Headless Linux QA runs in software GL (Mesa llvmpipe), typically ~8-10 fps - not representative of an iPhone.
- Recent lean QA only ran at 1170x2532; 1080x1920 was not run.
- Haptics are iOS-only and still untested on a physical device (the typecheck project never defines `UNITY_IOS`, so only the no-op path compiles).
- Rook's Shield Wall (`Rook.ShieldActive`) blocks all `SquadController.Lose` calls, including boss slam damage.
- Guns are mounted at the chest with an explicit aim basis (`WeaponMount` + `ArmIk`); they are never parented to a hand bone.

### Concept art
![Heroes lineup concept](docs/concept-art/heroes-lineup-concept.jpg)

- [Gameplay concept: squad running up the road toward numbered gates](docs/concept-art/gameplay-concept-1.jpg)
- [Gameplay concept: gates and squad, alternate view](docs/concept-art/gameplay-concept-2.jpg)
- [Base screen concept (hub with Quests, Base, Survivors buttons)](docs/concept-art/base-concept.jpg)
- [Hero lineup concept (Heavy, Scout and other squad archetypes)](docs/concept-art/heroes-lineup-concept.jpg)
- [Weapons concept sheet](docs/concept-art/weapons-sheet-concept.jpg)
- [Rook concept sheet with rifle, shotgun and flamethrower](docs/concept-art/rook-concept-sheet-with-weapons.jpg)
- [Rook concept, dark background](docs/concept-art/rook-concept-dark.png)
- [Rook concept, light background](docs/concept-art/rook-concept-light.png)
- [Rook concept, front and side](docs/concept-art/rook-concept-front-and-side.png)
- [Rook turnaround sheet (front, side, back, head, action pose)](docs/concept-art/rook-turnaround-sheet.png)
- [Rook and weapons multi-view reference sheet (used for Meshy)](docs/concept-art/rook-and-weapons-reference-sheet.png)
- [Rifle concept](docs/concept-art/weapon-rifle-concept.jpg)
- [Shotgun concept](docs/concept-art/weapon-shotgun-concept.jpg)
- [Flamethrower concept](docs/concept-art/weapon-flamethrower-concept.jpg)
- [Squad soldier concept](docs/concept-art/soldier-concept.jpg)
- [Squad soldier options A, B and C](docs/concept-art/soldier-options-A-B-C.jpg)
- [Squad soldier A, front view (chosen design)](docs/concept-art/soldier-A-front.jpg)

### Workflow
- Claude Code writes all game code, in small single-change runs with no self-testing.
- QA runs locally, never on the iOS build. iOS builds are never run locally.
- Batch fixes into one PR per iOS build.
- Never commit Unity noise: Packages/manifest.json, ProjectSettings, packages-lock.json, *.meta.
- Screenshots are reviewed by eye on zoomed crops, not with automated metrics. Screenshots go to Or before any game-code PR.
- Agents must ask before opening a PR, unless Or explicitly requested that PR.
- Project guidelines live in [AGENTS.md](AGENTS.md).

#### Local QA at phone sizes
- Unity 2022.3.62f1 is installed on the dev box at /home/box/Unity/2022.3.62f1 (headless Linux).
- Script: /workspace/qa/run_qa.sh <branch> [WxH ...]. It force-resets the QA repo (default /workspace/rg-main) to origin/<branch> - push before every run - overlays the QA helpers from /workspace/qa/helpers (LinuxQaBuild.cs, QaShotRunner.cs), builds a StandaloneLinux64 player (never iOS), then runs it under Xvfb with software GL (Mesa llvmpipe) once per screen size.
- Screen sizes: 1170x2532 (iPhone) and 1080x1920 (Android). Default is both; lean QA for day-to-day iteration is 1170x2532 only, with just the frames relevant to the change. A full two-size pass is for pre-PR when requested.
- Capture: QaShotRunner.cs drives a short QA-only level inside the player (started with -qaShots -qaOut <dir>) and saves a screenshot at fixed moments. A DONE marker file is written when it finishes.
- Output folder pattern: /workspace/qa/<branch with / and spaces replaced by _>[_tag]/<size>/ (for example /workspace/qa/fix_gun-mount/1170x2532/). Optional env vars: `QA_TAG` suffixes the output directory, `QA_EXTRA_ARGS` is appended to the player command (for example `-qaOnly giftbox`).
- Frame names: 01-select, 02-menu, 03/04/05-tuning-*, 06-early-road, 07-gate-pass, 08-zombie-combat, 09-boss-arrival, 10-boss-fight-*, 11-end-screen, 12-burst-*, 12b-rook-side-*, 12c-rook-behind-*, 13-squad-03, 14-squad-10, 15-squad-20, 16-squad-40.
- Example (lean, one size):
```bash
git fetch origin <branch>:refs/remotes/origin/<branch>
env -u UNITY_LICENSE /workspace/qa/run_qa.sh <branch> 1170x2532
```
- Typecheck (fast compile check without Unity):
```bash
cd unity/OutpostZero/Tools/typecheck && dotnet build
```
  The only expected error is the UnityEditor.iOS one in IosBuild.cs.

#### Shipping
- GitHub Actions workflow "iOS TestFlight" (.github/workflows/ios-testflight.yml) runs on every push to main that touches unity/** or the workflow file (also manual workflow_dispatch). It exports the Xcode project, signs it on macOS and uploads to TestFlight, about 30 minutes.
- Docs-only changes such as README.md do not trigger a build, because the workflow only watches those paths.

## Open the Unity project

The Unity project lives in [`unity/OutpostZero/`](unity/OutpostZero/) (editor version **2022.3.62f1**, Built-in Render Pipeline; Unity 6 should also open it). Rook, the three weapons, the squad soldiers, zombies, the boss, barrels and the gift box all have Meshy-sourced models wired in; the main scene is generated on first open.

1. Install [Unity Hub](https://unity.com/download) and **Unity 2022.3 LTS**, with **Android Build Support** and/or **iOS Build Support** if you want device builds.
2. Unity Hub → **Add** → **Add project from disk** → select the `unity/OutpostZero` folder. The first import builds `Library/` and takes a few minutes.
3. The main scene is built automatically the first time the project opens. To rebuild it: menu **Outpost Zero → Build Main Scene**. That writes `Assets/Scenes/Main.unity`, wires the audio clips, adds the scene to Build Settings, and sets portrait orientation.
4. Open `Assets/Scenes/Main.unity`, set the Game view to a portrait size (for example 1080×1920), and press **Play**.

Controls in the editor: drag left/right with the mouse, or use the arrow keys / A and D. Space is Shield Wall.

Input uses the legacy Input Manager. If Unity 6 has **Project Settings → Player → Active Input Handling** set to "Input System Package (New)", switch it to **Both**.

Android and iOS build steps are in [`unity/OutpostZero/README.md`](unity/OutpostZero/README.md).

## Repo layout

| Path | Contents |
| --- | --- |
| `web/` | Playable build deployed to GitHub Pages (Three.js bundle, audio embedded). |
| `web-src/` | Prototype source. No `node_modules` in git. |
| `audio/` | Original synthesized audio: `wav/`, `ogg/`, `mp3/`. |
| `audio-src/synth.py` | Sound generator. |
| `unity/OutpostZero/` | Unity project (Assets/Scripts by area: Core, World, Squad, Enemies, Combat, Audio, UI, QA; Assets/Editor for build/import tooling; Assets/Resources/Models for runtime art). |
| `art-source/meshy/` | Raw Meshy sources (barrel, enemies, giftbox, weapons) before Blender cleanup. |
| `tools/blender/` | Weapon normalize scripts (e.g. `normalize_weapon.py`). |
| `docs/` | `TUNING.md`, `LEVEL_RULES.md`, `IOS_BUILD.md`, and `concept-art/`. |
| `screenshots/` | Prototype screenshots (1080×1920). |

Rebuild the web bundle from `web-src/`:

```bash
npx esbuild src/main.js --bundle --minify --format=iife --target=es2020 --outfile=../web/game.js
```

Regenerate the wav files with `python3 audio-src/synth.py audio/wav` (needs numpy and scipy).

## Credits

Models (rifle, shotgun, flamethrower, Rook, soldiers, zombies, boss, reward barrel, gift box) generated with [Meshy AI](https://www.meshy.ai/) and cleaned up in Blender. Original audio credits are in `unity/OutpostZero/Assets/Audio/CREDITS.txt`.
