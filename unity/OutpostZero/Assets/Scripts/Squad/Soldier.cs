using System.Collections;
using UnityEngine;

namespace OutpostZero
{
    /// <summary>One squad member (rigged Meshy body, primitive-body fallback). Lerps toward its formation slot.</summary>
    public class Soldier : MonoBehaviour
    {
        public Transform Muzzle => weapon != null && weapon.Muzzle != null ? weapon.Muzzle : transform;
        public bool Dying { get; private set; }
        SoldierAvatar avatar;
        WeaponVisual weapon;
        float bobSeed;
        float smoothVelZ;

        public static Soldier Create(Transform parent)
        {
            var go = new GameObject("Soldier"); go.transform.SetParent(parent, false);
            var s = go.AddComponent<Soldier>();
            s.avatar = SoldierAvatar.Build(go.transform);
            s.weapon = s.avatar.Weapon;
            s.bobSeed = Random.value * 10f;
            // Starts in Running on the very first frame (never Idle) so a fresh recruit easing into its
            // slot already reads as moving instead of standing still until the next Tick call.
            s.avatar.Tick(true);
            return s;
        }

        public void ShowWeapon(WeaponType type) { if (weapon != null) weapon.Show(type); }

        public void Tick(Vector3 slot, bool moving, float dt, float lean, float hw)
        {
            // Rigid formation on x: snaps straight to its slot every frame, the same direct-mapped steering
            // Rook himself now uses (SquadController.Update), so the whole pack pans in lockstep with no
            // per-soldier lateral lag/overshoot. Z keeps a short SmoothDamp catch-up - the only axis that
            // still needs easing, so a freshly spawned recruit can visibly close its spawn offset into the
            // slot instead of popping straight there.
            const float zCatchUpTime = 0.16f;
            var p = transform.position;
            p.x = Mathf.Clamp(slot.x, -hw, hw);
            p.z = Mathf.SmoothDamp(p.z, slot.z, ref smoothVelZ, zCatchUpTime);
            // The rigged model plays its own Running clip, so the old procedural hop (added on top of every
            // frame's pose) doubled up with the clip's own motion; the primitive fallback has no locomotion
            // animation of its own, so it still gets the bob.
            bool rigged = avatar != null && avatar.IsRigged;
            float bob = moving && !rigged ? Mathf.Abs(Mathf.Sin(Time.time * 10f + bobSeed * 0.3f)) * 0.06f : 0f;
            p.y = bob;
            transform.position = p;
            transform.rotation = Quaternion.Euler(bob * 60f, 0f, lean * 0.65f);
            if (weapon != null) weapon.Tick(dt);
            if (avatar != null) avatar.Tick(moving);
        }

        /// <summary>Short, snappy knockback-and-shrink instead of vanishing instantly or ragdolling away
        /// for a long high flight - reads as a quick "pop" within about a third of a second.</summary>
        public void Kill()
        {
            if (Dying) return;
            Dying = true;
            StartCoroutine(DeathPop());
        }

        IEnumerator DeathPop()
        {
            const float duration = 0.32f;
            Vector3 startScale = transform.localScale;
            Vector3 startPos = transform.position;
            Vector3 kick = new Vector3(Random.Range(-0.7f, 0.7f), 1.8f, -0.5f);
            float t = 0f;
            while (t < duration)
            {
                t += Time.deltaTime;
                float u = Mathf.Clamp01(t / duration);
                transform.localScale = startScale * (1f - u);
                transform.position = startPos + kick * u;
                yield return null;
            }
            Destroy(gameObject);
        }
    }
}
