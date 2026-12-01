# AGENTS.md

Guidelines for how Claude Code and the manager/tester work together on Outpost Zero.

### Roles / workflow (updated: Grok-bot split retired)
- Claude Code writes code AND builds, runs QA, takes screenshots locally (Unity 2022.3.62f1 at /Applications/Unity/Hub/Editor/).
- Or approves visuals and PRs. Screenshots go to Or before any PR is opened.
- Agents must ask before opening a PR, unless Or explicitly requested that PR. Merging to main ships a TestFlight build via CI.
- Grok (image generation) and Meshy (3D models) are asset sources run by Or; Claude supplies the prompt lists.
- Asset request issues (labels `concept-art` for Grok images, `3d-asset` for Meshy models, `audio` for ElevenLabs sounds) must be **assigned to OrAzr as soon as they are opened** - the assignment is what triggers the asset bot. Create them with `gh issue create ... --label 3d-asset --assignee OrAzr`, or fix an existing one with `gh issue edit <N> --add-assignee OrAzr`. Deliveries come back as PRs (`concept/issue-N`, `audio/issue-N`, ...) with a comment on the issue; flow is concept-art -> Or approves -> `3d-asset`. Audio requests should list each sound with its length, mood, and whether it loops.
- Work on a branch per round; one PR per iOS build.

### Key scripts
- Gameplay/level: `World/LevelBuilder.cs`, `Squad/SquadController.cs`, `World/WeaponCrate.cs`, `World/RewardBarrel.cs`, `Enemies/Boss.cs`, `Enemies/Zombie.cs`.
- Core/config: `Core/GameManager.cs`, `Core/LevelConfig.cs`, `Core/Settings.cs`, `Core/Tuning.cs`.
- Combat: `Combat/AutoShooter.cs`, `Combat/WeaponMount.cs`.
- Audio/UI: `Audio/AudioManager.cs`, `UI/GameUI.cs`.
- Editor/import tooling: `Editor/OutpostSceneBuilder.cs` (builds the main scene), `Editor/BarrelModelImport.cs`, `Editor/EnemyModelImport.cs`, `Editor/GiftBoxModelImport.cs`, `Editor/HeroModelImport.cs`, `Editor/SoldierModelImport.cs`, `Editor/WeaponModelImport.cs`, `Editor/IosBuild.cs`.

### Lean QA
- Scope QA to the current phase: 1170x2532 only, and only the frames relevant to the change.
- Full two-size QA (1170x2532 and 1080x1920) only before a PR.
- Offline screenshots: `tools/qa/run_mac_qa.sh [outdir] [w] [h]` builds the Mac player and runs it with `-qaShots -qaOut <dir>` (QA/QaShotRunner.cs); a DONE marker is written when finished.
- Prefer `OFFSCREEN=1 tools/qa/run_mac_qa.sh`: renders to textures with no window (`-qaOffscreen`), so it works with the display asleep, at full 1170x2532. The windowed path stalls if the display sleeps (it uses `caffeinate`).
- Offscreen UI needs a dedicated UI camera (`Camera.main` is null on character select); QaShotRunner renders every enabled camera per capture.

### Speed setting
- Core/Settings.cs holds the player-facing run-speed multiplier: range 0.75x-1.5x, default 1.0,
  persisted in PlayerPrefs under `outpostzero.speedMult`. It multiplies every authored
  `LevelConfig.runSpeed` (applied in `SquadController.Update`).
- Shipped L1 `runSpeed` is 7.56 (~22% faster than the original 6.2); `QaLevel` is unchanged at 6.2.
- This is a separate store from the in-game TUNE debug panel (`outpostzero.tuning`, see
  docs/TUNING.md) - Settings.cs never shares a key with Tuning.cs.

### Communication
- Keep responses short and concise: a few lines, bullets over paragraphs, lead with the result. Or does not read long messages.

### Keep Claude usage low
- Sonnet by default.
- Prompts should name exact files to edit.
- Batch fixes into one prompt per round instead of many small prompts.

### Weapon pipeline
- Weapon models come from Meshy, then are normalized with tools/blender/normalize_weapon.py: grip pivot at the origin, muzzle +Z / up +Y, with Grip_R / Grip_L / Muzzle empties, in real metres.
- Keep Grip_L at most about 0.18 m from Grip_R (Rook's arm reach is about 0.45 m).
- After normalizing, add a WeaponDefinition table entry.
- The gun is mounted by WeaponMount at the chest using an explicit aim basis; it is never parented or rotated via a hand bone. Hands follow the weapon via ArmIk.
- Never guess weapon angles.

### Enemy model pipeline
- Zombie/boss models come from Meshy as rigged Mixamo-style FBX with multiple baked takes (e.g. "SmartRigArmature|Walking|BaseLayer"); raw sources live in art-source/meshy/enemies/, runtime copies under Resources/Models/Zombie/ and Resources/Models/Boss/ (zombie.fbx+zombie.png, boss.fbx+boss.png).
- Zombie takes: Walking, Running, Punch_Combo, Dead. Boss takes: Walking, Running, Charged_Ground_Slam, Zombie_Scream, Dead.
- Import settings live in Editor/EnemyModelImport.cs (mirrors SoldierModelImport.cs): Generic avatar, create-from-this-model, materialImportMode None, Medium mesh compression, 1024 max texture; only Walking/Running loop.
- Enemies face +Z (unlike the old box placeholders, which faced -Z) - LookRotation calls in Zombie/Boss flip sign for the rigged body.
- Source FBX height is normalized at runtime by measuring renderer bounds (EnemyAvatar.Build), never baked into the mesh - a zombie lands at ~1.6m * its scale param, the boss at its existing ~5.2m.
- Scripts/Enemies/EnemyAnimator.cs is a lightweight PlayableGraph clip player (same recipe as HeroAnimator, no Animator Controller asset); Scripts/Enemies/EnemyAvatar.cs loads the model, normalizes height, and shares one material per model across the crowd.
- Art/model PRs for enemies should not touch gameplay tuning (hitRadius, speeds, HP, bite timing) - those stay in Zombie.cs/Boss.cs/Tuning.cs untouched.

### Reward barrels
- Shootable field pickups (World/RewardBarrel.cs, extends Damageable like WeaponCrate/Zombie/Boss) placed in
  the lane of a zombie pack, ~3 m in front of it (so bullets hit the barrel first and its 4.5 m blast catches the pack; barrels parked in empty gaps killed nothing) - never on top of a pack, gate or crate, and kept on the road
  (`|x| <= roadHalfWidth - 1.2`). LevelConfig.barrels (a List<BarrelDef>: distance, x, hp, recruits) holds
  2-4 per level (2 on QaLevel, never more than 4 on a real level); LevelBuilder spawns them under a
  "Barrels" root.
- As of round 6 (PR #34), shot-open barrels no longer grant recruits and show no green +N label - they
  just explode (4.5 m blast, `ExplosionKill`, kills nearby zombies via fireball / delayed grey smoke /
  shockwave / fling). `BarrelDef.recruits` can remain in data unused; nothing reads it for the shot-open
  path anymore. Left standing, the squad running into it is still a mild obstacle:
  `Lose(Max(2, Ceil(Count*0.05)), "barrel")` (`ContactPenalty`) - no recruits, no wipe, does not stop the run.
- Visual is `ApplyModel(Transform)`, built under a child named "Visual": loads the Meshy model at
  Resources/Models/Barrel/barrel (raw GLB in art-source/meshy/barrel/) if present, normalizing its
  scale/position/rotation defensively and wiring a runtime Standard material off the sibling
  barrel.png/barrel_n.png/barrel_ms.png (albedo/normal/metallic-smoothness), falling back to the old
  procedural red/orange cylinder placeholder (steel bands + hazard stripe) otherwise - no gameplay code
  depends on which one renders. Lid sits on local +Y, drum is ~1.9 m tall (a 180 deg X flip in the FBX was
  needed to get the lid onto +Y). Import settings live in Editor/BarrelModelImport.cs (mirrors
  WeaponModelImport.cs): no animation, materialImportMode None (the runtime material always replaces the
  embedded one), 1024 max texture, decimation target ~8k tris / 1K textures.

### Gift box (weapon crate)
- World/WeaponCrate.cs. Meshy "Starforged Cache" model, ~8k tris, 1K PBR textures, lid on local +Y, star
  facing the squad. Spins 90 deg/s on Y and bobs; the weapon name label (e.g. SHOTGUN) stays.
- The whole-model emissive pulse was removed (round 6, PR #34) - it read as a blown-out yellow cube on
  device. In its place, additive gold/white sharp-star twinkles sit in a flat 0.9-1.2 m horizontal ring at
  mid-height (startSize ~0.10-0.24, rate 16), each blink holding on for about half of a 0.6-1.0 s particle
  life, tuned to stay readable at gameplay distance.
- Import/export gotchas: do not use a longest-axis-to-+Y heuristic on this model (width slightly exceeds
  height, which lays it on its side). Correct Blender FBX export is `bake_space_transform=False`,
  `axis_up=Y`, `axis_forward=-Z`, with the lid already on local +Y - `bake_space_transform=True` remaps
  verts and leaves a stray +90 deg X on the node, which then fights WeaponCrate zeroing localRotation.
  Unity's FBX importer applies a Z flip on top, so WeaponCrate yaws the model 180 deg on Y so the star
  faces the squad (camera looks from -Z). Import settings live in Editor/GiftBoxModelImport.cs (mirrors
  BarrelModelImport.cs): `_n` imported as normal, `_ms` as metallic-smoothness, 1024 max texture,
  decimation target ~8k tris / 1K textures.

### Boss fight
- Scripts/Enemies/Boss.cs. `ComputeHp(authoredHp, squadCount) = authoredHp + max(0, squadCount - designCap) * 15`,
  where `designCap = level.squadCap / squadCapMult`. L1 authored cap is 40, authored HP is 850 (raised
  ~1.77x from 480 in round 6, PR #34, once slams/lunges were fixed to actually land). Slam cadence is
  1.4 s, standoff 3.8 m (was 5; the crowd stands behind Rook so 5 m made his fists land visibly short), impact ~8% of current squad count (min 2 if count<=15 else min 3). Enrage under 30%
  HP: cadence x0.72, slam damage x1.35, +35% lunge chance.
- He spawns `Boss.EntranceDistance` (70 m) ahead in the fog and charges in on the Running clip at 13 m/s, easing to his walk over the last 14 m; fight telemetry (`fightStart`) starts at arrival. Slam/lunge deaths use `Lose(n, reason, nearPoint)` so the soldiers nearest the impact die, not the back of the formation. `inRange` has a 0.02 epsilon - without it 3.8 never counted as in range.
- QA: `QA_EXTRA="-qaBossHp 850 -qaStartSquad 40" OFFSCREEN=1 tools/qa/run_mac_qa.sh` runs a real-length boss fight (the default QA boss has 20 HP and dies in ~1 s).
- Impacts are centered on the squad (FrontZ); in-flight slams/lunges are not cancelled by a standoff
  flicker; lunges apply damage when they reach or pass closest approach (a prior `u>=1` check inside the
  `lungeT<outEnd` gate never fired, so lunges used to whiff).
- The Rook shield special was removed (nothing blocks `SquadController.Lose` now), so boss slam/lunge damage always lands.
- Headless-QA reference numbers from the round-6 tune: 40 vs 850 HP -> 14.26 s, 40 -> 16 survivors (60%),
  Victory, slams=4 lunges=4. Below cap, 20 vs 850 lost (20 -> 0, boss left with ~410 HP). Over cap, 60 vs
  1150 HP -> 60 -> 20 survivors (67%), Victory.

### Last horde (pre-boss charging pack)
- The last charging zombie pack before the boss (moveSpeed >= 2.4; every level spawns 25 zombies at 2.4+
  speed; on QaLevel it spawns at z=142) now spawns already in the Running state at full rate, with
  aggroRange 90 m - it is full size and already closing distance before it enters view.
- This replaced a bug where the pack idled at 0.4x Walking speed, looked small, then suddenly snapped to
  Running at 30 m ("starts small and slow then suddenly runs and gets bigger"). The fix was in
  `EnemyAnimator.Play`, which now re-applies a new `speedMultiplier` even when the requested clip is
  already the active one. Ordinary walking packs still start at Walking, 1x speed - only the designated
  last horde spawns pre-aggroed and running.

### Haptics
- iOS-only feedback via Assets/Plugins/iOS/OZHaptics.mm (native UIFeedbackGenerator wrappers, extern "C",
  DllImport("__Internal")) and Scripts/Core/Haptics.cs (the gameplay-facing wrapper; a no-op outside
  `#if UNITY_IOS && !UNITY_EDITOR`). Haptics.Init() is called from GameManager.Awake.
- Call sites: Damageable.TakeDamage (ShotHit on bullet hits), AutoShooter's flame "toasted" tick
  (ShotHit), Zombie.Die/OnHit (Kill), Boss.OnHit/TakeDamage/Die (Light per hit,
  Heavy per 10% HP threshold, Success+Heavy on death), Boss's slam impact block (Heavy),
  SquadController.Lose (Medium for 1-2 lost, Heavy for more) and ApplyGate (Success/Warning),
  WeaponCrate.Die (Success), GameManager.EndRun
  (Success/Error). The ON/OFF toggle lives in GameUI's tuning panel header, backed by Haptics.Enabled
  (PlayerPrefs "outpostzero.haptics").
- Untested on a physical device - the typecheck project never defines UNITY_IOS, so this only compiles
  the no-op path; treat it as unverified until the owner confirms real haptic feedback on an iOS build.
- OZHaptics.mm intentionally has no .meta checked in (Unity auto-imports it under Assets/Plugins/iOS on
  the iOS build) - don't add one.

### Existing shipping rules
- Never commit Unity noise: Packages/manifest.json, ProjectSettings, packages-lock.json, *.meta.
- One PR per iOS build.
- QA runs locally and never on iOS.
