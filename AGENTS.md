# AGENTS.md

Guidelines for how Claude Code and the manager/tester work together on Outpost Zero.

### Roles
- Claude Code only writes code; it never builds, runs QA, takes screenshots, or judges results visually.
- The manager/tester (Grok bot) does all builds, QA, screenshots, and visual approval.
- No Cursor.
- Screenshots go to Or before any PR is opened.

### Lean QA
- Scope QA to the current phase: 1170x2532 only, and only the frames relevant to the change being tested.
- Full two-size QA (1170x2532 and 1080x1920) only before a PR.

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
  the gaps between gates, zombie packs and crates - never on top of one, and kept on the road
  (`|x| <= roadHalfWidth - 1.2`). LevelConfig.barrels (a List<BarrelDef>: distance, x, hp, recruits) holds
  2-4 per level (2 on QaLevel, never more than 4 on a real level); LevelBuilder spawns them under a
  "Barrels" root.
- HP and recruit reward both scale with level: HP 24 (L1/Qa) up to 55-60 (late), recruits 6 (L1/Qa) up to 15
  (late) - see the Designed-level table in Levels.cs for the exact per-level numbers.
- Shot open (bullets or flame), it explodes and the recruits fly a short arc (Soldier.ArriveFrom) into the
  squad's formation, clamped to squadCap and to SquadController.MaxVisible for rendered bodies. Left
  standing, the squad running into it is a mild obstacle instead: `Lose(Max(2, Ceil(Count*0.05)), "barrel")`,
  no recruits granted, and it does not stop the squad's forward run.
- Visual is `ApplyModel(Transform)`, built under a child named "Visual": loads the Meshy model at
  Resources/Models/Barrel/barrel (raw GLB in art-source/meshy/barrel/) if present, normalizing its
  scale/position/rotation defensively and wiring a runtime Standard material off the sibling
  barrel.png/barrel_n.png/barrel_ms.png (albedo/normal/metallic-smoothness), falling back to the old
  procedural red/orange cylinder placeholder (steel bands + hazard stripe) otherwise - no gameplay code
  depends on which one renders. Import settings live in Editor/BarrelModelImport.cs (mirrors
  WeaponModelImport.cs): no animation, materialImportMode None (the runtime material always replaces the
  embedded one), 1024 max texture.

### Haptics
- iOS-only feedback via Assets/Plugins/iOS/OZHaptics.mm (native UIFeedbackGenerator wrappers, extern "C",
  DllImport("__Internal")) and Scripts/Core/Haptics.cs (the gameplay-facing wrapper; a no-op outside
  `#if UNITY_IOS && !UNITY_EDITOR`). Haptics.Init() is called from GameManager.Awake.
- Call sites: Damageable.TakeDamage (ShotHit on bullet hits), AutoShooter's flame "toasted" tick
  (ShotHit), Zombie.Die/OnHit (Kill, shield-contact Light), Boss.OnHit/TakeDamage/Die (Light per hit,
  Heavy per 10% HP threshold, Success+Heavy on death), Boss's slam impact block (Heavy),
  SquadController.Lose (Medium for 1-2 lost, Heavy for more) and ApplyGate (Success/Warning),
  HeroRook.ActivateShield (Selection then Medium), WeaponCrate.Die (Success), GameManager.EndRun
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
