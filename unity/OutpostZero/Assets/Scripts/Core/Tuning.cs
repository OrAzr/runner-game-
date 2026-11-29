using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace OutpostZero
{
    /// <summary>All owner-tunable difficulty knobs, applied on top of the per-level LevelConfig produced by
    /// Levels.Build. Every default here must equal today's behaviour (multipliers 1, extras 0) so an
    /// untouched install plays exactly as before. See docs/TUNING.md for the JSON format and how each
    /// field reaches gameplay code.</summary>
    [Serializable]
    public class TuningSettings
    {
        // Bump whenever a saved field's *default* changes in a way that matters if an old save silently
        // keeps its stale value instead (see Tuning.Load) - squadSpacingMin/Max went from a barely-visible
        // 0.58-0.95 range to a much wider one, and an old build's saved 0.58/0.95 would otherwise flatten
        // the new dynamic-spacing behaviour right back to the old narrow one. Bumped again (2 -> 3) when
        // the bigger 48-soldier squad cap tightened both defaults further (1.5/0.55 -> 1.2/0.46); an old
        // save's stale 1.5/0.55 would otherwise keep the looser pre-change look at the new, bigger cap.
        // Bumped again (3 -> 4) for the 120-soldier cap's even tighter pack (squadSpacingMin 0.46 -> 0.4)
        // and the new default fire-rate cap (maxShotsPerSecond 0 -> 72, needed so 120 shooters can't spawn
        // hundreds of bullets a frame) - an old save's stale 0 would otherwise leave fire uncapped.
        // Bumped again (4 -> 5) for the Nov 2026 device-feedback pass that shrinks the squad into a compact
        // Last War-style blob (squadSpacingMax 1.2 -> 0.32, squadSpacingMin 0.4 -> 0.26, alongside the
        // smaller soldier body/Formation.BodyWidth) - an old save's stale, much looser spacing would
        // otherwise keep the squad reading spread across the whole road.
        public const int CurrentVersion = 5;
        public int version = CurrentVersion;

        // Weapons (AutoShooter)
        public float rookFireRateMult = 1f;
        public float soldierFireRateMult = 1f;
        public float damageMult = 1f;
        public float maxShotsPerSecond = 72f; // 0 = uncapped; caps volley volume so 120 shooters can't spawn hundreds of bullets a frame
        public float soldierShootFraction = 1f; // 0..1

        // Zombies (LevelBuilder / Zombie)
        public float zombieCountMult = 1f;
        public int extraZombieWaves = 0;
        public float zombieHpMult = 1f;
        public float zombieSpeedMult = 1f;
        public float zombieContactDamageMult = 1f;
        public float waveSquadScale = 0f; // 0..1

        // Gates
        public float positiveGateMult = 1f;
        public float multiplierGateFactorMult = 1f;
        public float negativeGateChance = 0f; // 0..1
        public float negativeGateMult = 1f;
        public float counterGateDepthMult = 1f;

        // Squad
        public float squadCapMult = 1f;
        public int startingSquadSize = 1;
        // Formation.SpacingFor's loose/tight ends (meters between soldier centers), read directly each
        // frame rather than routed through Apply/LevelConfig - matches how AutoShooter reads Tuning.Current
        // live for per-frame values instead of a baked-in snapshot.
        public float squadSpacingMax = 0.32f; // a lone soldier/Rook: a bit looser than the packed cap
        public float squadSpacingMin = 0.26f; // squad at/above the visible cap: tight but non-overlapping

        // Boss
        public float bossHpMult = 1f;
        public float bossSpeedMult = 1f;

        // Progression
        public int startingLevel = 1;

        /// <summary>Mutates a freshly-built LevelConfig (from Levels.Build) in place. Levels.Build stays the
        /// single source of truth for a level's shape; tuning only scales the numbers on top of it.</summary>
        public void Apply(LevelConfig cfg)
        {
            cfg.squadCap = Mathf.Max(1, Mathf.RoundToInt(cfg.squadCap * squadCapMult));
            cfg.startCount = Mathf.Clamp(startingSquadSize, 1, cfg.squadCap);
            cfg.bossHp *= bossHpMult;
            cfg.bossSpeed *= bossSpeedMult;
            ApplyZombies(cfg);
            ApplyGates(cfg);
        }

        void ApplyZombies(LevelConfig cfg)
        {
            for (int i = 0; i < cfg.zombies.Count; i++)
            {
                var z = cfg.zombies[i];
                z.count = Mathf.Max(0, Mathf.RoundToInt(z.count * zombieCountMult));
                z.hp *= zombieHpMult;
                z.speed *= zombieSpeedMult;
            }
            if (extraZombieWaves > 0 && cfg.zombies.Count > 0)
            {
                var baseWaves = new List<ZombieGroupDef>(cfg.zombies);
                for (int i = 0; i < extraZombieWaves; i++)
                {
                    var src = baseWaves[i % baseWaves.Count];
                    float t = (i + 1f) / (extraZombieWaves + 1f);
                    float distance = Mathf.Lerp(40f, Mathf.Max(60f, cfg.bossDistance - 30f), t);
                    cfg.zombies.Add(new ZombieGroupDef(distance, src.x, src.count, src.hp, src.speed));
                }
            }
        }

        void ApplyGates(LevelConfig cfg)
        {
            for (int i = 0; i < cfg.gates.Count; i++)
            {
                var g = cfg.gates[i];
                g.left = ApplyGateSide(g.left);
                g.right = ApplyGateSide(g.right);
            }
        }

        // Multiplier/divide gate op chars pass straight through GateOp.Parse/Format so the result always
        // parses back into the same shape Gate.cs already understands.
        string ApplyGateSide(string s)
        {
            var op = GateOp.Parse(s);
            if (op.Counter) return "#" + GateOp.Format(op.n * counterGateDepthMult);
            switch (op.op)
            {
                case '+':
                    if (negativeGateChance > 0f && UnityEngine.Random.value < negativeGateChance)
                        return GateOp.Format(-op.n * negativeGateMult);
                    return GateOp.Format(op.n * positiveGateMult);
                case '-':
                    return GateOp.Format(-op.n * negativeGateMult);
                case 'x':
                    float factor = 1f + (op.n - 1f) * multiplierGateFactorMult;
                    return "x" + factor.ToString("0.##", CultureInfo.InvariantCulture);
                default:
                    return s; // '/' gates are untouched - not in the tunable list
            }
        }
    }

    /// <summary>Owns the single active TuningSettings instance: PlayerPrefs persistence plus clipboard
    /// copy/paste for the owner's "tune on phone, paste into Slack, we bake it into defaults" workflow.</summary>
    public static class Tuning
    {
        const string PrefKey = "outpostzero.tuning";
        static TuningSettings current;

        public static TuningSettings Current => current ?? (current = Load());

        static TuningSettings Load()
        {
            string json = PlayerPrefs.GetString(PrefKey, "");
            if (string.IsNullOrEmpty(json)) return new TuningSettings();
            TuningSettings parsed;
            try { parsed = JsonUtility.FromJson<TuningSettings>(json) ?? new TuningSettings(); }
            catch { return new TuningSettings(); }
            // A save from before CurrentVersion still deserializes fine (JsonUtility just keeps whatever
            // was on disk), which is exactly the problem: its old squadSpacingMin/Max would silently
            // override today's wider defaults and flatten the dynamic-spacing range back to the old one.
            // Re-stamp just the fields whose defaults changed, not the owner's other tuned knobs.
            if (parsed.version < TuningSettings.CurrentVersion)
            {
                var fresh = new TuningSettings();
                parsed.squadSpacingMax = fresh.squadSpacingMax;
                parsed.squadSpacingMin = fresh.squadSpacingMin;
                parsed.maxShotsPerSecond = fresh.maxShotsPerSecond;
                parsed.version = TuningSettings.CurrentVersion;
                PlayerPrefs.SetString(PrefKey, JsonUtility.ToJson(parsed));
                PlayerPrefs.Save();
            }
            return parsed;
        }

        public static void Save()
        {
            PlayerPrefs.SetString(PrefKey, JsonUtility.ToJson(Current));
            PlayerPrefs.Save();
        }

        public static void Reset()
        {
            current = new TuningSettings();
            Save();
        }

        public static void CopyToClipboard()
        {
            GUIUtility.systemCopyBuffer = JsonUtility.ToJson(Current);
        }

        /// <summary>JsonUtility.FromJson ignores JSON fields that have no matching member on TuningSettings,
        /// so unknown fields (e.g. from a future version) are silently dropped rather than rejected.</summary>
        public static bool TryPasteFromClipboard(out string error)
        {
            error = null;
            string json = GUIUtility.systemCopyBuffer;
            if (string.IsNullOrEmpty(json)) { error = "Clipboard empty"; return false; }
            try
            {
                var parsed = JsonUtility.FromJson<TuningSettings>(json);
                if (parsed == null) { error = "Invalid JSON"; return false; }
                current = parsed;
                Save();
                return true;
            }
            catch { error = "Invalid JSON"; return false; }
        }
    }
}
