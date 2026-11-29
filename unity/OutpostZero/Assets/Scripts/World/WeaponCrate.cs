using UnityEngine;

namespace OutpostZero
{
    /// <summary>Field pickup: shoot it open to give the squad a temporary weapon. Visual hook mirrors
    /// RewardBarrel.ApplyModel - loads the Meshy gift-box model at Resources/Models/GiftBox/giftbox if
    /// present, normalizing its scale/position defensively and wiring a runtime Standard material off the
    /// sibling giftbox.png/giftbox_n.png/giftbox_ms.png, falling back to a gold/teal primitive otherwise -
    /// no gameplay code depends on which one renders.</summary>
    public class WeaponCrate : Damageable
    {
        WeaponType weapon; float duration; Transform visual; TextMesh hpLabel;
        float bobPhase;

        // Gameplay height for the gift box, independent of the Meshy source's native ~1.86m - same
        // defensive-normalize approach as RewardBarrel.ModelTargetHeight, just a shorter pickup silhouette.
        const float ModelTargetHeight = 1.4f;
        const float SpinSpeed = 90f; // deg/s around Y
        const float BobAmplitude = 0.08f, BobSpeed = 2.2f;

        public static WeaponCrate Create(Transform parent, CrateDef def, float duration)
        {
            var go = new GameObject("Crate_" + def.weapon); go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(def.x, 0, def.distance);
            var c = go.AddComponent<WeaponCrate>();
            c.weapon = def.weapon; c.duration = duration; c.maxHp = c.hp = def.hp; c.hitRadius = 0.75f;
            c.bobPhase = Random.Range(0f, Mathf.PI * 2f);
            c.visual = new GameObject("Visual").transform; c.visual.SetParent(go.transform, false);
            c.ApplyModel(c.visual);
            BuildTwinkles(c.visual);
            Prims.Label3D(go.transform, WeaponDef.Get(def.weapon).label, new Vector3(0, 1.9f, 0), 0.56f, Palette.Orange);
            c.hpLabel = Prims.Label3D(go.transform, Mathf.CeilToInt(def.hp).ToString(), new Vector3(0, 2.45f, 0), 0.5f, Color.white);
            return c;
        }

        void ApplyModel(Transform root)
        {
            var model = Resources.Load<GameObject>("Models/GiftBox/giftbox");
            if (model != null && BuildModel(root, model)) return;
            BuildPrimitive(root);
        }

        bool BuildModel(Transform root, GameObject model)
        {
            var go = Instantiate(model, root);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;

            var renderers = go.GetComponentsInChildren<MeshRenderer>();
            if (renderers.Length == 0) { Destroy(go); return false; }

            var bounds = Prims.CombinedBounds(go.transform);
            if (bounds.HasValue)
            {
                // Authored Y-up already (feet at y=0, lid+latch at +Y) - unlike the barrel's cylinder, there
                // is no safe "longest axis -> +Y" auto-rotate here: native width (~1.90) is slightly larger
                // than native height (~1.86), so that heuristic would tip the box onto its side instead of
                // fixing it. Scale and re-seat on the ground only.
                var size = bounds.Value.size;
                float height = Mathf.Max(0.01f, size.y);
                go.transform.localScale *= ModelTargetHeight / height;
                bounds = Prims.CombinedBounds(go.transform);
                if (bounds.HasValue) go.transform.localPosition -= new Vector3(0, bounds.Value.min.y, 0);
                bounds = Prims.CombinedBounds(go.transform);
                if (bounds.HasValue)
                {
                    var finalSize = bounds.Value.size;
                    Debug.Log($"[CRATE] giftbox size={finalSize.x:F2},{finalSize.y:F2},{finalSize.z:F2}");
                }
            }

            var mat = ModelMaterial();
            for (int i = 0; i < renderers.Length; i++) renderers[i].sharedMaterial = mat;
            return true;
        }

        static Material modelMat;
        static Material ModelMaterial()
        {
            if (modelMat != null) return modelMat;
            var shader = Prims.FindShader("Standard");
            modelMat = new Material(shader);
            var albedo = Resources.Load<Texture2D>("Models/GiftBox/giftbox");
            if (albedo != null) modelMat.mainTexture = albedo;
            var normal = Resources.Load<Texture2D>("Models/GiftBox/giftbox_n");
            if (normal != null && modelMat.HasProperty("_BumpMap"))
            {
                modelMat.SetTexture("_BumpMap", normal);
                modelMat.EnableKeyword("_NORMALMAP");
            }
            var ms = Resources.Load<Texture2D>("Models/GiftBox/giftbox_ms");
            if (ms != null && modelMat.HasProperty("_MetallicGlossMap"))
            {
                modelMat.SetTexture("_MetallicGlossMap", ms);
                modelMat.EnableKeyword("_METALLICGLOSSMAP");
                modelMat.SetFloat("_Metallic", 1f); // sample the map's own channel instead of tinting it down
            }
            modelMat.enableInstancing = true;
            return modelMat;
        }

        void BuildPrimitive(Transform root)
        {
            var bodyMatLocal = Prims.Mat(new Color(0.1f, 0.44f, 0.46f), true);  // teal
            var trimMatLocal = Prims.Mat(new Color(0.95f, 0.78f, 0.25f), true); // gold

            float h = ModelTargetHeight;
            Prims.Part(PrimitiveType.Cube, root, new Vector3(0, h * 0.5f, 0), new Vector3(h * 0.86f, h, h * 0.86f), bodyMatLocal);
            Prims.Part(PrimitiveType.Cube, root, new Vector3(0, h * 0.5f, 0), new Vector3(h * 0.94f, h * 0.16f, h * 0.22f), trimMatLocal);
            Prims.Part(PrimitiveType.Cube, root, new Vector3(0, h * 0.5f, 0), new Vector3(h * 0.22f, h * 0.16f, h * 0.94f), trimMatLocal);
            Prims.Part(PrimitiveType.Cube, root, new Vector3(0, h + 0.08f, 0), new Vector3(h * 0.24f, h * 0.16f, h * 0.24f), trimMatLocal);
        }

        static Material twinkleMat;
        static Material TwinkleMaterial()
        {
            if (twinkleMat != null) return twinkleMat;
            var baseMat = Prims.SharedAdditive();
            twinkleMat = baseMat != null ? new Material(baseMat) : Prims.Unlit(new Color(1f, 0.85f, 0.4f));
            Prims.SetAnyTexture(twinkleMat, SparkleTexture());
            return twinkleMat;
        }

        static Texture2D sparkleTex;

        /// <summary>Sharp 4-point star/plus alpha mask - tapered beams along each axis plus a small bright
        /// core, squared off for a crisp point rather than Prims.SoftCircle's soft blob. Generated once,
        /// cached - no imported textures, and left local to this file since nothing else needs a star
        /// sprite.</summary>
        static Texture2D SparkleTexture()
        {
            if (sparkleTex != null) return sparkleTex;
            const int n = 32;
            sparkleTex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            sparkleTex.wrapMode = TextureWrapMode.Clamp;
            sparkleTex.filterMode = FilterMode.Bilinear;
            var px = new Color[n * n];
            float h = (n - 1) * 0.5f;
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = (x - h) / h, dy = (y - h) / h;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float beamX = Mathf.Clamp01(1f - Mathf.Abs(dy) * 9f) * Mathf.Clamp01(1f - r);
                    float beamY = Mathf.Clamp01(1f - Mathf.Abs(dx) * 9f) * Mathf.Clamp01(1f - r);
                    float core = Mathf.Clamp01(1f - r * 3.2f);
                    float a = Mathf.Max(Mathf.Max(beamX, beamY), core * core);
                    a *= a; // square the falloff so edges read as a crisp point, not a soft glow
                    px[y * n + x] = new Color(1f, 1f, 1f, a);
                }
            }
            sparkleTex.SetPixels(px);
            sparkleTex.Apply(false, true);
            return sparkleTex;
        }

        /// <summary>Gold/white star sparkles ringed around the crate at gameplay-visible size - each
        /// particle's own size and alpha pop up then back down over its short lifetime, so individually they
        /// blink on and off rather than reading as one steady glow shell.</summary>
        static void BuildTwinkles(Transform root)
        {
            var go = new GameObject("Twinkles");
            go.transform.SetParent(root, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.prewarm = true; // ring is fully populated on the first frame, not fading in
            main.playOnAwake = false;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.0f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.10f, 0.24f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.82f, 0.3f), Color.white);
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = 28; // headroom above rate(16) * max lifetime(1.0s) = 16
            var em = ps.emission;
            em.enabled = true;
            em.rateOverTime = 16f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, 8, 8, 1, 0f) }); // ring is populated the instant it plays
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Donut; // ring, not a filled box around the mesh
            shape.radius = 1.05f;
            shape.donutRadius = 0.15f; // spawns across radius 0.9-1.2m
            shape.rotation = new Vector3(90f, 0f, 0f); // Unity's donut lies in local XY by default; tip it flat into XZ so the ring wraps the box instead of standing up through it
            shape.position = new Vector3(0, ModelTargetHeight * 0.5f, 0); // ring at box mid-height
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(1f, 0.65f), new GradientAlphaKey(0f, 0.85f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            // Pop up fast, hold at full size for half the life (so a still almost always catches it lit), then fade off.
            var sizeCurve = new AnimationCurve(
                new Keyframe(0f, 0f), new Keyframe(0.15f, 1f), new Keyframe(0.65f, 1f), new Keyframe(0.85f, 0f), new Keyframe(1f, 0f));
            sol.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            Effects.PrepareRenderer(renderer, TwinkleMaterial());
            renderer.maxParticleSize = 1.5f; // don't let the viewport clamp these back down
            ps.Play(true);
            Debug.Log($"[CRATE] twinkles playing={ps.isPlaying} count={ps.particleCount}");
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (flash > 0) flash -= dt;

            visual.Rotate(0, SpinSpeed * dt, 0, Space.Self);
            visual.localPosition = new Vector3(0, Mathf.Sin(Time.time * BobSpeed + bobPhase) * BobAmplitude, 0);
        }

        protected override void OnHit(bool fromBullet, float amount) { hpLabel.text = Mathf.Max(0, Mathf.CeilToInt(hp)).ToString(); }

        protected override void Die()
        {
            AudioManager.I?.Play(Sfx.CrateOpen);
            Effects.Burst(transform.position + Vector3.up * 0.8f, 24, Palette.Orange, 5f);
            GameManager.I.Squad.Shooter.GiveWeapon(weapon, duration);
            Haptics.Success();
            Destroy(gameObject);
        }
    }
}
