using System;
using System.Collections.Generic;
using UnityEngine;

namespace OutpostZero
{
    /// <summary>Data for one battle run. Values mirror the browser prototype (web/level.js).</summary>
    [Serializable]
    public class GateDef { public float distance; public string left; public string right;
        public GateDef(float d, string l, string r) { distance = d; left = l; right = r; } }

    [Serializable]
    public class ZombieGroupDef { public float distance; public float x; public int count; public float hp; public float speed;
        public ZombieGroupDef(float d, float x, int n, float hp, float speed = 1.6f) { distance = d; this.x = x; count = n; this.hp = hp; this.speed = speed; } }

    [Serializable]
    public class CrateDef { public float distance; public float x; public WeaponType weapon; public float hp;
        public CrateDef(float d, float x, WeaponType w, float hp) { distance = d; this.x = x; weapon = w; this.hp = hp; } }

    /// <summary>A shootable reward barrel: dies to bullet/flame damage and pops `recruits` soldiers into the
    /// squad (see World/RewardBarrel.cs). Left standing in the squad's path, it instead costs a few soldiers
    /// on contact.</summary>
    [Serializable]
    public class BarrelDef { public float distance; public float x; public int hp; public int recruits;
        public BarrelDef(float d, float x, int hp, int recruits) { distance = d; this.x = x; this.hp = hp; this.recruits = recruits; } }

    [Serializable]
    public class LevelConfig
    {
        public float runSpeed = 6.2f;
        public float bossDistance = 220f;
        public int startCount = 1;           // the run starts with Rook alone
        public float roadHalfWidth = 5f;
        public float bossHp = 900f;
        public float bossSpeed = 2.4f;
        public float bossStartGap = 20f;
        public float pickupDuration = 10f;
        public int squadCap = 12;            // hard ceiling on Count so gate snowballing can't trivialize a level

        // "#" gates are shootable counters (start negative, bullets add 1, stronger guns add more).
        public List<GateDef> gates = new List<GateDef> {
            new GateDef(20, "+3", "+2"), new GateDef(55, "+2", "#-6"), new GateDef(95, "+4", "+2"),
            new GateDef(135, "#-8", "+3"), new GateDef(175, "+3", "x2"),
        };
        public List<ZombieGroupDef> zombies = new List<ZombieGroupDef> {
            new ZombieGroupDef(45, 0, 3, 3, 1.6f), new ZombieGroupDef(95, -2, 3, 3, 1.6f),
            new ZombieGroupDef(145, 2, 4, 4, 1.7f), new ZombieGroupDef(190, 0, 4, 5, 1.7f),
        };
        public List<CrateDef> crates = new List<CrateDef> {
            new CrateDef(70, 3.3f, WeaponType.Shotgun, 6),
        };
        public List<BarrelDef> barrels = new List<BarrelDef>();
        public LevelTheme theme = LevelTheme.Default();   // lighting/fog/ground + roadside prop set (see Core/LevelTheme.cs)
    }

    /// <summary>Data-driven level table: one hand-tuned entry per level for the first Designed levels
    /// (easy onboarding early, genuinely dangerous to a careless player by level 3-5), then formula-scaled
    /// beyond that so the run never runs out of levels. See docs/LEVEL_RULES.md for the full table.</summary>
    public static class Levels
    {
        public const int Designed = 10;

        // QA-only: the same "-qaShots" flag QaShotRunner checks also makes every BuildRun() load a short,
        // compressed layout instead of the real table, so an automated full-run (road, gates, zombies, boss,
        // end screen) finishes in well under a minute instead of the shipped ~35s-per-level-times-the-boss-
        // fight. Shipped builds never pass this flag, so real level lengths are never affected.
        static bool? qaShortLevel;
        static bool QaShortLevel
        {
            get
            {
                if (qaShortLevel == null)
                {
                    qaShortLevel = false;
                    var args = System.Environment.GetCommandLineArgs();
                    for (int i = 0; i < args.Length; i++) if (args[i] == "-qaShots") { qaShortLevel = true; break; }
                }
                return qaShortLevel.Value;
            }
        }

        /// <summary>QA-only numeric command-line override (e.g. -qaBossHp 850); returns fallback when absent.</summary>
        public static float QaArg(string name, float fallback)
        {
            if (!QaShortLevel) return fallback;
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name && float.TryParse(args[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) return v;
            return fallback;
        }

        public static LevelConfig Build(int levelNumber)
        {
            LevelConfig cfg;
            if (QaShortLevel) cfg = QaLevel();
            else
            {
                int n = Mathf.Max(1, levelNumber);
                cfg = n <= Designed ? Table(n) : ScaleBeyond(Table(Designed), n - Designed);
            }
            return Denser(cfg);
        }

        // Device feedback: levels felt empty. Every walking pack gets ~60% more bodies and the charging horde
        // ~20% more (it is already big). Applied once here so the hand-tuned tables above stay readable.
        // Barrel clearance (LevelBuilder) keeps the extra bodies from piling up on a barrel.
        const float PackDensityMult = 1.6f, HordeDensityMult = 1.2f;
        static LevelConfig Denser(LevelConfig cfg)
        {
            foreach (var g in cfg.zombies)
                g.count = Mathf.RoundToInt(g.count * (g.speed >= 2.4f ? HordeDensityMult : PackDensityMult));
            return cfg;
        }

        /// <summary>~24s of road at this speed (150 / 6.2), with 3 gates and 2 zombie groups before the
        /// boss - enough for QaShotRunner to capture a gate pass and zombie combat without waiting through
        /// a full designed level. Both sides of every gate are plain positive ops (no "#" counters, which
        /// start negative and only climb if bullets happen to hit them): the automated runner never drags
        /// to steer, so SquadController.x sits at exactly 0 the whole run and Gate.Update's `x < 0f` side
        /// pick deterministically always resolves to the right gate - a counter gate there would reliably
        /// wipe a small squad on every single QA pass instead of being down to the luck a real, steering
        /// player would have. (startCount isn't set here - Tuning.Apply always overwrites LevelConfig.
        /// startCount from Tuning.Current.startingSquadSize regardless of this value, so QaShotRunner sets
        /// that directly before building this level.)
        ///
        /// Boss HP is cut hard (900 -> 20): Projectile.Fire's bullets travel in a fixed world direction from
        /// each shooter's own x position (no homing/convergence onto the target), so only soldiers already
        /// lined up within the boss's hitRadius of center ever land a hit - a formation spread wide enough
        /// to read as "a squad" leaves most of the pack's shots missing a single centered target even though
        /// every one of them is visibly firing, so effective boss dps is far below effectiveShooters * rate
        /// would suggest. 20 HP still survives a few seconds under capture (so the boss-fight burst frames
        /// below never catch an empty battlefield) but reliably dies well inside the end-of-run wait.</summary>
        static LevelConfig QaLevel() => new LevelConfig
        {
            runSpeed = 6.2f, bossDistance = 150f, bossHp = QaArg("-qaBossHp", 20f), bossSpeed = 2.4f, bossStartGap = 8.0f, squadCap = 120,
            theme = LevelTheme.RuinedDusk(),   // QA shows level 1's look
            gates = new List<GateDef> {
                new GateDef(20, "+3", "+2"), new GateDef(60, "+2", "+3"), new GateDef(100, "+4", "+2"),
            },
            zombies = new List<ZombieGroupDef> {
                new ZombieGroupDef(40, 0, 3, 3, 1.6f),
                // Charging horde right before the boss (see Levels.Table for the designed-level version of
                // this same pattern) instead of QaLevel's old thin last group, so QA coverage of the final
                // wave matches the real pacing.
                new ZombieGroupDef(142, 0, 25, 3, 2.4f),
            },
            crates = new List<CrateDef> { new CrateDef(70, 3.3f, WeaponType.Shotgun, 6) },
            // Barrel 1 sits in the z=40 pack's own lane, 3 m ahead of it: bullets hit it first, and its blast (4.5 m) catches the pack.
            barrels = new List<BarrelDef> { new BarrelDef(37f, 0f, 24, 6), new BarrelDef(82, -2f, 24, 6) },
        };

        static LevelConfig Table(int n)
        {
            switch (n)
            {
                case 1: return Level1();
                case 2: return Level2();
                case 3: return Level3();
                case 4: return Level4();
                case 5: return Level5();
                case 6: return Level6();
                case 7: return Level7();
                case 8: return Level8();
                case 9: return Level9();
                default: return Level10();
            }
        }

        static LevelConfig Level1() => new LevelConfig
        {
            runSpeed = 7.56f, bossDistance = 242f, bossHp = 850f, bossSpeed = 2.4f, bossStartGap = 8.0f, squadCap = 40,
            theme = LevelTheme.RuinedDusk(),
            gates = new List<GateDef> {
                new GateDef(22, "+3", "+2"), new GateDef(61, "+2", "#-6"), new GateDef(105, "+4", "+2"),
                new GateDef(149, "#-8", "+3"), new GateDef(193, "+3", "x2"),
            },
            zombies = new List<ZombieGroupDef> {
                new ZombieGroupDef(50, 0, 3, 3, 1.6f), new ZombieGroupDef(105, -2, 3, 3, 1.6f),
                new ZombieGroupDef(160, 2, 4, 4, 1.7f),
                // Charging horde right before the boss - replaces the old thin last group (4 zombies) so
                // the long empty stretch into the boss fight (previously ~9s of road) is instead a real
                // final obstacle. Gap to bossDistance is ~runSpeed*1.25s of running.
                new ZombieGroupDef(233, 0, 25, 5, 2.4f),
            },
            crates = new List<CrateDef> { new CrateDef(77, 3.3f, WeaponType.Shotgun, 6) },
            barrels = new List<BarrelDef> {
                // Each barrel sits in a pack's own lane, 3 m in front of it: the squad's bullets hit the barrel
                // before the pack, and the 4.5 m blast catches the whole pack (the old 35/88/130/178 spots were
                // 15-27 m from any pack and the blast reached nothing). Barrel 4 is placed where the charging
                // horde (z=233, pre-aggroed) meets the squad, not at its spawn.
                new BarrelDef(47f, 0f, 24, 6), new BarrelDef(102f, -2f, 24, 6),
                new BarrelDef(157f, 2f, 24, 6), new BarrelDef(215f, 0f, 24, 6),
            },
        };

        static LevelConfig Level2() => new LevelConfig
        {
            runSpeed = 7.69f, bossDistance = 286f, bossHp = 1045f, bossSpeed = 2.6f, bossStartGap = 8.25f, squadCap = 52,
            gates = new List<GateDef> {
                new GateDef(22, "+4", "+3"), new GateDef(61, "#-10", "+3"), new GateDef(105, "+3", "#-10"),
                new GateDef(154, "+5", "x2"), new GateDef(204, "#-12", "+4"), new GateDef(248, "+3", "#-14"),
            },
            zombies = new List<ZombieGroupDef> {
                new ZombieGroupDef(50, 0, 4, 4, 1.7f), new ZombieGroupDef(99, -2, 4, 4, 1.7f),
                new ZombieGroupDef(149, 2, 4, 5, 1.8f), new ZombieGroupDef(198, -1.8f, 5, 5, 1.8f),
                new ZombieGroupDef(277, 0, 27, 6, 2.45f),
            },
            crates = new List<CrateDef> { new CrateDef(77, 3.3f, WeaponType.Shotgun, 7), new CrateDef(187, -3.3f, WeaponType.Flamethrower, 10) },
            barrels = new List<BarrelDef> {
                new BarrelDef(35, 2.4f, 28, 7), new BarrelDef(88, -2.4f, 28, 7),
                new BarrelDef(127, 2.4f, 28, 7), new BarrelDef(171, -2.4f, 28, 7),
            },
        };

        static LevelConfig Level3() => new LevelConfig
        {
            runSpeed = 7.87f, bossDistance = 330f, bossHp = 1275f, bossSpeed = 2.9f, bossStartGap = 8.625f, squadCap = 65,
            gates = new List<GateDef> {
                new GateDef(22, "+3", "#-14"), new GateDef(61, "#-16", "+4"), new GateDef(105, "/2", "+4"),
                new GateDef(154, "#-18", "+3"), new GateDef(204, "+4", "#-20"), new GateDef(253, "x2", "#-16"),
            },
            zombies = new List<ZombieGroupDef> {
                new ZombieGroupDef(50, 0, 4, 5, 1.8f), new ZombieGroupDef(99, -2.2f, 5, 6, 1.9f),
                new ZombieGroupDef(154, 2, 5, 6, 1.9f), new ZombieGroupDef(204, -1.8f, 5, 7, 2.0f),
                new ZombieGroupDef(321, 0, 28, 8, 2.5f),
            },
            crates = new List<CrateDef> { new CrateDef(77, 3.3f, WeaponType.Shotgun, 8), new CrateDef(209, -3.3f, WeaponType.Flamethrower, 12) },
            barrels = new List<BarrelDef> {
                new BarrelDef(35, 2.6f, 32, 8), new BarrelDef(88, -2.6f, 32, 8),
                new BarrelDef(129, 2.6f, 32, 8), new BarrelDef(178, -2.6f, 32, 8),
            },
        };

        static LevelConfig Level4() => new LevelConfig
        {
            runSpeed = 8.05f, bossDistance = 374f, bossHp = 1505f, bossSpeed = 3.1f, bossStartGap = 8.875f, squadCap = 78,
            gates = new List<GateDef> {
                new GateDef(22, "+3", "#-16"), new GateDef(61, "#-18", "+3"), new GateDef(105, "#-22", "+4"),
                new GateDef(154, "/2", "#-18"), new GateDef(204, "+4", "#-24"), new GateDef(253, "#-20", "x1.6"),
                new GateDef(297, "#-26", "+3"),
            },
            zombies = new List<ZombieGroupDef> {
                new ZombieGroupDef(50, 0, 5, 6, 1.9f), new ZombieGroupDef(99, -2, 5, 7, 2.0f),
                new ZombieGroupDef(154, 2.2f, 6, 7, 2.0f), new ZombieGroupDef(204, -2, 6, 8, 2.1f),
                new ZombieGroupDef(365, 0, 30, 9, 2.55f),
            },
            crates = new List<CrateDef> { new CrateDef(83, 3.3f, WeaponType.Shotgun, 9), new CrateDef(215, -3.3f, WeaponType.Flamethrower, 13) },
            barrels = new List<BarrelDef> {
                new BarrelDef(35, 2.8f, 36, 9), new BarrelDef(72, -2.8f, 36, 9),
                new BarrelDef(129, 2.8f, 36, 9), new BarrelDef(233, -2.8f, 36, 9),
            },
        };

        static LevelConfig Level5() => new LevelConfig
        {
            runSpeed = 8.24f, bossDistance = 418f, bossHp = 1755f, bossSpeed = 3.3f, bossStartGap = 9.125f, squadCap = 90,
            gates = new List<GateDef> {
                new GateDef(22, "#-18", "+3"), new GateDef(61, "#-22", "+3"), new GateDef(105, "/2", "#-20"),
                new GateDef(154, "#-26", "+4"), new GateDef(204, "#-24", "/2"), new GateDef(253, "x1.5", "#-28"),
                new GateDef(297, "#-24", "+4"),
            },
            zombies = new List<ZombieGroupDef> {
                new ZombieGroupDef(50, 0, 5, 7, 2.0f), new ZombieGroupDef(94, -2, 6, 7, 2.0f),
                new ZombieGroupDef(143, 2, 6, 8, 2.1f), new ZombieGroupDef(193, -2.2f, 6, 8, 2.1f),
                new ZombieGroupDef(242, 2, 7, 9, 2.2f),
                new ZombieGroupDef(409, 0, 32, 10, 2.6f),
            },
            crates = new List<CrateDef> { new CrateDef(83, 3.3f, WeaponType.Shotgun, 10), new CrateDef(220, -3.3f, WeaponType.Flamethrower, 15) },
            barrels = new List<BarrelDef> {
                new BarrelDef(35, 3f, 40, 10), new BarrelDef(123, -3f, 40, 10),
                new BarrelDef(173, 3f, 40, 10), new BarrelDef(272, -3f, 40, 10),
            },
        };

        static LevelConfig Level6() => new LevelConfig
        {
            runSpeed = 8.42f, bossDistance = 462f, bossHp = 1985f, bossSpeed = 3.5f, bossStartGap = 9.375f, squadCap = 102,
            gates = new List<GateDef> {
                new GateDef(22, "#-20", "+3"), new GateDef(61, "#-24", "#-18"), new GateDef(105, "/2", "+4"),
                new GateDef(149, "#-28", "/2"), new GateDef(193, "#-26", "+4"), new GateDef(237, "#-30", "x1.4"),
                new GateDef(281, "/3", "#-26"), new GateDef(325, "#-28", "+3"),
            },
            zombies = new List<ZombieGroupDef> {
                new ZombieGroupDef(50, 0, 6, 8, 2.1f), new ZombieGroupDef(94, -2, 6, 8, 2.1f),
                new ZombieGroupDef(143, 2, 7, 9, 2.2f), new ZombieGroupDef(193, -2, 7, 9, 2.2f),
                new ZombieGroupDef(242, 2.2f, 7, 10, 2.3f),
                new ZombieGroupDef(452, 0, 33, 11, 2.65f),
            },
            crates = new List<CrateDef> { new CrateDef(88, 3.3f, WeaponType.Shotgun, 11), new CrateDef(231, -3.3f, WeaponType.Flamethrower, 16) },
            barrels = new List<BarrelDef> {
                new BarrelDef(35, 3f, 44, 11), new BarrelDef(123, -3f, 44, 11),
                new BarrelDef(211, 3f, 44, 11), new BarrelDef(308, -3f, 44, 11),
            },
        };

        static LevelConfig Level7() => new LevelConfig
        {
            runSpeed = 8.54f, bossDistance = 506f, bossHp = 2215f, bossSpeed = 3.7f, bossStartGap = 9.625f, squadCap = 115,
            gates = new List<GateDef> {
                new GateDef(22, "#-24", "+3"), new GateDef(66, "#-28", "/2"), new GateDef(110, "#-30", "+4"),
                new GateDef(154, "/2", "#-28"), new GateDef(198, "#-32", "+3"), new GateDef(242, "x1.3", "#-30"),
                new GateDef(286, "#-34", "/2"), new GateDef(330, "#-30", "+4"),
            },
            zombies = new List<ZombieGroupDef> {
                new ZombieGroupDef(50, 0, 6, 9, 2.2f), new ZombieGroupDef(94, -2, 7, 9, 2.2f),
                new ZombieGroupDef(143, 2, 7, 10, 2.3f), new ZombieGroupDef(193, -2, 8, 10, 2.3f),
                new ZombieGroupDef(242, 2, 8, 11, 2.4f),
                new ZombieGroupDef(496, 0, 35, 12, 2.7f),
            },
            crates = new List<CrateDef> { new CrateDef(94, 3.3f, WeaponType.Shotgun, 12), new CrateDef(242, -3.3f, WeaponType.Flamethrower, 17) },
            barrels = new List<BarrelDef> {
                new BarrelDef(35, 3.2f, 48, 12), new BarrelDef(127, -3.2f, 48, 12),
                new BarrelDef(220, 3.2f, 48, 12), new BarrelDef(314, -3.2f, 48, 12),
            },
        };

        static LevelConfig Level8() => new LevelConfig
        {
            runSpeed = 8.66f, bossDistance = 550f, bossHp = 2465f, bossSpeed = 3.9f, bossStartGap = 9.875f, squadCap = 128,
            gates = new List<GateDef> {
                new GateDef(22, "#-26", "/2"), new GateDef(66, "#-30", "+3"), new GateDef(110, "/2", "#-32"),
                new GateDef(154, "#-34", "+3"), new GateDef(198, "#-36", "/2"), new GateDef(242, "#-32", "x1.3"),
                new GateDef(286, "/2", "#-34"), new GateDef(330, "#-36", "+4"),
            },
            zombies = new List<ZombieGroupDef> {
                new ZombieGroupDef(50, 0, 7, 10, 2.3f), new ZombieGroupDef(94, -2, 7, 10, 2.3f),
                new ZombieGroupDef(143, 2, 8, 11, 2.4f), new ZombieGroupDef(193, -2, 8, 11, 2.4f),
                new ZombieGroupDef(242, 2, 8, 12, 2.5f),
                new ZombieGroupDef(540, 0, 37, 13, 2.75f),
            },
            crates = new List<CrateDef> {
                new CrateDef(94, 3.3f, WeaponType.Shotgun, 13), new CrateDef(220, -3.3f, WeaponType.Flamethrower, 18), new CrateDef(330, 3.3f, WeaponType.Shotgun, 20),
            },
            barrels = new List<BarrelDef> {
                new BarrelDef(35, 3.2f, 52, 13), new BarrelDef(127, -3.2f, 52, 13),
                new BarrelDef(209, 3.2f, 52, 13), new BarrelDef(314, -3.2f, 52, 13),
            },
        };

        static LevelConfig Level9() => new LevelConfig
        {
            runSpeed = 8.78f, bossDistance = 594f, bossHp = 2690f, bossSpeed = 4.1f, bossStartGap = 10.125f, squadCap = 140,
            gates = new List<GateDef> {
                new GateDef(22, "#-28", "+3"), new GateDef(66, "#-32", "/2"), new GateDef(110, "#-34", "/2"),
                new GateDef(154, "/3", "#-32"), new GateDef(198, "#-38", "+3"), new GateDef(242, "#-34", "x1.2"),
                new GateDef(286, "/2", "#-38"), new GateDef(330, "#-40", "+3"), new GateDef(374, "#-36", "/2"),
            },
            zombies = new List<ZombieGroupDef> {
                new ZombieGroupDef(50, 0, 7, 11, 2.4f), new ZombieGroupDef(94, -2, 8, 11, 2.4f),
                new ZombieGroupDef(143, 2, 8, 12, 2.5f), new ZombieGroupDef(193, -2, 9, 12, 2.5f),
                new ZombieGroupDef(242, 2, 9, 13, 2.6f),
                new ZombieGroupDef(584, 0, 38, 14, 2.78f),
            },
            crates = new List<CrateDef> {
                new CrateDef(99, 3.3f, WeaponType.Shotgun, 14), new CrateDef(231, -3.3f, WeaponType.Flamethrower, 19), new CrateDef(352, 3.3f, WeaponType.Shotgun, 22),
            },
            barrels = new List<BarrelDef> {
                new BarrelDef(35, 3.4f, 56, 14), new BarrelDef(127, -3.4f, 56, 14),
                new BarrelDef(215, 3.4f, 56, 14), new BarrelDef(314, -3.4f, 56, 14),
            },
        };

        static LevelConfig Level10() => new LevelConfig
        {
            runSpeed = 8.91f, bossDistance = 638f, bossHp = 2920f, bossSpeed = 4.3f, bossStartGap = 10.375f, squadCap = 150,
            gates = new List<GateDef> {
                new GateDef(22, "#-30", "/2"), new GateDef(66, "#-34", "+3"), new GateDef(110, "/2", "#-36"),
                new GateDef(154, "#-40", "/2"), new GateDef(198, "#-38", "+3"), new GateDef(242, "/3", "#-40"),
                new GateDef(286, "#-42", "x1.2"), new GateDef(330, "#-44", "/2"), new GateDef(374, "#-40", "+3"),
            },
            zombies = new List<ZombieGroupDef> {
                new ZombieGroupDef(50, 0, 8, 12, 2.5f), new ZombieGroupDef(94, -2, 8, 12, 2.5f),
                new ZombieGroupDef(138, 2, 8, 13, 2.6f), new ZombieGroupDef(182, -2, 9, 13, 2.6f),
                new ZombieGroupDef(226, 2, 9, 14, 2.7f), new ZombieGroupDef(270, 0, 9, 15, 2.7f),
                new ZombieGroupDef(628, 0, 40, 16, 2.8f),
            },
            crates = new List<CrateDef> {
                new CrateDef(99, 3.3f, WeaponType.Shotgun, 15), new CrateDef(242, -3.3f, WeaponType.Flamethrower, 20), new CrateDef(374, 3.3f, WeaponType.Shotgun, 24),
            },
            barrels = new List<BarrelDef> {
                new BarrelDef(35, 3.4f, 60, 15), new BarrelDef(127, -3.4f, 60, 15),
                new BarrelDef(215, 3.4f, 60, 15), new BarrelDef(352, -3.4f, 60, 15),
            },
        };

        /// <summary>Levels past Designed reuse level 10's layout, scaled up by how far past it we are -
        /// cycling the same shape of run while gates, waves and the boss keep getting harder, uncapped.</summary>
        static LevelConfig ScaleBeyond(LevelConfig last, int extra)
        {
            float k = 1f + extra * 0.12f;
            var cfg = new LevelConfig
            {
                runSpeed = Mathf.Min(10.37f, last.runSpeed + extra * 0.05f),
                bossDistance = last.bossDistance + extra * 40f,
                bossHp = last.bossHp * k,
                bossSpeed = Mathf.Min(6.5f, last.bossSpeed + extra * 0.12f),
                bossStartGap = last.bossStartGap,
                // Ceiling raised in step with the table's own ~2x squadCap pass (77 -> 150) - level 10's
                // own squadCap (150) would otherwise exceed levels just past it, capping the climb backward.
                squadCap = Mathf.Min(200, last.squadCap + extra * 3),
                gates = ScaleGates(last.gates, k),
                zombies = ScaleZombies(last.zombies, k, extra),
                crates = last.crates,
                barrels = last.barrels,
            };
            return cfg;
        }

        static List<GateDef> ScaleGates(List<GateDef> src, float k)
        {
            var list = new List<GateDef>(src.Count);
            foreach (var g in src) list.Add(new GateDef(g.distance, ScaleOp(g.left, k), ScaleOp(g.right, k)));
            return list;
        }

        // Multiplier/divide gates keep their authored factor (making those rarer/smaller is handled by the
        // hand-tuned table itself); only the additive/counter magnitudes keep scaling past level 10.
        static string ScaleOp(string s, float k)
        {
            var op = GateOp.Parse(s);
            if (op.op == 'x' || op.op == '/') return s;
            int scaled = Mathf.RoundToInt(op.n * k);
            return op.Counter ? "#" + GateOp.Format(scaled) : GateOp.Format(scaled);
        }

        static List<ZombieGroupDef> ScaleZombies(List<ZombieGroupDef> src, float k, int extra)
        {
            var list = new List<ZombieGroupDef>(src.Count);
            for (int i = 0; i < src.Count; i++)
            {
                var z = src[i];
                // The last wave is the pre-boss charging horde (see Level10, already 25-40 strong in the
                // designed table) - the small-pack cap below would otherwise clamp it straight back down to
                // 16 for every level past Designed instead of letting it keep growing with the rest of the
                // difficulty curve.
                int cap = i == src.Count - 1 ? 60 : 16;
                list.Add(new ZombieGroupDef(z.distance, z.x, Mathf.Min(cap, z.count + extra / 2), z.hp * k, Mathf.Min(3.2f, z.speed + extra * 0.05f)));
            }
            return list;
        }
    }

    public static class Palette
    {
        public static readonly Color Teal = new Color32(0x1f, 0x8a, 0x8a, 255);
        public static readonly Color TealDark = new Color32(0x12, 0x5e, 0x60, 255);
        public static readonly Color Gunmetal = new Color32(0x2b, 0x30, 0x38, 255);
        public static readonly Color Orange = new Color32(0xe8, 0x79, 0x2b, 255);
        public static readonly Color Road = new Color32(0x3a, 0x3d, 0x42, 255);
        public static readonly Color Ground = new Color32(0x5a, 0x5e, 0x4c, 255);
        public static readonly Color Sky = new Color32(0x8e, 0x96, 0x90, 255);
        public static readonly Color ZombieSkin = new Color32(0x7d, 0x9a, 0x4a, 255);
        public static readonly Color ZombieShirt = new Color32(0x6b, 0x4a, 0x3a, 255);
        public static readonly Color GateGood = new Color(0.18f, 0.55f, 1f, 0.4f);
        public static readonly Color GateBad = new Color(1f, 0.23f, 0.23f, 0.4f);
    }
}
