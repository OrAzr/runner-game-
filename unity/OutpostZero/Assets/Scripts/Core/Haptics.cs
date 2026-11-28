using UnityEngine;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace OutpostZero
{
    public enum HapticEvent { Light, Medium, Heavy, Soft, Rigid, Success, Warning, Error, Selection }

    /// <summary>Thin wrapper over Assets/Plugins/iOS/OZHaptics.mm. A no-op everywhere except device iOS
    /// builds - the editor and every other platform never link OZ_Haptic*, so every call below just skips
    /// straight past the #if block.</summary>
    public static class Haptics
    {
        const string PrefKey = "outpostzero.haptics";
        static bool? enabledCache;

        public static bool Enabled
        {
            get
            {
                if (enabledCache == null) enabledCache = PlayerPrefs.GetInt(PrefKey, 1) != 0;
                return enabledCache.Value;
            }
            set
            {
                enabledCache = value;
                PlayerPrefs.SetInt(PrefKey, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        static bool initialized;
        public static void Init()
        {
            if (initialized) return;
            initialized = true;
            Prepare();
        }

        const float ShotHitInterval = 1f / 18f;
        const float KillInterval = 1f / 10f;
        static float nextShotHitAt, nextKillAt;

        /// <summary>Bullet/flame damage landing on a target - capped at 18/s so a big squad's volume of
        /// fire doesn't read as one continuous buzz.</summary>
        public static void ShotHit()
        {
            if (Time.unscaledTime < nextShotHitAt) return;
            nextShotHitAt = Time.unscaledTime + ShotHitInterval;
            Light();
        }

        /// <summary>A zombie killed by us - capped at 10/s for the same reason as ShotHit.</summary>
        public static void Kill()
        {
            if (Time.unscaledTime < nextKillAt) return;
            nextKillAt = Time.unscaledTime + KillInterval;
            Medium();
        }

        public static void Light() { if (Enabled) Impact(0); }
        public static void Medium() { if (Enabled) Impact(1); }
        public static void Heavy() { if (Enabled) Impact(2); }
        public static void Soft() { if (Enabled) Impact(3); }
        public static void Rigid() { if (Enabled) Impact(4); }
        public static void Success() { if (Enabled) Notify(0); }
        public static void Warning() { if (Enabled) Notify(1); }
        public static void Error() { if (Enabled) Notify(2); }

        public static void Selection()
        {
#if UNITY_IOS && !UNITY_EDITOR
            if (Enabled) OZ_HapticSelection();
#endif
        }

        static void Impact(int style)
        {
#if UNITY_IOS && !UNITY_EDITOR
            OZ_HapticImpact(style);
#endif
        }

        static void Notify(int type)
        {
#if UNITY_IOS && !UNITY_EDITOR
            OZ_HapticNotification(type);
#endif
        }

        static void Prepare()
        {
#if UNITY_IOS && !UNITY_EDITOR
            OZ_HapticPrepare();
#endif
        }

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void OZ_HapticPrepare();
        [DllImport("__Internal")] static extern void OZ_HapticImpact(int style);
        [DllImport("__Internal")] static extern void OZ_HapticNotification(int type);
        [DllImport("__Internal")] static extern void OZ_HapticSelection();
#endif
    }
}
