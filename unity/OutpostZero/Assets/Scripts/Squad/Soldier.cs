using System.Collections;
using UnityEngine;

namespace OutpostZero
{
    /// <summary>One squad member (rigged Meshy body, primitive-body fallback). Lerps toward its formation slot.</summary>
    public class Soldier : MonoBehaviour
    {
        public Transform Muzzle => weapon != null && weapon.Muzzle != null ? weapon.Muzzle : transform;
        public bool Dying { get; private set; }
        public bool Arriving { get; private set; }
        SoldierAvatar avatar;
        WeaponVisual weapon;
        float bobSeed;
        float smoothVelX, smoothVelZ;
        Vector3 arriveStart;
        float arriveT, arriveDuration;

        /// <summary>`index` is this soldier's slot position among the squad's visible bodies, used only as
        /// a cheap, stable stand-in for "far from the camera / low visual priority" - see SoldierAvatar.Build's
        /// LOD pass for soldiers past SquadController's dense-crowd threshold.</summary>
        public static Soldier Create(Transform parent, int index)
        {
            var go = new GameObject("Soldier"); go.transform.SetParent(parent, false);
            var s = go.AddComponent<Soldier>();
            s.avatar = SoldierAvatar.Build(go.transform, index);
            s.weapon = s.avatar.Weapon;
            s.bobSeed = Random.value * 10f;
            // Starts in Running on the very first frame (never Idle) so a fresh recruit easing into its
            // slot already reads as moving instead of standing still until the next Tick call.
            s.avatar.Tick(true);
            return s;
        }

        public void ShowWeapon(WeaponType type) { if (weapon != null) weapon.Show(type); }

        /// <summary>Flies this soldier from `start` into whatever formation slot Tick is given over
        /// `duration` seconds (a recruit popping out of a shot barrel - see World/RewardBarrel.cs) instead of
        /// snapping straight to its slot. Tick keeps re-aiming at the live slot every frame (not a fixed
        /// target captured here), so the arc still lands cleanly even if the formation reflows mid-flight.</summary>
        public void ArriveFrom(Vector3 start, float duration)
        {
            arriveStart = start;
            arriveDuration = Mathf.Max(0.01f, duration);
            arriveT = 0f;
            Arriving = true;
            transform.position = start;
            transform.rotation = Quaternion.LookRotation(Vector3.forward);
        }

        public void Tick(Vector3 slot, bool moving, float dt, float lean, float hw)
        {
            if (Arriving)
            {
                arriveT += dt;
                float u = Mathf.Clamp01(arriveT / arriveDuration);
                float ease = u * u * (3f - 2f * u);
                var arrivePos = Vector3.Lerp(arriveStart, slot, ease);
                arrivePos.y = Mathf.Sin(u * Mathf.PI) * 1.6f; // rises then settles into the slot
                transform.position = arrivePos;
                // Faces the squad's own heading (+Z) the whole way, never the slot direction - reads as
                // "falling in" rather than the recruit turning to look at where it's flying.
                transform.rotation = Quaternion.LookRotation(Vector3.forward);
                if (weapon != null) weapon.Tick(dt);
                if (avatar != null) avatar.Tick(true); // always Running mid-arc
                if (u >= 1f) { Arriving = false; smoothVelZ = 0f; }
                return;
            }
            // Converges onto its formation slot with a short SmoothDamp catch-up on both axes (not a rigid
            // snap) - outer soldiers naturally trail the leader a little instead of panning in lockstep,
            // which is what keeps a wide steer reading as a cohesive blob rather than a slab of bodies
            // moving as one rigid unit.
            const float CatchUpTime = 0.13f;
            var slotPos = transform.position;
            slotPos.x = Mathf.SmoothDamp(slotPos.x, Mathf.Clamp(slot.x, -hw, hw), ref smoothVelX, CatchUpTime);
            slotPos.z = Mathf.SmoothDamp(slotPos.z, slot.z, ref smoothVelZ, CatchUpTime);
            // The rigged model plays its own Running clip, so the old procedural hop (added on top of every
            // frame's pose) doubled up with the clip's own motion; the primitive fallback has no locomotion
            // animation of its own, so it still gets the bob.
            bool rigged = avatar != null && avatar.IsRigged;
            float bob = moving && !rigged ? Mathf.Abs(Mathf.Sin(Time.time * 10f + bobSeed * 0.3f)) * 0.06f : 0f;
            slotPos.y = bob;
            transform.position = slotPos;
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
