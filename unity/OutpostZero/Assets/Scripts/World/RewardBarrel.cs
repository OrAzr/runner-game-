using UnityEngine;

namespace OutpostZero
{
    /// <summary>Shootable reward barrel (Last War style): extends Damageable so bullet hits and flame ticks
    /// already land on it via Projectile/AutoShooter the same way they do on a WeaponCrate or Zombie. Shot
    /// open, it pops `recruits` soldiers into the squad with a short flight-in arc. Left standing, running
    /// into it costs a few soldiers instead.</summary>
    public class RewardBarrel : Damageable
    {
        int recruits;
        Transform visual;
        TextMesh hpLabel, rewardLabel;
        bool resolved; // true once exploded (granted recruits) or bumped (contact penalty) - either way, inert
        float punch;
        float nextShakeAt;
        Renderer[] bodyRenderers;
        static readonly MaterialPropertyBlock hitBlock = new MaterialPropertyBlock();

        const float Height = 1.1f, Radius = 0.35f;

        public static RewardBarrel Create(Transform parent, BarrelDef def)
        {
            var go = new GameObject("Barrel_" + def.distance); go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(def.x, 0, def.distance);
            var b = go.AddComponent<RewardBarrel>();
            b.maxHp = b.hp = def.hp; b.recruits = def.recruits; b.hitRadius = 0.7f;
            b.visual = new GameObject("Visual").transform;
            b.visual.SetParent(go.transform, false);
            b.ApplyModel(b.visual);
            // Big, bright world-space HP number (updates every hit) with the recruit reward sitting just
            // under it, visible for the barrel's whole life.
            b.hpLabel = Prims.Label3D(go.transform, Mathf.Max(0, Mathf.CeilToInt(def.hp)).ToString(), new Vector3(0, 1.8f, 0), 0.62f, new Color(1f, 0.93f, 0.25f));
            b.rewardLabel = Prims.Label3D(go.transform, "+" + def.recruits, new Vector3(0, 1.38f, 0), 0.42f, new Color(0.4f, 1f, 0.42f));
            return b;
        }

        /// <summary>Visual hook: picks up the Meshy barrel model at Resources/Models/Barrel/barrel if it's
        /// present, normalizing its scale/position/rotation defensively (the raw FBX is nominally 1.2m tall,
        /// feet at y=0, but this never trusts that blindly) and wiring a runtime material off the sibling
        /// albedo/normal/metallic-smoothness PNGs. Builds the red/orange placeholder cylinder (steel bands +
        /// hazard stripe) under `root` instead if the model is missing.</summary>
        const float ModelTargetHeight = 1.2f;
        protected virtual void ApplyModel(Transform root)
        {
            var model = Resources.Load<GameObject>("Models/Barrel/barrel");
            if (model != null && BuildModel(root, model)) return;
            BuildPrimitive(root);
        }

        static Material modelMat;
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
                var size = bounds.Value.size;
                // Defensive against an FBX that imported lying on its side - a Y-up/-Z-forward export is
                // sometimes handed to Unity rotated so the barrel's long axis lands on X or Z instead of Y.
                if (size.y < size.x - 0.05f && size.y < size.z - 0.05f)
                {
                    go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
                    bounds = Prims.CombinedBounds(go.transform);
                    size = bounds.Value.size;
                }
                float height = Mathf.Max(0.01f, size.y);
                if (Mathf.Abs(height - ModelTargetHeight) > 0.05f)
                    go.transform.localScale *= ModelTargetHeight / height;
                bounds = Prims.CombinedBounds(go.transform);
                if (bounds.HasValue) go.transform.localPosition -= new Vector3(0, bounds.Value.min.y, 0);
            }

            var mat = ModelMaterial();
            bodyRenderers = renderers;
            for (int i = 0; i < renderers.Length; i++)
            {
                renderers[i].sharedMaterial = mat;
                NoShadow(renderers[i].gameObject);
            }
            return true;
        }

        static Material ModelMaterial()
        {
            if (modelMat != null) return modelMat;
            var shader = Prims.FindShader("Standard");
            modelMat = new Material(shader);
            var albedo = Resources.Load<Texture2D>("Models/Barrel/barrel");
            if (albedo != null) modelMat.mainTexture = albedo;
            var normal = Resources.Load<Texture2D>("Models/Barrel/barrel_n");
            if (normal != null && modelMat.HasProperty("_BumpMap"))
            {
                modelMat.SetTexture("_BumpMap", normal);
                modelMat.EnableKeyword("_NORMALMAP");
            }
            var ms = Resources.Load<Texture2D>("Models/Barrel/barrel_ms");
            if (ms != null && modelMat.HasProperty("_MetallicGlossMap"))
            {
                modelMat.SetTexture("_MetallicGlossMap", ms);
                modelMat.EnableKeyword("_METALLICGLOSSMAP");
                modelMat.SetFloat("_Metallic", 1f); // sample the map's own channel instead of tinting it down
            }
            modelMat.enableInstancing = true;
            return modelMat;
        }

        static Material bodyMat, bandMat, stripeMat, slatMat;
        void BuildPrimitive(Transform root)
        {
            if (bodyMat == null) bodyMat = Prims.Mat(new Color(0.74f, 0.16f, 0.09f));
            if (bandMat == null) bandMat = Prims.Mat(new Color(0.2f, 0.19f, 0.18f));
            if (stripeMat == null) stripeMat = Prims.Mat(new Color(0.95f, 0.8f, 0.1f));
            if (slatMat == null) slatMat = Prims.Mat(new Color(0.07f, 0.07f, 0.07f));

            var body = Prims.Part(PrimitiveType.Cylinder, root, new Vector3(0, Height * 0.5f, 0), new Vector3(Radius * 2f, Height * 0.5f, Radius * 2f), bodyMat);
            bodyRenderers = new[] { body.GetComponent<Renderer>() };
            NoShadow(body);
            NoShadow(Prims.Part(PrimitiveType.Cylinder, root, new Vector3(0, Height - 0.08f, 0), new Vector3(Radius * 2.06f, 0.05f, Radius * 2.06f), bandMat));
            NoShadow(Prims.Part(PrimitiveType.Cylinder, root, new Vector3(0, 0.08f, 0), new Vector3(Radius * 2.06f, 0.05f, Radius * 2.06f), bandMat));
            NoShadow(Prims.Part(PrimitiveType.Cylinder, root, new Vector3(0, Height * 0.5f, 0), new Vector3(Radius * 2.03f, 0.16f, Radius * 2.03f), stripeMat));
            // A handful of angled black slats over the yellow band hint at a hazard stripe without needing a
            // real decal texture.
            for (int i = 0; i < 6; i++)
            {
                var slat = Prims.Part(PrimitiveType.Cube, root, Vector3.zero, new Vector3(0.1f, 0.3f, Radius * 2.1f), slatMat);
                slat.transform.localPosition = new Vector3(0, Height * 0.5f, 0);
                slat.transform.localRotation = Quaternion.Euler(0, i * 60f, 35f);
                NoShadow(slat);
            }
        }

        static void NoShadow(GameObject go) { go.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; }

        void Update()
        {
            float dt = Time.deltaTime;
            if (flash > 0f) flash -= dt;
            if (bodyRenderers != null)
            {
                // Cleared (not just re-tinted to the base color) when not flashing, so this works for both
                // the primitive's single flat-color material and the model's multi-property Standard
                // material without needing to know the resting color either way.
                hitBlock.Clear();
                if (flash > 0f)
                {
                    var c = new Color(1f, 0.95f, 0.6f);
                    hitBlock.SetColor("_Color", c);
                    hitBlock.SetColor("_BaseColor", c);
                }
                for (int i = 0; i < bodyRenderers.Length; i++) bodyRenderers[i].SetPropertyBlock(hitBlock);
            }
            if (punch > 0f)
            {
                punch = Mathf.Max(0f, punch - dt * 6f);
                float s = 1f + punch * 0.5f;
                visual.localScale = new Vector3(s, s, s);
            }
            var gm = GameManager.I;
            if (resolved || gm == null || !Alive || !gm.IsPlaying) return;
            var squad = gm.Squad;
            if (squad != null && squad.TouchesBody(transform.position, hitRadius)) ContactPenalty(squad);
        }

        protected override void OnHit(bool fromBullet, float amount)
        {
            hpLabel.text = Mathf.Max(0, Mathf.CeilToInt(hp)).ToString();
            punch = 0.12f;
            if (!fromBullet) return;
            Haptics.ShotHit(); // already rate-limited
            if (Time.time >= nextShakeAt) { GameManager.I?.Shake(0.04f); nextShakeAt = Time.time + 0.1f; }
        }

        /// <summary>Running the squad straight into an unbroken barrel: a mild obstacle, not a hard wall - it
        /// costs a few soldiers and pops, but never grants recruits and never stops the squad's forward run.</summary>
        void ContactPenalty(SquadController squad)
        {
            resolved = true; Alive = false;
            GameManager.I.Unregister(this);
            squad.Lose(Mathf.Max(2, Mathf.CeilToInt(squad.Count * 0.05f)), "barrel");
            HideAndDestroy();
            Effects.Burst(transform.position + Vector3.up * 0.55f, 16, new Color(0.5f, 0.46f, 0.18f), 4.2f);
        }

        protected override void Die()
        {
            resolved = true;
            HideAndDestroy();
            Effects.Burst(transform.position + Vector3.up * 0.6f, 32, new Color(1f, 0.52f, 0.12f), 6f);
            Effects.Burst(transform.position + Vector3.up * 0.45f, 8, new Color(0.16f, 0.15f, 0.14f), 4f);
            GameManager.I.Shake(0.18f);
            Haptics.Medium();
            GameManager.I.Squad?.AddRecruits(recruits, transform.position + Vector3.up * 0.9f);
        }

        void HideAndDestroy()
        {
            visual.gameObject.SetActive(false);
            hpLabel.gameObject.SetActive(false);
            rewardLabel.gameObject.SetActive(false);
            Destroy(gameObject);
        }
    }
}
