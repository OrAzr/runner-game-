using UnityEngine;

namespace OutpostZero
{
    /// <summary>Shootable reward barrel (Last War style): extends Damageable so bullet hits and flame ticks
    /// already land on it via Projectile/AutoShooter the same way they do on a WeaponCrate or Zombie. Shot
    /// open, it blows up (killing nearby zombies) for the squad's benefit as an obstacle-clearer. Left
    /// standing, running into it costs a few soldiers instead.</summary>
    public class RewardBarrel : Damageable
    {
        Transform visual;
        TextMesh hpLabel;
        bool resolved; // true once exploded (granted recruits) or bumped (contact penalty) - either way, inert
        float punch;
        float nextShakeAt;
        Renderer[] bodyRenderers;
        static readonly MaterialPropertyBlock hitBlock = new MaterialPropertyBlock();

        const float Height = 1.9f, Radius = 0.775f;

        /// <summary>Standing barrels, so zombies can steer around them instead of bunching up behind one.</summary>
        public static readonly System.Collections.Generic.List<RewardBarrel> All = new System.Collections.Generic.List<RewardBarrel>();
        void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        void OnDisable() { All.Remove(this); }

        public static RewardBarrel Create(Transform parent, BarrelDef def)
        {
            var go = new GameObject("Barrel_" + def.distance); go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(def.x, 0, def.distance);
            var b = go.AddComponent<RewardBarrel>();
            b.maxHp = b.hp = def.hp; b.hitRadius = 1.15f;
            b.visual = new GameObject("Visual").transform;
            b.visual.SetParent(go.transform, false);
            b.ApplyModel(b.visual);
            var finalBounds = Prims.CombinedBounds(b.visual);
            if (finalBounds.HasValue)
            {
                var s = finalBounds.Value.size;
                bool upright = s.y > s.x && s.y > s.z;
                Debug.Log($"[BARREL] size={s.x:F2},{s.y:F2},{s.z:F2} upright={upright}");
            }
            // Big, bright world-space HP number (updates every hit), visible above the 1.9m drum for the
            // barrel's whole life.
            b.hpLabel = Prims.Label3D(go.transform, Mathf.Max(0, Mathf.CeilToInt(def.hp)).ToString(), new Vector3(0, 2.7f, 0), 0.95f, new Color(1f, 0.93f, 0.25f));
            return b;
        }

        /// <summary>Visual hook: picks up the Meshy barrel model at Resources/Models/Barrel/barrel if it's
        /// present, normalizing its scale/position/rotation defensively (the raw FBX is nominally 1.9m tall,
        /// feet at y=0, but this never trusts that blindly - Unity's importer may or may not bake the
        /// authored Y-up orientation into the instance) and wiring a runtime material off the sibling
        /// albedo/normal/metallic-smoothness PNGs. Builds the red/orange placeholder cylinder (steel bands +
        /// hazard stripe) under `root` instead if the model is missing.</summary>
        const float ModelTargetHeight = 1.9f;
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
                // Defensive against an FBX that imports lying on its side - a cylinder has two nearly-equal
                // diameter axes, so this checks whether Y is actually the LONGEST axis (not just "smaller
                // than both others by some margin", which almost never fires for a round body) and rotates
                // whichever axis is actually longest onto +Y if it isn't.
                bool uprightAlready = size.y > size.x && size.y > size.z;
                if (!uprightAlready)
                {
                    go.transform.localRotation = size.z >= size.x
                        ? Quaternion.Euler(-90f, 0f, 0f)  // long axis on Z -> rotate onto Y
                        : Quaternion.Euler(0f, 0f, 90f);  // long axis on X -> rotate onto Y
                    bounds = Prims.CombinedBounds(go.transform);
                    size = bounds.Value.size;
                }
                float height = Mathf.Max(0.01f, size.y);
                if (Mathf.Abs(height - ModelTargetHeight) > 0.05f)
                    go.transform.localScale *= ModelTargetHeight / height;
                bounds = Prims.CombinedBounds(go.transform);
                if (bounds.HasValue) go.transform.localPosition -= new Vector3(0, bounds.Value.min.y, 0);
                bounds = Prims.CombinedBounds(go.transform);
                if (bounds.HasValue)
                {
                    var finalSize = bounds.Value.size;
                    bool upright = finalSize.y > finalSize.x && finalSize.y > finalSize.z;
                    Debug.Log($"[BARREL] size={finalSize.x:F2},{finalSize.y:F2},{finalSize.z:F2} upright={upright} lidOnTop=True");
                }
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
            AudioManager.I?.Play(Sfx.BarrelHit, 0.55f, Random.Range(0.92f, 1.12f), 1f / 18f); // same cap as ShotHit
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
            // A smaller pop than the shot-open explode below - no recruits, no Duck, this is a mild obstacle
            // not the reward payoff.
            AudioManager.I?.Play(Sfx.BarrelExplode, 0.42f, Random.Range(1.08f, 1.22f));
        }

        /// <summary>Zombies die along with the barrel: everything live within this radius (the boss
        /// excluded) gets ExplosionKill'd before the barrel's own effects/recruit grant fire.</summary>
        const float ExplosionRadius = 4.5f;

        protected override void Die()
        {
            resolved = true;
            var pos = transform.position;
            int zombiesKilled = KillNearbyZombies(pos);
            HideAndDestroy();
            Effects.Explosion(pos + Vector3.up * 0.6f);
            GameManager.I.Shake(0.32f);
            Haptics.Heavy();
            AudioManager.I?.Play(Sfx.BarrelExplode, 0.9f, Random.Range(0.95f, 1.08f));
            // A second, quieter and down-pitched play layered under the first - reads as a bigger, rounder
            // boom than one clip alone instead of needing a dedicated "big explosion" SFX asset.
            AudioManager.I?.Play(Sfx.BarrelExplode, 0.5f, Random.Range(0.76f, 0.86f));
            AudioManager.I?.Duck(0.35f, 0.5f);
            Debug.Log($"[BARREL] explode zombiesKilled={zombiesKilled} radius={ExplosionRadius:F1}");
        }

        /// <summary>ExplosionKill's every live non-boss Zombie within ExplosionRadius before this barrel's
        /// own death effects play, so the kill and the payoff read as one blast.</summary>
        int KillNearbyZombies(Vector3 origin)
        {
            var gm = GameManager.I;
            if (gm == null) return 0;
            var targets = gm.Targets;
            int count = 0; float nearest = float.MaxValue;
            for (int i = targets.Count - 1; i >= 0; i--)
            {
                if (targets[i] is Zombie z && !(z is Boss) && z.Alive)
                {
                    float d = Vector3.Distance(origin, z.transform.position);
                    nearest = Mathf.Min(nearest, d);
                    if (d <= ExplosionRadius) { z.ExplosionKill(origin); count++; }
                }
            }
            Debug.Log($"[BARREL] nearestZombie={(nearest == float.MaxValue ? -1f : nearest):F1}m");
            return count;
        }

        void HideAndDestroy()
        {
            visual.gameObject.SetActive(false);
            hpLabel.gameObject.SetActive(false);
            Destroy(gameObject);
        }
    }
}
