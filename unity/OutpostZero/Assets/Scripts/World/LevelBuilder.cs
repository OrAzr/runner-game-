using UnityEngine;

namespace OutpostZero
{
    /// <summary>Builds the sparse road scene and spawns gates, zombie groups and crates from a LevelConfig.</summary>
    public static class LevelBuilder
    {
        /// <summary>Zombies never spawn within BarrelClearance metres of a barrel: a body parked on or right
        /// behind a barrel gets shielded by it (bullets hit the barrel first) and bunches up against it. Any
        /// zombie that lands inside the radius is pushed straight back (+Z, away from the squad) until clear,
        /// so the barrel stays in front of the pack and its blast still reaches the nearest bodies.</summary>
        const float BarrelClearance = 2.2f;
        static Vector3 ClearOfBarrels(LevelConfig cfg, Vector3 pos)
        {
            for (int pass = 0; pass < 4; pass++)
            {
                bool moved = false;
                foreach (var b in cfg.barrels)
                {
                    var d = new Vector2(pos.x - b.x, pos.z - b.distance);
                    if (d.magnitude >= BarrelClearance) continue;
                    // push out along +Z so the pack shifts back behind the barrel, never onto the squad's side
                    pos.z = b.distance + Mathf.Sqrt(Mathf.Max(0f, BarrelClearance * BarrelClearance - d.x * d.x)) + 0.05f;
                    moved = true;
                }
                if (!moved) break;
            }
            return pos;
        }

        const float AsphaltTileMeters = 5f;

        /// <summary>Swaps the flat road colour for the tiling Grok asphalt texture (Resources/Textures/road_asphalt),
        /// tinted by the theme colour so levels keep their mood. Falls back to the flat colour if missing.</summary>
        static void ApplyAsphalt(GameObject road, float width, float length)
        {
            var tex = Resources.Load<Texture2D>("Textures/road_asphalt");
            var r = road.GetComponent<Renderer>();
            if (tex == null || r == null) return;
            var m = new Material(r.sharedMaterial);
            tex.wrapMode = TextureWrapMode.Repeat;
            var tint = m.color; m.color = Color.Lerp(Color.white, tint, 0.35f);
            m.mainTexture = tex;
            m.mainTextureScale = new Vector2(width / AsphaltTileMeters, length / AsphaltTileMeters);
            if (m.HasProperty("_BaseMap")) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", m.mainTextureScale); m.SetColor("_BaseColor", m.color); }
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.05f);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.05f);
            r.sharedMaterial = m;
        }

        public static void Build(LevelConfig cfg, Transform root)
        {
            float len = cfg.bossDistance + 80f, hw = cfg.roadHalfWidth;
            var env = new GameObject("Environment").transform; env.SetParent(root, false);

            var theme = cfg.theme ?? LevelTheme.Default();
            theme.Apply();
            var road = Prims.Box(env, new Vector3(0, -0.05f, len / 2 - 10), new Vector3(hw * 2 + 1, 0.1f, len + 60), theme.road);
            ApplyAsphalt(road, hw * 2 + 1, len + 60);
            var ground = Prims.Box(env, new Vector3(0, -0.12f, len / 2), new Vector3(200, 0.1f, len + 120), theme.ground);
            var lineM = Prims.Unlit(new Color(0.85f, 0.85f, 0.82f));
            foreach (var x in new[] { -hw, hw })
                Prims.Part(PrimitiveType.Cube, env, new Vector3(x, 0.005f, len / 2 - 10), new Vector3(0.15f, 0.01f, len + 60), lineM);
            var dashM = Prims.Unlit(new Color(0.85f, 0.65f, 0.19f));
            for (float z = -10; z < len; z += 6)
                Prims.Part(PrimitiveType.Cube, env, new Vector3(0, 0.006f, z), new Vector3(0.18f, 0.01f, 2.2f), dashM);
            if (theme.propSet == "ruined")
            {
                RoadsideProps.Build(env, cfg, len);
            }
            else
            {
                for (float z = -8; z < len; z += 9)
                    foreach (var s in new[] { -1f, 1f })
                        Prims.Box(env, new Vector3(s * (hw + 0.9f), 0.3f, z), new Vector3(0.5f, 0.6f, 3.2f), theme.barrier);
                for (int i = 0; i < 22; i++) // a few muted ruins far from the road
                {
                    float side = i % 2 == 1 ? 1 : -1, w = 3 + (i * 7 % 5), h = 2 + (i * 13 % 7);
                    Prims.Box(env, new Vector3(side * (16 + (i * 11 % 14)), h / 2, i * 22 + 10), new Vector3(w, h, 3 + (i * 3 % 4)), new Color(0.48f, 0.48f, 0.45f));
                }
            }

            var gates = new GameObject("Gates").transform; gates.SetParent(root, false);
            foreach (var g in cfg.gates) Gate.Create(gates, g, hw);

            var zs = new GameObject("Zombies").transform; zs.SetParent(root, false);
            foreach (var grp in cfg.zombies)
                for (int i = 0; i < grp.count; i++)
                {
                    float a = i * 2.4f, r = 0.7f * Mathf.Sqrt(i);
                    var pos = new Vector3(Mathf.Clamp(grp.x + Mathf.Cos(a) * r, -hw + 0.5f, hw - 0.5f), 0, grp.distance + Mathf.Sin(a) * r);
                    pos = ClearOfBarrels(cfg, pos);
                    Zombie.Create(zs, pos, grp.hp, 1f, grp.speed);
                }

            var crates = new GameObject("Crates").transform; crates.SetParent(root, false);
            foreach (var c in cfg.crates) WeaponCrate.Create(crates, c, cfg.pickupDuration);

            var barrels = new GameObject("Barrels").transform; barrels.SetParent(root, false);
            foreach (var b in cfg.barrels) RewardBarrel.Create(barrels, b);
        }
    }
}
