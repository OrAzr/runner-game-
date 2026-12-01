using System;
using UnityEngine;

namespace OutpostZero
{
    /// <summary>Procedural ruined-city roadside dressing built from primitives: broken barrier walls, rubble, rusted
    /// wrecks, ruined buildings (near + foggy skyline), watchtowers, billboards, sandbags, burning barrels, weeds and
    /// road cracks. Deterministic per theme.seed. Everything uses a small set of shared colour materials and is
    /// static-batched at the end, so the whole set costs only a handful of draw calls on a phone.
    /// Real Meshy models can later replace individual builders without touching LevelBuilder.</summary>
    public static class RoadsideProps
    {
        static readonly Color[] Concrete = {
            new Color(0.40f, 0.41f, 0.42f), new Color(0.33f, 0.34f, 0.35f), new Color(0.47f, 0.47f, 0.46f), new Color(0.28f, 0.29f, 0.31f) };
        static readonly Color[] Rust = {
            new Color(0.42f, 0.24f, 0.16f), new Color(0.34f, 0.32f, 0.30f), new Color(0.46f, 0.37f, 0.19f), new Color(0.23f, 0.29f, 0.33f) };
        static readonly Color[] Grass = {
            new Color(0.30f, 0.36f, 0.16f), new Color(0.40f, 0.42f, 0.20f), new Color(0.26f, 0.30f, 0.14f) };
        static readonly Color Dark = new Color(0.07f, 0.07f, 0.08f);
        static readonly Color Sand = new Color(0.55f, 0.47f, 0.32f);
        static readonly Color Steel = new Color(0.22f, 0.23f, 0.25f);

        static System.Random rng;
        static float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        static T Pick<T>(T[] arr) => arr[rng.Next(arr.Length)];

        public static void Build(Transform env, LevelConfig cfg, float len)
        {
            var theme = cfg.theme;
            rng = new System.Random(theme.seed);
            float hw = cfg.roadHalfWidth;
            var props = new GameObject("RoadsideProps").transform; props.SetParent(env, false);

            RoadWear(props, theme, hw, len);
            for (float z = -8; z < len; z += 9) foreach (var s in new[] { -1f, 1f }) EdgeSegment(props, theme, s, hw, z);
            if (!HasModels) for (float z = -4; z < len; z += 42f) Wreck(props, (rng.Next(2) * 2 - 1), hw, z + R(-8, 8));
            for (float z = 10; z < len; z += 26f) foreach (var s in new[] { -1f, 1f }) Building(props, s, R(14, 22), z + R(-6, 6) + (s > 0 ? 9 : 0), R(7, 13), R(8, 19), false);
            for (float z = 0; z < len + 40; z += 21f) foreach (var s in new[] { -1f, 1f }) Building(props, s, R(30, 52), z + R(-6, 6), R(9, 16), R(16, 34), true);
            for (float z = 60; z < len; z += 100f) Tower(props, (z % 200 < 100) ? -1 : 1, R(11, 14), z);
            for (float z = 95; z < len; z += 130f) Billboard(props, (z % 260 < 130) ? 1 : -1, R(10, 13), z);
            if (!HasModels) for (float z = 30; z < len; z += 55f) Sandbags(props, rng.Next(2) * 2 - 1, hw + R(1.6f, 2.6f), z + R(-5, 5));
            for (float z = 18; z < len; z += 58f) FireBarrel(props, rng.Next(2) * 2 - 1, hw + R(1.2f, 2.4f), z + R(-6, 6));
            Weeds(props, hw, len);

            // One-time merge of ~thousand primitives into a few meshes (shared materials), so mobile GPUs aren't drowned.
            StaticBatchingUtility.Combine(props.gameObject);

            // Meshy models go under their own root AFTER the combine: their meshes aren't read/write-enabled, so
            // they can't be statically batched (they share one material per model and instance cheaply anyway).
            var models = new GameObject("PropModels").transform; models.SetParent(env, false);
            ModelProps(models, hw, len);
        }

        static bool HasModels => Resources.Load<GameObject>("Models/Props/wrecked_car/wrecked_car") != null;

        // ---- Meshy models --------------------------------------------------------------------------------------

        /// <summary>Real wrecked cars/buses, checkpoint barricades, ruined buildings and toppled traffic lights along
        /// the road edge. Spawn order uses the level's own seeded rng so a level always looks the same.</summary>
        static void ModelProps(Transform root, float hw, float len)
        {
            // wrecks: mostly cars, an occasional bus, parked off the lane edge at a slight angle
            for (float z = -4; z < len; z += 42f)
            {
                float side = rng.Next(2) * 2 - 1, zz = z + R(-8, 8);
                bool bus = rng.NextDouble() < 0.25;
                float off = hw + (bus ? R(2.6f, 3.6f) : R(1.8f, 3.2f));
                PropModel.Spawn(root, bus ? "burnt_bus" : "wrecked_car", new Vector3(side * off, 0, zz), R(-30, 30) + (rng.Next(2) * 180), true);
            }
            // checkpoint barricades at the edge (replace the primitive sandbags)
            for (float z = 30; z < len; z += 70f)
            {
                float side = rng.Next(2) * 2 - 1;
                PropModel.Spawn(root, "checkpoint_barricade", new Vector3(side * (hw + R(2.4f, 3.4f)), 0, z + R(-5, 5)), R(-10, 10) + (rng.Next(2) * 180), true);
            }
            // traffic light wrecks, small detail between the big props
            for (float z = 48; z < len; z += 64f)
            {
                float side = rng.Next(2) * 2 - 1;
                PropModel.Spawn(root, "traffic_light_wreck", new Vector3(side * (hw + R(1.6f, 2.4f)), 0, z + R(-6, 6)), R(0, 360), false);
            }
            // a ruined building set piece now and then, well back from the road, facing it
            for (float z = 40; z < len; z += 90f)
            {
                float side = rng.Next(2) * 2 - 1;
                PropModel.Spawn(root, "ruined_building", new Vector3(side * (hw + R(10f, 14f)), 0, z + R(-8, 8)), side > 0 ? 90f : -90f, false);
            }
        }

        // ---- helpers -------------------------------------------------------------------------------------------

        static GameObject Add(Transform p, PrimitiveType t, Vector3 pos, Vector3 scale, Color c, Vector3? euler = null)
        {
            var go = Prims.Part(t, p, pos, scale, Prims.Mat(c));
            if (euler.HasValue) go.transform.localRotation = Quaternion.Euler(euler.Value);
            return go;
        }

        static Transform Group(Transform parent, string name, Vector3 pos, float yaw = 0f)
        {
            var g = new GameObject(name).transform; g.SetParent(parent, false);
            g.localPosition = pos; g.localRotation = Quaternion.Euler(0, yaw, 0);
            return g;
        }

        // ---- road ----------------------------------------------------------------------------------------------

        static void RoadWear(Transform p, LevelTheme theme, float hw, float len)
        {
            var patch = Color.Lerp(theme.road, Color.black, 0.35f);
            var light = Color.Lerp(theme.road, new Color(0.6f, 0.58f, 0.55f), 0.25f);
            var crack = Color.Lerp(theme.road, Color.black, 0.5f);
            for (float z = 4; z < len; z += 5.5f)
            {
                if (rng.NextDouble() < 0.4)
                    Add(p, PrimitiveType.Cube, new Vector3(R(-hw + 0.6f, hw - 0.6f), 0.004f, z + R(-2, 2)),
                        new Vector3(R(0.6f, 1.8f), 0.01f, R(0.6f, 2.0f)), rng.NextDouble() < 0.5 ? patch : light, new Vector3(0, R(0, 180), 0));
                if (rng.NextDouble() < 0.45)
                    for (int k = 0; k < 2; k++)
                        Add(p, PrimitiveType.Cube, new Vector3(R(-hw + 0.3f, hw - 0.3f), 0.007f, z + R(-2.5f, 2.5f)),
                            new Vector3(0.04f, 0.008f, R(0.6f, 1.8f)), crack, new Vector3(0, R(-35, 35), 0));
            }
        }

        static void EdgeSegment(Transform p, LevelTheme theme, float side, float hw, float z)
        {
            double roll = rng.NextDouble();
            float x = side * (hw + 0.9f);
            if (roll < 0.62)
            {
                float l = R(2.2f, 3.8f), h = R(0.35f, 0.95f);
                Add(p, PrimitiveType.Cube, new Vector3(x + R(-0.2f, 0.4f) * side, h / 2 - 0.05f, z + R(-1, 1)), new Vector3(0.55f, h, l),
                    Color.Lerp(theme.barrier, Pick(Concrete), 0.5f), new Vector3(R(-5, 7), R(-9, 9), R(-7, 7)));
                if (roll < 0.25) Rubble(p, new Vector3(x + side * R(0.2f, 0.9f), 0, z + R(-2, 2)), 0.8f);
            }
            else Rubble(p, new Vector3(x + side * R(0f, 1.5f), 0, z + R(-1.5f, 1.5f)), R(0.8f, 1.4f));
            if (rng.NextDouble() < 0.4) Rubble(p, new Vector3(side * (hw + R(2.2f, 5.5f)), 0, z + R(-3, 3)), R(0.9f, 1.6f));
        }

        static void Rubble(Transform p, Vector3 at, float size)
        {
            int n = rng.Next(5, 10);
            for (int i = 0; i < n; i++)
            {
                float s = R(0.18f, 0.7f) * size;
                Add(p, PrimitiveType.Cube, at + new Vector3(R(-1f, 1f) * size, s * 0.35f, R(-1f, 1f) * size),
                    new Vector3(s * R(0.8f, 1.8f), s * R(0.5f, 1.1f), s * R(0.8f, 1.8f)), Pick(Concrete), new Vector3(R(-30, 30), R(0, 180), R(-30, 30)));
            }
        }

        static void Weeds(Transform p, float hw, float len)
        {
            for (float z = -6; z < len; z += 3.1f)
                foreach (var s in new[] { -1f, 1f })
                {
                    if (rng.NextDouble() < 0.45) continue;
                    var at = new Vector3(s * (hw + R(0.7f, 7f)), 0, z + R(-1.5f, 1.5f));
                    var c = Pick(Grass);
                    for (int k = 0; k < 4; k++)
                        Add(p, PrimitiveType.Cube, at + new Vector3(R(-0.25f, 0.25f), 0.16f, R(-0.25f, 0.25f)),
                            new Vector3(0.05f, R(0.25f, 0.55f), 0.05f), c, new Vector3(R(-18, 18), R(0, 90), R(-18, 18)));
                }
        }

        // ---- big props -----------------------------------------------------------------------------------------

        static void Wreck(Transform p, float side, float hw, float z)
        {
            var g = Group(p, "Wreck", new Vector3(side * (hw + R(1.6f, 4.5f)), 0, z), R(-55, 55));
            var body = Pick(Rust);
            Add(g, PrimitiveType.Cube, new Vector3(0, 0.55f, 0), new Vector3(1.9f, 0.7f, 4.3f), body, new Vector3(0, 0, R(-4, 4)));
            Add(g, PrimitiveType.Cube, new Vector3(0, 1.1f, -0.2f), new Vector3(1.6f, 0.55f, 2.2f), Color.Lerp(body, Dark, 0.55f));
            Add(g, PrimitiveType.Cube, new Vector3(0, 1.4f, -0.2f), new Vector3(1.5f, 0.08f, 2.1f), Color.Lerp(body, Color.black, 0.25f), new Vector3(R(-3, 3), 0, R(-3, 3)));
            foreach (var wx in new[] { -0.95f, 0.95f })
                foreach (var wz in new[] { -1.35f, 1.35f })
                    if (rng.NextDouble() < 0.85) Add(g, PrimitiveType.Cylinder, new Vector3(wx, 0.34f, wz), new Vector3(0.68f, 0.12f, 0.68f), Dark, new Vector3(0, 0, 90));
            Rubble(g, new Vector3(R(-1.2f, 1.2f), 0, R(-2.5f, 2.5f)), 0.6f);
        }

        static void Building(Transform p, float side, float xOff, float z, float w, float h, bool far)
        {
            var g = Group(p, far ? "Skyline" : "Ruin", new Vector3(side * xOff, 0, z));
            float d = R(6, 10);
            Color baseCol = far ? Color.Lerp(Pick(Concrete), new Color(0.40f, 0.35f, 0.37f), 0.5f) : Pick(Concrete);
            Add(g, PrimitiveType.Cube, new Vector3(0, h / 2, 0), new Vector3(w, h, d), baseCol);
            // broken top: a lower stepped wing and a tilted slab
            Add(g, PrimitiveType.Cube, new Vector3(w * 0.25f, h + 0.9f, 0), new Vector3(w * 0.5f, 1.8f, d * R(0.5f, 0.9f)), Color.Lerp(baseCol, Color.black, 0.15f), new Vector3(0, 0, R(-8, 8)));
            Add(g, PrimitiveType.Cube, new Vector3(-w * 0.2f, h + 0.4f, d * 0.1f), new Vector3(w * 0.4f, 0.4f, d * 0.7f), baseCol, new Vector3(R(-14, 14), R(-10, 10), R(-22, 22)));
            if (far) return;
            // windows on the face toward the road
            float fx = -side * (w / 2 + 0.03f);
            int rows = Mathf.Max(2, (int)(h / 3f)), cols = Mathf.Max(2, (int)(d / 2.6f));
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    if (rng.NextDouble() < 0.18) continue;
                    Add(g, PrimitiveType.Cube, new Vector3(fx, 1.6f + r * 3f, -d / 2 + (c + 0.5f) * (d / cols)), new Vector3(0.1f, 1.5f, 1.2f), Dark);
                }
            Rubble(g, new Vector3(-side * (w / 2 + 1.2f), 0, R(-d / 2, d / 2)), 1.8f);
        }

        static void Tower(Transform p, float side, float xOff, float z)
        {
            var g = Group(p, "Watchtower", new Vector3(side * xOff, 0, z));
            var wood = new Color(0.30f, 0.23f, 0.17f);
            foreach (var lx in new[] { -1f, 1f }) foreach (var lz in new[] { -1f, 1f })
                Add(g, PrimitiveType.Cube, new Vector3(lx * 1.4f, 3.3f, lz * 1.4f), new Vector3(0.3f, 6.6f, 0.3f), wood, new Vector3(-lz * 3, 0, lx * 3));
            Add(g, PrimitiveType.Cube, new Vector3(0, 2.8f, 0), new Vector3(3f, 0.15f, 0.15f), wood, new Vector3(0, 45, 0));
            Add(g, PrimitiveType.Cube, new Vector3(0, 6.7f, 0), new Vector3(3.8f, 0.25f, 3.8f), wood);
            Add(g, PrimitiveType.Cube, new Vector3(0, 7.3f, 1.8f), new Vector3(3.8f, 1.0f, 0.12f), Color.Lerp(wood, Color.black, 0.2f));
            Add(g, PrimitiveType.Cube, new Vector3(0, 9.0f, 0), new Vector3(4.6f, 0.2f, 4.6f), Steel, new Vector3(R(-4, 4), 0, R(-6, 6)));
            foreach (var lx in new[] { -1.7f, 1.7f }) foreach (var lz in new[] { -1.7f, 1.7f })
                Add(g, PrimitiveType.Cube, new Vector3(lx, 7.9f, lz), new Vector3(0.15f, 2.4f, 0.15f), wood);
        }

        static void Billboard(Transform p, float side, float xOff, float z)
        {
            var g = Group(p, "Billboard", new Vector3(side * xOff, 0, z), R(-10, 10));
            foreach (var pz in new[] { -2.2f, 2.2f }) Add(g, PrimitiveType.Cube, new Vector3(0, 2.6f, pz), new Vector3(0.28f, 5.2f, 0.28f), Steel, new Vector3(R(-3, 3), 0, R(-3, 3)));
            var face = new Color[] { new Color(0.55f, 0.36f, 0.25f), new Color(0.28f, 0.40f, 0.50f), new Color(0.50f, 0.46f, 0.30f) };
            Add(g, PrimitiveType.Cube, new Vector3(0, 5.2f, 0), new Vector3(0.18f, 2.6f, 5.6f), Pick(face), new Vector3(R(-5, 5), 0, R(-8, 8)));
            Add(g, PrimitiveType.Cube, new Vector3(-side * 0.12f, 5.5f, R(-1, 1)), new Vector3(0.06f, 0.9f, R(1.5f, 3.5f)), new Color(0.82f, 0.78f, 0.68f));
        }

        static void Sandbags(Transform p, float side, float x, float z)
        {
            var g = Group(p, "Sandbags", new Vector3(side * x, 0, z), R(-12, 12));
            for (int layer = 0; layer < 2; layer++)
                for (int i = 0; i < 5 - layer; i++)
                    Add(g, PrimitiveType.Cube, new Vector3(0, 0.2f + layer * 0.34f, (i - 2f + layer * 0.5f) * 0.95f),
                        new Vector3(0.6f, 0.32f, 0.9f), Color.Lerp(Sand, Pick(Concrete), 0.2f), new Vector3(0, R(-8, 8), R(-4, 4)));
        }

        static void FireBarrel(Transform p, float side, float x, float z)
        {
            var g = Group(p, "FireBarrel", new Vector3(side * x, 0, z));
            Add(g, PrimitiveType.Cylinder, new Vector3(0, 0.45f, 0), new Vector3(0.6f, 0.45f, 0.6f), new Color(0.30f, 0.18f, 0.13f));
            var flame = Prims.Unlit(new Color(1f, 0.5f, 0.12f));
            var core = Prims.Unlit(new Color(1f, 0.85f, 0.35f));
            var f1 = Prims.Part(PrimitiveType.Cube, g, new Vector3(0, 1.15f, 0), new Vector3(0.38f, 0.55f, 0.38f), flame);
            f1.transform.localRotation = Quaternion.Euler(0, 45, 12);
            var f2 = Prims.Part(PrimitiveType.Cube, g, new Vector3(0.04f, 1.25f, 0), new Vector3(0.2f, 0.4f, 0.2f), core);
            f2.transform.localRotation = Quaternion.Euler(0, 20, -10);
        }
    }
}
