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
        Renderer[] bodyRenderers;
        float bobPhase;
        static readonly MaterialPropertyBlock glowBlock = new MaterialPropertyBlock();
        static readonly Color GlowColor = new Color(1f, 0.82f, 0.25f);

        // Gameplay height for the gift box, independent of the Meshy source's native ~1.86m - same
        // defensive-normalize approach as RewardBarrel.ModelTargetHeight, just a shorter pickup silhouette.
        const float ModelTargetHeight = 1.4f;
        const float SpinSpeed = 90f; // deg/s around Y
        const float BobAmplitude = 0.08f, BobSpeed = 2.2f;
        const float PulseSpeed = 3f;

        public static WeaponCrate Create(Transform parent, CrateDef def, float duration)
        {
            var go = new GameObject("Crate_" + def.weapon); go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(def.x, 0, def.distance);
            var c = go.AddComponent<WeaponCrate>();
            c.weapon = def.weapon; c.duration = duration; c.maxHp = c.hp = def.hp; c.hitRadius = 0.75f;
            c.bobPhase = Random.Range(0f, Mathf.PI * 2f);
            c.visual = new GameObject("Visual").transform; c.visual.SetParent(go.transform, false);
            c.ApplyModel(c.visual);
            Prims.Label3D(go.transform, WeaponDef.Get(def.weapon).label, new Vector3(0, 1.9f, 0), 0.5f, Palette.Orange);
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
            bodyRenderers = renderers;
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
            modelMat.EnableKeyword("_EMISSION"); // base color stays black; the per-instance glow pulse below drives it
            modelMat.enableInstancing = true;
            return modelMat;
        }

        void BuildPrimitive(Transform root)
        {
            var bodyMatLocal = Prims.Mat(new Color(0.1f, 0.44f, 0.46f), true);  // teal
            var trimMatLocal = Prims.Mat(new Color(0.95f, 0.78f, 0.25f), true); // gold
            trimMatLocal.EnableKeyword("_EMISSION");

            float h = ModelTargetHeight;
            Prims.Part(PrimitiveType.Cube, root, new Vector3(0, h * 0.5f, 0), new Vector3(h * 0.86f, h, h * 0.86f), bodyMatLocal);
            var ribbonX = Prims.Part(PrimitiveType.Cube, root, new Vector3(0, h * 0.5f, 0), new Vector3(h * 0.94f, h * 0.16f, h * 0.22f), trimMatLocal);
            var ribbonZ = Prims.Part(PrimitiveType.Cube, root, new Vector3(0, h * 0.5f, 0), new Vector3(h * 0.22f, h * 0.16f, h * 0.94f), trimMatLocal);
            var bow = Prims.Part(PrimitiveType.Cube, root, new Vector3(0, h + 0.08f, 0), new Vector3(h * 0.24f, h * 0.16f, h * 0.24f), trimMatLocal);
            bodyRenderers = new[] { ribbonX.GetComponent<Renderer>(), ribbonZ.GetComponent<Renderer>(), bow.GetComponent<Renderer>() };
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (flash > 0) flash -= dt;

            visual.Rotate(0, SpinSpeed * dt, 0, Space.Self);
            visual.localPosition = new Vector3(0, Mathf.Sin(Time.time * BobSpeed + bobPhase) * BobAmplitude, 0);

            if (bodyRenderers != null)
            {
                float pulse = Mathf.Lerp(0.2f, 1f, 0.5f + 0.5f * Mathf.Sin(Time.time * PulseSpeed + bobPhase));
                glowBlock.Clear();
                glowBlock.SetColor("_EmissionColor", GlowColor * pulse);
                for (int i = 0; i < bodyRenderers.Length; i++) bodyRenderers[i].SetPropertyBlock(glowBlock);
            }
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
