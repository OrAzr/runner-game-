using System;
using UnityEngine;

namespace OutpostZero
{
    /// <summary>Look-and-feel block for a level: lighting, fog, ground colours and which roadside prop set to dress it with.
    /// LevelBuilder applies it at runtime, so scene lighting set in OutpostSceneBuilder is only the fallback.
    /// New levels only need a new static factory here plus a one-line `theme = ...` in LevelConfig.</summary>
    [Serializable]
    public class LevelTheme
    {
        public string name = "Default";
        public string propSet = "";          // "" = legacy box ruins; "ruined" = RoadsideProps ruined-city dressing
        public int seed = 1;                 // deterministic prop layout

        public Color fogColor = Palette.Sky;
        public float fogStart = 45f, fogEnd = 110f;
        public Color ambientSky = new Color(0.87f, 0.91f, 0.9f);
        public Color ambientEquator = new Color(0.55f, 0.58f, 0.56f);
        public Color ambientGround = new Color(0.29f, 0.29f, 0.24f);
        public Color sunColor = new Color(1f, 0.95f, 0.86f);
        public float sunIntensity = 1.3f;
        public Vector3 sunEuler = new Vector3(50, 30, 0);

        public Color road = Palette.Road;
        public Color ground = Palette.Ground;
        public Color barrier = new Color(0.55f, 0.54f, 0.51f);

        public static LevelTheme Default() => new LevelTheme();

        /// <summary>Level 1: dusk over a ruined highway (matches docs/concept-art/gameplay-concept-*.jpg).</summary>
        public static LevelTheme RuinedDusk() => new LevelTheme
        {
            name = "Ruined Highway - Dusk",
            propSet = "ruined",
            seed = 11,
            fogColor = new Color(0.44f, 0.42f, 0.45f),
            fogStart = 38f, fogEnd = 125f,
            ambientSky = new Color(0.62f, 0.62f, 0.70f),
            ambientEquator = new Color(0.48f, 0.47f, 0.49f),
            ambientGround = new Color(0.24f, 0.21f, 0.20f),
            sunColor = new Color(1f, 0.86f, 0.70f),
            sunIntensity = 1.25f,
            sunEuler = new Vector3(40, 38, 0),
            road = new Color(0.27f, 0.28f, 0.30f),
            ground = new Color(0.30f, 0.31f, 0.24f),
            barrier = new Color(0.50f, 0.48f, 0.45f),
        };

        public void Apply()
        {
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = ambientSky;
            RenderSettings.ambientEquatorColor = ambientEquator;
            RenderSettings.ambientGroundColor = ambientGround;
            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = fogColor;
            RenderSettings.fogStartDistance = fogStart; RenderSettings.fogEndDistance = fogEnd;

            var cam = Camera.main;
            if (cam != null) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = fogColor; }

            foreach (var l in UnityEngine.Object.FindObjectsOfType<Light>())
            {
                if (l.type != LightType.Directional) continue;
                l.color = sunColor; l.intensity = sunIntensity; l.transform.rotation = Quaternion.Euler(sunEuler);
                break;
            }
        }
    }
}
