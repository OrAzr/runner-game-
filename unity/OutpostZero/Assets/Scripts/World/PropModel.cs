using System.Collections.Generic;
using UnityEngine;

namespace OutpostZero
{
    /// <summary>Spawns a static Meshy roadside prop from Resources/Models/Props/&lt;name&gt;/&lt;name&gt;: one shared
    /// Standard material per model (albedo + normal + metallic-smoothness), no colliders or shadows, sitting on
    /// the ground with its footprint centred on `pos`. Returns null when the model is missing so callers can
    /// fall back to the primitive prop. The longest horizontal axis can be aligned to the road (+Z) so cars,
    /// buses and barricades run parallel to it before the caller's own yaw is applied.</summary>
    public static class PropModel
    {
        static readonly Dictionary<string, Material> mats = new Dictionary<string, Material>();
        static readonly Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>();

        public static Transform Spawn(Transform parent, string name, Vector3 pos, float yaw, bool alignLongAxisToZ)
        {
            string path = $"Models/Props/{name}/{name}";
            if (!prefabs.TryGetValue(path, out var prefab)) prefabs[path] = prefab = Resources.Load<GameObject>(path);
            if (prefab == null) return null;

            var holder = new GameObject(name).transform;
            holder.SetParent(parent, false);
            var model = Object.Instantiate(prefab, holder).transform;
            var rends = model.GetComponentsInChildren<MeshRenderer>();
            if (rends.Length == 0) { Object.Destroy(holder.gameObject); return null; }
            foreach (var c in model.GetComponentsInChildren<Collider>()) Object.Destroy(c);

            var mat = Material(path);
            foreach (var r in rends) { r.sharedMaterial = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false; }

            var b = Prims.CombinedBounds(model);
            if (b.HasValue)
            {
                if (alignLongAxisToZ && b.Value.size.x > b.Value.size.z) { model.localRotation = Quaternion.Euler(0, 90, 0); b = Prims.CombinedBounds(model); }
                // footprint centre on the holder's origin, base on the ground
                var c = b.Value.center; var min = b.Value.min;
                model.position -= new Vector3(c.x - holder.position.x, min.y - holder.position.y, c.z - holder.position.z);
            }
            holder.localPosition = pos;
            holder.localRotation = Quaternion.Euler(0, yaw, 0);
            return holder;
        }

        static Material Material(string path)
        {
            if (mats.TryGetValue(path, out var m) && m != null) return m;
            m = new Material(Prims.FindShader("Standard"));
            var albedo = Resources.Load<Texture2D>(path);
            if (albedo != null) m.mainTexture = albedo;
            var n = Resources.Load<Texture2D>(path + "_n");
            if (n != null && m.HasProperty("_BumpMap")) { m.SetTexture("_BumpMap", n); m.EnableKeyword("_NORMALMAP"); }
            // Rusty, burnt scrap: the Meshy metallic map reads near-black (no reflection probe in the level) and
            // glossy on mobile, so props use a mostly matte dielectric instead of the _ms map.
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.08f);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.18f);
            m.enableInstancing = true;
            mats[path] = m;
            return m;
        }
    }
}
