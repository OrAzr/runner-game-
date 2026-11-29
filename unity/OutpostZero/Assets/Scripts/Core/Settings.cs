using UnityEngine;

namespace OutpostZero
{
    /// <summary>Player-facing settings (GameUI's SETTINGS panel), persisted in PlayerPrefs same pattern as
    /// Haptics. Distinct from Tuning.cs, which is the debug panel and never ships a value here.</summary>
    public static class Settings
    {
        const string SpeedPrefKey = "outpostzero.speedMult";
        public const float MinSpeedMult = 0.75f;
        public const float MaxSpeedMult = 1.5f;
        static float? speedMultCache;

        /// <summary>Multiplies every authored LevelConfig.runSpeed (see SquadController.Update) - 1.0 is the
        /// shipped baseline, so existing level tuning is unaffected until the player moves the slider.</summary>
        public static float SpeedMult
        {
            get
            {
                if (speedMultCache == null)
                    speedMultCache = Mathf.Clamp(PlayerPrefs.GetFloat(SpeedPrefKey, 1f), MinSpeedMult, MaxSpeedMult);
                return speedMultCache.Value;
            }
            set
            {
                speedMultCache = Mathf.Clamp(value, MinSpeedMult, MaxSpeedMult);
                PlayerPrefs.SetFloat(SpeedPrefKey, speedMultCache.Value);
                PlayerPrefs.Save();
            }
        }
    }
}
