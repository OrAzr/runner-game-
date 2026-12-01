using UnityEngine;

namespace OutpostZero
{
    /// <summary>World-space health bar floating above an enemy's head (zombies and the boss). Two unlit quads
    /// (dark back plate + coloured fill) billboarded to the camera every LateUpdate. Normal zombies only show
    /// it once they've taken damage (a full-health crowd would be 40+ bars of noise); the boss always shows
    /// his. Size is set in world metres and divided by the parent's lossyScale so a scaled primitive body
    /// doesn't stretch it.</summary>
    public class EnemyHealthBar : MonoBehaviour
    {
        Damageable owner;
        Transform fill;
        Renderer fillRend;
        float width, height;
        bool alwaysShow;
        GameObject root;
        static Material backMat, fillMat, lowMat;

        public static EnemyHealthBar Attach(Damageable owner, float headHeight, float width, float height, bool alwaysShow)
        {
            var go = new GameObject("HealthBar");
            go.transform.SetParent(owner.transform, false);
            var bar = go.AddComponent<EnemyHealthBar>();
            bar.owner = owner; bar.width = width; bar.height = height; bar.alwaysShow = alwaysShow;
            bar.root = go;
            bar.Build(headHeight);
            return bar;
        }

        void Build(float headHeight)
        {
            if (backMat == null)
            {
                backMat = Prims.Unlit(new Color(0f, 0f, 0f, 1f));
                fillMat = Prims.Unlit(new Color(0.35f, 0.9f, 0.3f));
                lowMat = Prims.Unlit(new Color(0.95f, 0.25f, 0.2f));
            }
            // Positioned in world units: parent scale is compensated in LateUpdate.
            Prims.Part(PrimitiveType.Quad, transform, Vector3.zero, new Vector3(width + 0.06f, height + 0.06f, 1f), backMat);
            var f = Prims.Part(PrimitiveType.Quad, transform, new Vector3(-width / 2f, 0f, -0.01f), new Vector3(width, height, 1f), fillMat);
            // Pivot trick: parent the fill under a left-edge anchor so scaling X shrinks it toward the left.
            var anchor = new GameObject("Anchor").transform;
            anchor.SetParent(transform, false);
            anchor.localPosition = new Vector3(-width / 2f, 0f, -0.01f);
            f.transform.SetParent(anchor, false);
            f.transform.localPosition = new Vector3(width / 2f, 0f, 0f);
            f.transform.localScale = new Vector3(width, height, 1f);
            fill = anchor; fillRend = f.GetComponent<Renderer>();
            baseLocalY = headHeight;
            LateUpdate();
        }

        float baseLocalY;

        void LateUpdate()
        {
            if (owner == null) return;
            bool show = owner.Alive && (alwaysShow || owner.hp < owner.maxHp - 0.001f);
            if (root.activeSelf != show) root.SetActive(show);
            if (!show) return;
            var cam = Camera.main;
            // Pinned straight above the enemy's feet in world space, facing the camera, at a constant world size.
            var p = owner.transform.position;
            transform.position = new Vector3(p.x, p.y + baseLocalY, p.z);
            if (cam != null) transform.rotation = cam.transform.rotation;
            var ps = owner.transform.lossyScale;
            transform.localScale = new Vector3(1f / Mathf.Max(0.0001f, ps.x), 1f / Mathf.Max(0.0001f, ps.y), 1f / Mathf.Max(0.0001f, ps.z));
            float frac = Mathf.Clamp01(owner.hp / Mathf.Max(0.0001f, owner.maxHp));
            var s = fill.localScale; s.x = Mathf.Max(0.0001f, frac); fill.localScale = s;
            fillRend.sharedMaterial = frac < 0.3f ? lowMat : fillMat;
        }
    }
}
