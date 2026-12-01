using System.Collections.Generic;
using UnityEngine;

namespace OutpostZero
{
    /// <summary>The squad: forward motion, steering, head count, formation, gate math, losses.
    /// Only up to MaxVisible bodies are spawned; the real count can be larger (shown on the label).</summary>
    [RequireComponent(typeof(SteeringInput))]
    public class SquadController : MonoBehaviour
    {
        // Caps rendered soldier bodies for performance/readability at big squad sizes; Count (and the
        // count-badge label, which reads Count directly) still tracks the true squad size above this.
        public const int MaxVisible = 120;
        // Matches TouchesBody's Rook contact reach; also used as the squad's forward extent for the boss
        // standoff math in Boss.cs (FrontZ below) so the two never drift apart.
        public const float RookBodyRadius = 0.9f;
        // Formation.Offset(0, ...) always places Rook at this fixed local z ahead of the squad root.
        const float RookFrontOffset = 0.15f;
        // Leader's steering follow time constant - SteeringInput.TargetX is the smoothing-free input;
        // this exponential is what actually turns it into smooth sliding motion (see Update).
        const float SteerTau = 0.07f;
        public int Count { get; private set; }
        public float Distance => transform.position.z;
        public float Radius => Formation.Radius(Mathf.Min(Count, MaxVisible), spacing);
        public HeroRook Rook { get; private set; }
        public AutoShooter Shooter { get; private set; }
        /// <summary>World z of the squad's frontmost point (Rook's body, including his contact reach) -
        /// what Boss.cs measures the standoff gap against instead of walking onto the pack's footprint.</summary>
        public float FrontZ => transform.position.z + RookFrontOffset + RookBodyRadius;

        readonly List<Soldier> soldiers = new List<Soldier>(); // index 0 unused (Rook)
        // Each shot-open RewardBarrel (see World/RewardBarrel.cs) queues one world-space start point per
        // recruit it grants; SpawnSoldier drains this before falling back to the normal spawn-behind-slot
        // position, so those bodies fly in from the barrel instead of just popping into formation.
        readonly Queue<Vector3> pendingArrivals = new Queue<Vector3>();
        const float ArriveDuration = 0.5f;
        LevelConfig level; SteeringInput input;
        float vx, lean;
        // Eased toward Formation.SpacingFor's target every frame (see Update) instead of snapping to it,
        // so a gate/wave that jumps Count doesn't yank the whole pack to a new spacing in one frame.
        float spacing;
        // Logged once per distinct visible count (not every frame) so QA can read off the actual
        // radius/coverage the formation settles at for a given squad size instead of guessing from the code.
        int loggedVis = -1;

        // Drives the run/idle animation off the squad's actual forward speed (not GameState) so it also
        // reads correctly once BossFight parks the squad's z in place (see the p.z line in Update) instead
        // of forcing Running/Run_and_Shoot while the squad visibly isn't moving. Smoothed so a single frame
        // of near-zero delta (e.g. clamped at bossDistance) doesn't flicker the pose, and hysteresis (two
        // thresholds, not one) stops it chattering right at the cutoff.
        float forwardSpeed;
        bool moving;
        const float MovingOnSpeed = 1f;
        const float MovingOffSpeed = 0.5f;

        public IReadOnlyList<Soldier> Soldiers => soldiers;

        public void Init(LevelConfig cfg)
        {
            level = cfg;
            input = gameObject.GetComponent<SteeringInput>() ?? gameObject.AddComponent<SteeringInput>();
            input.Init(cfg.roadHalfWidth);
            Rook = gameObject.AddComponent<HeroRook>(); Rook.Build();
            Shooter = gameObject.AddComponent<AutoShooter>(); Shooter.Init(this);
            ShowWeapon(WeaponType.AssaultRifle);
            Count = cfg.startCount;
            spacing = Formation.SpacingFor(Mathf.Min(Count, MaxVisible));
            transform.position = Vector3.zero;
        }

        void Update()
        {
            var gm = GameManager.I; float dt = Time.deltaTime;
            bool playing = gm != null && gm.IsPlaying;
            int vis = Mathf.Min(Count, MaxVisible);
            // Eases over roughly a second rather than snapping, so the pack visibly loosens/tightens as
            // Count changes instead of every soldier jumping to a new slot the instant a gate resolves.
            spacing = Mathf.Lerp(spacing, Formation.SpacingFor(vis), Mathf.Min(1f, dt * 1.2f));
            if (playing)
            {
                var p = transform.position;
                float prevZ = p.z;
                float prevX = p.x;
                if (gm.State == GameState.Running) p.z = Mathf.Min(level.bossDistance, p.z + level.runSpeed * Settings.SpeedMult * dt);
                // Margin scales with Rook's visual size (RookAvatar.GameplayScale) so his wider silhouette at
                // 2.5x still clears the road edge/gate posts instead of clipping through them at full steer.
                // The multiplier is bigger than his static bind-pose half-width: the Run_and_Shoot clip swings
                // his gun arm out to the side while running, and that reach was clipping through the barriers
                // even with the margin PR #13 tuned against the (arms-in) bind pose. Also floored against the
                // packed formation's own Radius (and, failing that, RookBodyRadius) - Rook's own reach alone
                // used to let a big, tightly-packed blob spill its trailing soldiers off the asphalt at a hard
                // steer, since only his body was ever kept clear of the edge.
                float edgeMargin = Mathf.Max(0.75f * RookAvatar.GameplayScale, RookBodyRadius, Radius);
                // Frame-rate-independent exponential follow onto SteeringInput's TargetX - no overshoot, no
                // velocity cap, no stepped jumps: a dropped touch-move frame just means TargetX didn't move,
                // not that x snaps to a stale delta. Clamped once at the road edge after the follow.
                p.x = Mathf.Lerp(p.x, input.TargetX, 1f - Mathf.Exp(-dt / SteerTau));
                p.x = Mathf.Clamp(p.x, -level.roadHalfWidth + edgeMargin, level.roadHalfWidth - edgeMargin);
                BlockOnBoss(gm, ref p, edgeMargin);
                // vx now carries this frame's actual lateral delta (not a smoothed desired-velocity) - it only
                // feeds the formation's lean/sway cosmetics (see Formation.Offset), never gates movement itself.
                vx = dt > 0.0001f ? (p.x - prevX) / dt : 0f;
                lean = Mathf.Lerp(lean, Mathf.Clamp(-vx * 3.2f, -18f, 18f), Mathf.Min(1f, dt * 9f));
                transform.position = p;
                float rawSpeed = dt > 0.0001f ? (p.z - prevZ) / dt : 0f;
                forwardSpeed = Mathf.Lerp(forwardSpeed, rawSpeed, Mathf.Min(1f, dt * 6f));
                moving = moving ? forwardSpeed > MovingOffSpeed : forwardSpeed > MovingOnSpeed;
            }
            else { forwardSpeed = 0f; moving = false; }
            SyncBodies(vis, moving, dt);
            Rook.Tick(dt, Radius, moving);
            // A squad-loss hit adds a quick backward pitch on top of the run pose (see RookAvatar.FlinchPitch)
            // instead of interrupting it, so Rook keeps running and shooting through the reaction.
            // Pitch is a small lean-into-the-run tilt (not the hunch fix - see HeroAnimator's Spine/Spine1
            // correction for that), dropped from 8 to 4 since it compounded with the clip's own forward
            // curve. Yaw turns Rook's whole visual body ~20 deg toward the camera (3/4 view: shows the
            // armor/backpack side instead of a flat back view) while he still reads as running forward -
            // cosmetic only, since fire direction (AutoShooter/Projectile) is always hardcoded world-forward
            // regardless of this transform's rotation, and there are no colliders on the visual body.
            if (Rook.Body) Rook.Body.localRotation = Quaternion.Euler((moving ? 4f : 2f) - Rook.HitFlinch * 22f, 20f, lean);
        }

        /// <summary>Keeps Rook's front point out of the boss's footprint circle - mainly matters while
        /// steering left/right past him once he's parked at his standoff distance (see Boss.StandoffZ),
        /// since the boss himself never walks the gap fully closed. Pushes along the circle normal only
        /// (never forward into the boss, never past the road edge already clamped above), so a squad that
        /// isn't actually overlapping the footprint is untouched.</summary>
        void BlockOnBoss(GameManager gm, ref Vector3 p, float edgeMargin)
        {
            var boss = gm.Boss;
            if (boss == null || !boss.Alive) return;
            boss.Footprint(out Vector2 center, out float radius);
            const float clearance = 0.2f;
            float combined = radius + RookBodyRadius + clearance;
            var front = new Vector2(p.x, p.z + RookFrontOffset);
            var delta = front - center;
            float dist = delta.magnitude;
            if (dist >= combined) return;
            Vector2 dir = dist > 0.0001f ? delta / dist : Vector2.down;
            Vector2 resolved = center + dir * combined;
            p.x = Mathf.Clamp(resolved.x, -level.roadHalfWidth + edgeMargin, level.roadHalfWidth - edgeMargin);
            p.z = Mathf.Min(p.z, resolved.y - RookFrontOffset);
        }

        void SyncBodies(int vis, bool moving, float dt)
        {
            if (vis != loggedVis)
            {
                loggedVis = vis;
                float roadWidth = level.roadHalfWidth * 2f;
                float radius = Formation.Radius(vis, Formation.SpacingFor(vis));
                float coveragePct = roadWidth > 0f ? radius * 2f / roadWidth * 100f : 0f;
                Debug.Log("[SQUAD] count=" + vis + " radius=" + radius.ToString("0.00") +
                    " roadWidth=" + roadWidth.ToString("0.0") + " coveragePct=" + coveragePct.ToString("0.0"));
            }
            while (soldiers.Count < Mathf.Max(1, vis)) soldiers.Add(soldiers.Count == 0 ? null : SpawnSoldier(soldiers.Count, vis));
            // Removed soldiers play a short death pop themselves (Soldier.Kill) rather than vanishing
            // instantly, so they're dropped from the formation list immediately but keep animating on their
            // own until the coroutine destroys them.
            for (int i = soldiers.Count - 1; i >= Mathf.Max(1, vis); i--) { if (soldiers[i]) soldiers[i].Kill(); soldiers.RemoveAt(i); }
            float hw = level.roadHalfWidth - 0.3f;
            float t = Time.time;
            for (int i = 1; i < soldiers.Count; i++)
            {
                var slot = transform.position + Formation.Offset(i, vis, vx, spacing, t);
                slot.x = Mathf.Clamp(slot.x, -hw, hw);
                soldiers[i].Tick(slot, moving, dt, lean, hw);
            }
            // The rigged model plays its own Run_and_Shoot cycle, so the old procedural hop (added on top of
            // every frame's pose) doubled up with the clip's own motion and read as a visible mid-air bounce;
            // the primitive fallback has no locomotion animation of its own, so it still gets the bob.
            float bob = moving && !Rook.IsRigged ? Mathf.Abs(Mathf.Sin(Time.time * 12f)) * 0.07f : 0f;
            Rook.Body.localPosition = Formation.Offset(0, vis, vx, spacing, t) + Vector3.up * bob;
            Rook.Body.gameObject.SetActive(Count > 0);
        }

        Soldier SpawnSoldier(int i, int vis)
        {
            var s = Soldier.Create(transform.parent, i);
            // Rank-and-file always carry the rifle - pickup weapons (flamethrower/shotgun) are Rook-only.
            s.ShowWeapon(WeaponType.AssaultRifle);
            // Face the squad's own heading immediately (yaw 0, same as Rook) instead of leaving the
            // default/last rotation in place - never eased, never a LookAt(Rook), so a recruit never reads
            // as standing with its back to him before snapping around.
            s.transform.rotation = transform.rotation;
            if (pendingArrivals.Count > 0) s.ArriveFrom(pendingArrivals.Dequeue(), ArriveDuration);
            else s.transform.position = transform.position + Formation.Offset(i, vis, vx, spacing, Time.time) + Vector3.back * 1.8f;
            return s;
        }

        /// <summary>Rook only - rank-and-file soldiers always show the assault rifle (see SpawnSoldier) so a
        /// flamethrower/shotgun pickup never visually propagates to the whole squad.</summary>
        public void ShowWeapon(WeaponType type)
        {
            if (Rook != null) Rook.ShowWeapon(type);
        }

        /// <summary>Muzzle positions of visible bodies (Rook first).</summary>
        public Vector3 MuzzleOf(int i)
        {
            if (i <= 0 || i >= soldiers.Count || soldiers[i] == null)
                return Rook != null && Rook.Muzzle != null ? Rook.Muzzle.position : transform.position + new Vector3(0.2f, 0.9f, 0.8f);
            return soldiers[i].Muzzle.position;
        }

        public void ApplyGate(GateOp op)
        {
            int before = Count;
            Count = Mathf.Clamp(op.Apply(Count), 0, level.squadCap);
            if (Count > before) Haptics.Success(); else if (Count < before) Haptics.Warning();
            ResolveGate(op.Text, before, op.Good);
        }

        public void ApplyCounter(int delta)
        {
            int before = Count;
            Count = Mathf.Clamp(Count + delta, 0, level.squadCap);
            ResolveGate(GateOp.Format(delta), before, delta >= 0);
        }

        // Short combo on back-to-back barrel pops (reset once RecruitComboWindow passes with no new join) -
        // each consecutive join raises the next RecruitJoin's pitch a little instead of always playing flat.
        int recruitCombo;
        float recruitComboExpireAt;
        const float RecruitComboWindow = 1.5f;
        const int RecruitComboMax = 6;

        /// <summary>Grants n recruits from a shot-open RewardBarrel at world position `from`: Count grows
        /// (clamped to squadCap) same as a gate, but every recruit that will actually get a rendered body
        /// (i.e. still within MaxVisible) flies in from `from` over ArriveDuration instead of popping
        /// straight into its slot - see SpawnSoldier/pendingArrivals.</summary>
        public void AddRecruits(int n, Vector3 from)
        {
            if (n <= 0) return;
            int before = Count;
            Count = Mathf.Clamp(Count + n, 0, level.squadCap);
            int visBefore = Mathf.Min(before, MaxVisible);
            int visAfter = Mathf.Min(Count, MaxVisible);
            for (int k = visBefore; k < visAfter; k++) pendingArrivals.Enqueue(from);
            float now = Time.unscaledTime;
            recruitCombo = now <= recruitComboExpireAt ? Mathf.Min(recruitCombo + 1, RecruitComboMax) : 0;
            recruitComboExpireAt = now + RecruitComboWindow;
            AudioManager.I?.Play(Sfx.RecruitJoin, 0.8f, 1f + recruitCombo * 0.05f);
        }

        void ResolveGate(string text, int before, bool good)
        {
            AudioManager.I?.Play(good ? Sfx.GateGood : Sfx.GateBad, good ? 0.95f : 0.8f);
            GameUI.I?.Popup(text, Count >= before);
            Effects.Burst(transform.position + Vector3.up * 1.3f, good ? 16 : 10, good ? new Color(0.56f, 0.78f, 1f) : new Color(1f, 0.42f, 0.33f), 5f);
            GameManager.I.Shake(good ? 0.2f : 0.32f);
            if (Count <= 0) GameManager.I.EndRun(false);
        }

        /// <summary>Loses n soldiers. With `near` set (boss slam/lunge impacts) the bodies closest to that
        /// ground point are the ones that die, with their usual death pop, instead of the tail of the
        /// formation - otherwise the deaths happen at the back of the pack, nowhere near the boss's hit, and
        /// the attack doesn't read as hurting anyone.</summary>
        public void Lose(int n, string reason, Vector3? near = null)
        {
            if (n <= 0) return;
            int visBefore = Mathf.Min(Count, MaxVisible);
            Count = Mathf.Max(0, Count - n);
            if (near.HasValue) KillNearest(near.Value, visBefore - Mathf.Min(Count, MaxVisible));
            AudioManager.I?.Play(Sfx.SoldierLost, 0.75f, 1f, 0.06f);
            AudioManager.I?.Play(Sfx.SquadHit, 0.7f, Random.Range(0.92f, 1.08f), 0.15f);
            GameManager.I.Shake(reason == "zombie" ? 0.12f : 0.15f);
            Rook.PlayHitReaction();
            if (n <= 2) Haptics.Medium(); else Haptics.Heavy();
            Debug.Log("[SQUAD] lose n=" + n + " reason=" + reason + " count=" + Count);
            if (Count <= 0) { Rook.PlayDeath(); GameManager.I.EndRun(false); }
        }

        /// <summary>Kills `k` live soldiers (never Rook, slot 0) nearest `point` on the ground plane and drops
        /// them from the formation list; SyncBodies then finds the list already the right size, so nothing
        /// is also trimmed from the tail.</summary>
        void KillNearest(Vector3 point, int k)
        {
            var p2 = new Vector2(point.x, point.z);
            for (; k > 0 && soldiers.Count > 1; k--)
            {
                int best = -1; float bestD = float.MaxValue;
                for (int i = 1; i < soldiers.Count; i++)
                {
                    var s = soldiers[i]; if (s == null) continue;
                    var sp = s.transform.position;
                    float d = (new Vector2(sp.x, sp.z) - p2).sqrMagnitude;
                    if (d < bestD) { bestD = d; best = i; }
                }
                if (best < 0) break;
                soldiers[best].Kill();
                soldiers.RemoveAt(best);
            }
        }

        /// <summary>True only when worldPos is actually within reach of a rendered body (Rook or a live
        /// soldier) - not the formation's enclosing circle, which is centered ahead of Rook and much bigger
        /// than any individual body, so using it for contact let zombies/the boss "hit" empty air.</summary>
        public bool TouchesBody(Vector3 worldPos, float extraReach)
        {
            var p2 = new Vector2(worldPos.x, worldPos.z);
            if (Rook.Body != null && Rook.Body.gameObject.activeSelf)
            {
                var bp = Rook.Body.position;
                if (Vector2.Distance(p2, new Vector2(bp.x, bp.z)) < RookBodyRadius + extraReach) return true;
            }
            for (int i = 1; i < soldiers.Count; i++)
            {
                var s = soldiers[i];
                if (s == null || s.Dying) continue;
                var sp = s.transform.position;
                if (Vector2.Distance(p2, new Vector2(sp.x, sp.z)) < Formation.BodyWidth + extraReach) return true;
            }
            return false;
        }

        /// <summary>How many rendered bodies (Rook plus live soldiers) actually sit within `radius` of
        /// `point` - used by Boss's slam/lunge impact so its bonus damage reflects real positions instead of
        /// just the squad-root x and the formation's own (much larger) enclosing radius.</summary>
        public int CountBodiesNear(Vector3 point, float radius)
        {
            var p2 = new Vector2(point.x, point.z);
            int n = 0;
            if (Rook.Body != null && Rook.Body.gameObject.activeSelf)
            {
                var bp = Rook.Body.position;
                if (Vector2.Distance(p2, new Vector2(bp.x, bp.z)) <= radius) n++;
            }
            for (int i = 1; i < soldiers.Count; i++)
            {
                var s = soldiers[i];
                if (s == null || s.Dying) continue;
                var sp = s.transform.position;
                if (Vector2.Distance(p2, new Vector2(sp.x, sp.z)) <= radius) n++;
            }
            return n;
        }
    }
}
