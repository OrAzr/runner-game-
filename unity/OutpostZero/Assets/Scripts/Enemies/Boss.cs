using System.Collections;
using UnityEngine;

namespace OutpostZero
{
    /// <summary>End-of-run brute. Big HP bar; walks down the road and devours soldiers on contact.</summary>
    public class Boss : Zombie
    {
        float speed, roarTimer = 6f, fightStart;

        // The old hitRadius (1.6) was tuned against the boss's old ~5.12m height (BaseHeight * the legacy
        // 3.2 scale passed to Build below); grown by the same ratio so reach keeps pace with the new,
        // taller BossTargetHeight instead of leaving the boss under-reaching its own rendered body.
        const float LegacyHeight = BaseHeight * 3.2f;
        const float LegacyHitRadius = 1.6f;
        const float HitRadius = LegacyHitRadius * (BossTargetHeight / LegacyHeight); // ~2.1

        // Walking clip speed estimate: the Meshy source body is life-size (~1.72m) and its Walking clip
        // bakes in its own ground speed at that size; scaling the body up to BossTargetHeight scales the
        // clip's travel distance by the same factor, so the clip's effective ground speed scales with it
        // too. WalkClipGroundSpeedAtSource is a rough eyeballed estimate of that baked speed at 1.72m -
        // tune this if the tester's playtest shows feet sliding.
        const float SourceModelHeight = 1.72f;
        const float WalkClipGroundSpeedAtSource = 1.4f;
        const float WalkClipSpeed = WalkClipGroundSpeedAtSource * (BossTargetHeight / SourceModelHeight);
        const float MinWalkMultiplier = 0.6f, MaxWalkMultiplier = 2.5f;

        // Intro scream: plays once, the first time the boss reaches melee range, before any slams.
        const float ScreamSpeedMultiplier = 1.5f;
        const float ScreamClipLength = 2.8f; // authored Zombie_Scream length (seconds) at 1x
        const float ScreamDuration = ScreamClipLength / ScreamSpeedMultiplier; // ~1.9s

        // Slam cadence: TriggerOnce plays the clip at ~1.76x, so its 3.0s authored length takes exactly the
        // same ~1.7s as the cadence itself - no idle gap and no overlap between one slam's end and the next
        // one's start. The impact (damage/effects) lands at ImpactDelay seconds into that window, matching
        // the clip's own ~1.8s (authored) impact frame at the new speed.
        const float SlamSpeedMultiplier = 3.0f / 1.7f; // ~1.76x, shortened from the old 1.2x/2.5s cadence
        const float SlamClipLength = 3.0f; // authored Charged_Ground_Slam length (seconds) at 1x
        const float SlamCadence = SlamClipLength / SlamSpeedMultiplier; // ~1.7s
        const float SlamImpactClipTime = 1.8f; // authored impact frame time, unchanged by speed
        const float ImpactDelay = SlamImpactClipTime / SlamSpeedMultiplier; // ~1.02s

        // Second mid-fight attack, alternating with the slam (slam, lunge, slam, ...) on the same cadence
        // timer so the boss is never standing idle between slams. Telegraphed with the same fist glow as
        // the slam, just shorter, then a quick forward-and-back step instead of a full clip-length wind-up.
        const float LungeTelegraph = 0.3f;
        const float LungeStepOut = 0.45f;
        const float LungeStepBack = 0.4f;
        const float LungeDuration = LungeTelegraph + LungeStepOut + LungeStepBack;
        // Never let the lunge close the gap past this - still clearly in front of the squad's footprint,
        // not walking onto it. This is also the lunge's actual forward travel (StandoffZ - LungeMinGap),
        // so StartLunge's Mathf.Max below is a no-op today but keeps the floor authoritative if either
        // constant gets retuned later.
        const float LungeMinGap = StandoffZ - 1.5f;
        const float LungeDistance = StandoffZ - LungeMinGap; // 1.5m forward from standoff
        const float LungeRunSpeedMultiplier = 1.5f;

        // Both the slam and the lunge deal the same impact formula: a guaranteed base loss plus whatever
        // extra bodies are actually standing inside the impact point's blast radius. The old formula
        // (count*0.027, min 1) rounded a mid-size squad's loss down to a single soldier - device feedback
        // was "he swings and nobody dies" - and its hit test (squad-root x vs hitRadius+squad.Radius) could
        // miss entirely if the boss/squad were slightly misaligned. This always lands the base loss once an
        // impact fires (the mandatory standoff below guarantees the squad is in range by then) and only
        // gates the bonus radius-based loss on actual soldier/Rook positions.
        const float ImpactDamageFraction = 0.12f; // ~12%, within the 8-15% band
        const int ImpactMinLossSmallSquad = 2;
        const int ImpactMinLossNormal = 3;
        const int SmallSquadThreshold = 15;
        const float ImpactRadius = 3.5f;

        static int ImpactLoss(int count)
        {
            int min = count <= SmallSquadThreshold ? ImpactMinLossSmallSquad : ImpactMinLossNormal;
            return Mathf.Max(min, Mathf.CeilToInt(count * ImpactDamageFraction));
        }

        // How close the boss stops in front of the squad instead of walking onto its footprint - his
        // 6.84m height means his slam reach covers about this far. The slam's in-range/impact-damage tests
        // use this same standoff gap (plus a lateral check) rather than TouchesBody against his own
        // footprint, so damage can still land from the standoff distance.
        const float StandoffZ = 5.0f;

        bool hasScreamed;
        float screamTimer;
        float slamCadenceTimer;
        float slamImpactTimer = -1f; // -1 when no slam impact is pending
        bool slamNext = true; // alternates slam/lunge each time the cadence fires
        float lungeT = -1f; // -1 when no lunge is in progress
        float lungeFromZ, lungeToZ;
        bool lungeHit;

        // Hand bones for the slam wind-up telegraph glow (ImpactFx) - found once at Init, null for the
        // primitive fallback body.
        Transform leftHandBone, rightHandBone;

        // "Boss hit by our bullet" feedback (Light), rate-limited the same way Haptics.ShotHit is so a
        // big squad's volume of fire doesn't read as one continuous buzz.
        const float BossHitHapticInterval = 1f / 18f;
        float nextBossHitHapticAt;

        // Purely visual hit feedback: offsets the rigged model's own child transform, never the Boss root,
        // so a crowd of bullets can't push the boss's actual gameplay position (and thus his approach speed)
        // backward - that was the bug the tester caught (root crept away from the squad over a long fight).
        Transform modelRoot;
        float recoil, recoilVelocity;
        const float RecoilPerHit = 0.06f;
        const float RecoilMax = 0.3f;
        const float RecoilSmoothTime = 0.15f;

        // Camera shake on crossing a 10%-of-max-HP bucket (item 5) - hpTenth starts at 10 (full health) and
        // only ever counts down, so this fires once per threshold crossed rather than once per hit.
        int hpTenth = 10;
        const float HpThresholdShake = 0.15f;

        protected override string ResourcePath => "Models/Boss/boss";
        protected override bool IsBossModel => true;

        public void Init(float hpValue, float walkSpeed)
        {
            Build(3.2f);
            // Floor the approach speed so a zero/near-zero level entry can never read as "the boss just
            // stands there" - it should always close the gap at a visibly threatening pace.
            maxHp = hp = hpValue; speed = Mathf.Max(2.2f, walkSpeed); hitRadius = HitRadius; hpTenth = 10;
            if (anim == null)
            {
                skin[0].material.color = new Color(0.29f, 0.18f, 0.16f);
                skin[1].material.color = new Color(0.44f, 0.56f, 0.23f);
                for (int i = 0; i < 3; i++)
                {
                    Prims.Part(PrimitiveType.Capsule, transform, new Vector3(-0.2f + i * 0.2f, 1.75f, 0.05f), new Vector3(0.1f, 0.18f, 0.1f), Prims.Mat(new Color(0.85f, 0.82f, 0.72f)));
                }
            }
            // No scream here - it used to fire at spawn and lock the animator for ~2.8s before the first
            // Walking frame ever played; the scream now fires on first melee contact instead (see Update).
            modelRoot = transform.Find("BossBody"); // name set by EnemyAvatar.Build; null for the primitive fallback
            if (modelRoot != null)
            {
                leftHandBone = RookAvatar.FindDeep(modelRoot, "mixamorig:LeftHand");
                rightHandBone = RookAvatar.FindDeep(modelRoot, "mixamorig:RightHand");
            }
            GameManager.I.Register(this);
            fightStart = Time.time;
            Debug.Log("[BOSS] fight start hp=" + hpValue);
        }

        /// <summary>The boss's footprint as a flat circle - used by SquadController to keep the squad from
        /// steering through his body while he's parked at his standoff distance.</summary>
        public void Footprint(out Vector2 center, out float radius)
        {
            var p = transform.position;
            center = new Vector2(p.x, p.z);
            radius = hitRadius;
        }

        /// <summary>Ground point for the slam's impact VFX: a hand bone projected to the ground, falling
        /// back to a point in front of the boss if the rigged body (and its bones) never loaded.</summary>
        Vector3 ImpactPoint(Vector3 bossPos)
        {
            Transform hand = rightHandBone != null ? rightHandBone : leftHandBone;
            if (hand != null)
            {
                var hp = hand.position;
                hp.y = 0f;
                return hp;
            }
            return bossPos + transform.forward * 2.5f;
        }

        protected override void Update()
        {
            var gm = GameManager.I; if (gm == null || !Alive) return;
            float dt = Time.deltaTime; phase += dt * 3f;
            if (anim == null)
            {
                armL.localRotation = Quaternion.Euler(Mathf.Sin(phase) * 20f, 0, 0);
                armR.localRotation = Quaternion.Euler(-Mathf.Sin(phase) * 20f, 0, 0);
            }
            Flash(dt);
            recoil = Mathf.SmoothDamp(recoil, 0f, ref recoilVelocity, RecoilSmoothTime);
            if (modelRoot != null) modelRoot.localPosition = new Vector3(0f, 0f, -recoil);
            if (!gm.IsPlaying) return;
            var squad = gm.Squad; var sp = squad.transform.position; var p = transform.position;
            var toSquad = new Vector3(sp.x - p.x, 0, sp.z - p.z);
            // Meshy model faces +Z; the old box placeholder faced -Z.
            if (toSquad.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(anim != null ? toSquad.normalized : -toSquad.normalized);
            // The boss keeps his own lane - his x never tracks the squad/Rook/TargetX. Only his z (the
            // approach/standoff gap) moves; sp.x is still read below for hit/range tests and slam/lunge
            // damage checks against wherever the squad currently is.

            bool inRange = (p.z - squad.FrontZ) <= StandoffZ;
            if (!inRange)
            {
                p.z -= speed * dt;
                // Never let a big dt (slow frame) overshoot past the standoff and onto the squad's footprint.
                p.z = Mathf.Max(p.z, squad.FrontZ + StandoffZ);
                float mult = Mathf.Clamp(speed / WalkClipSpeed, MinWalkMultiplier, MaxWalkMultiplier);
                anim?.Play("Walking", true, 0f, mult);
                // Re-closing the gap resets the cadence/impact so catching back up doesn't immediately pay
                // off an attack that was already interrupted mid-windup.
                slamCadenceTimer = 0f;
                slamImpactTimer = -1f;
                lungeT = -1f;
                ImpactFx.TelegraphCancel();
            }
            else if (!hasScreamed)
            {
                hasScreamed = true;
                screamTimer = ScreamDuration;
                anim?.TriggerOnce("Zombie_Scream", ScreamSpeedMultiplier);
            }
            else if (screamTimer > 0f)
            {
                // Standing still holding the scream's last pose - deliberately no Play() call here, since
                // calling Play(Walking) while in range (even once the scream's own lock has expired) would
                // have him start walking in place before the first slam.
                screamTimer -= dt;
                if (screamTimer <= 0f) slamCadenceTimer = SlamCadence;
            }
            else
            {
                if (slamImpactTimer >= 0f)
                {
                    slamImpactTimer -= dt;
                    if (slamImpactTimer <= 0f)
                    {
                        slamImpactTimer = -1f;
                        Vector3 impactPoint = ImpactPoint(p);
                        ImpactFx.Shockwave(impactPoint);
                        ImpactFx.Dust(impactPoint);
                        ImpactFx.Debris(impactPoint);
                        ImpactFx.CrackDecal(impactPoint);
                        gm.Shake(0.6f);
                        gm.HitStop(0.05f);
                        Haptics.Heavy();
                        AudioManager.I?.Play(Sfx.SlamImpact, 1f, Random.Range(0.95f, 1.05f));
                        AudioManager.I?.Duck(0.5f, 0.6f);
                        GameUI.I?.DamageFlash(0.35f);
                        // The mandatory standoff below guarantees the boss is in range by the time this
                        // timer fires, so the base loss always lands - no squad-root alignment gate to miss
                        // on. Extra loss only comes from soldiers/Rook actually standing inside the impact
                        // point's blast radius.
                        if (squad.Count > 0)
                        {
                            int n = ImpactLoss(squad.Count) + squad.CountBodiesNear(impactPoint, ImpactRadius);
                            squad.Lose(n, "boss");
                            Effects.Number(sp + Vector3.up * 2.4f, "-" + n, new Color(1f, 0.35f, 0.3f));
                            Effects.Burst(sp + Vector3.up * 1.3f, 14, new Color(1f, 0.42f, 0.33f), 5f);
                        }
                    }
                }
                if (lungeT >= 0f)
                {
                    p.z = TickLunge(gm, squad, sp, p);
                    lungeT += dt;
                    if (lungeT >= LungeDuration) lungeT = -1f;
                }
                // Both attacks share one cadence timer so they land on the same ~1.7s rhythm regardless of
                // which one just played - a lunge's own animation finishes well inside that window, so the
                // boss is never caught mid-attack when the timer fires the next one.
                slamCadenceTimer -= dt;
                if (slamCadenceTimer <= 0f && slamImpactTimer < 0f && lungeT < 0f)
                {
                    slamCadenceTimer = SlamCadence;
                    if (slamNext)
                    {
                        slamNext = false;
                        slamImpactTimer = ImpactDelay;
                        anim?.TriggerOnce("Charged_Ground_Slam", SlamSpeedMultiplier);
                        ImpactFx.TelegraphStart(leftHandBone, rightHandBone, ImpactDelay);
                        AudioManager.I?.Play(Sfx.SlamWindup, 0.85f, Random.Range(0.95f, 1.05f));
                    }
                    else
                    {
                        slamNext = true;
                        StartLunge(squad, p.z);
                    }
                }
            }
            EnforceStandoff(squad, ref p);
            transform.position = p;
            roarTimer -= dt;
            if (roarTimer <= 0) { roarTimer = 7f; AudioManager.I?.Play(Sfx.BossRoar, 0.7f); gm.Shake(0.35f); }
        }

        /// <summary>Last-word safety net on top of the per-branch z math above: he must never end a frame
        /// closer than StandoffZ (or, mid-lunge, LungeMinGap) in front of the squad's own front point - a
        /// direct clamp on the boss's own z, pushing him back out if anything upstream let him encroach,
        /// rather than relying solely on the squad's own BlockOnBoss (which only reacts to the squad
        /// steering into him, not to the boss's own approach/lunge math). No soldier's formation slot is
        /// ever ahead of FrontZ (see Formation.Offset's cardioid shear) and hitRadius is comfortably under
        /// even the lunge's tighter LungeMinGap floor, so this alone keeps his footprint clear of every real
        /// body without needing a separate pack-radius circle check (the pack's enclosing circle is much
        /// wider than its actual forward reach, and would otherwise blunt the lunge's own step-in for a big
        /// squad).</summary>
        void EnforceStandoff(SquadController squad, ref Vector3 p)
        {
            float minGap = lungeT >= 0f ? LungeMinGap : StandoffZ;
            float floorZ = squad.FrontZ + minGap;
            if (p.z < floorZ) p.z = floorZ;
        }

        /// <summary>Kicks off the lunge's telegraph; TickLunge drives the actual step out/back every frame
        /// after this. currentZ is this frame's already-updated boss z (the gap closed is measured from
        /// here, not from StandoffZ directly, so a lunge starting slightly off the nominal standoff still
        /// reads correctly).</summary>
        void StartLunge(SquadController squad, float currentZ)
        {
            lungeT = 0f;
            lungeHit = false;
            lungeFromZ = currentZ;
            float desiredGap = StandoffZ - LungeDistance;
            float targetGap = Mathf.Max(desiredGap, LungeMinGap);
            lungeToZ = squad.FrontZ + targetGap;
            ImpactFx.TelegraphStart(leftHandBone, rightHandBone, LungeTelegraph);
        }

        /// <summary>Returns this frame's boss z for the lunge in progress: holds during the telegraph, steps
        /// forward over LungeStepOut (dealing its lighter hit at closest approach), then steps back to
        /// StandoffZ over LungeStepBack.</summary>
        float TickLunge(GameManager gm, SquadController squad, Vector3 sp, Vector3 bossPos)
        {
            float outEnd = LungeTelegraph + LungeStepOut;
            if (lungeT < LungeTelegraph) return lungeFromZ;
            if (lungeT < outEnd)
            {
                float u = Mathf.Clamp01((lungeT - LungeTelegraph) / LungeStepOut);
                anim?.Play("Running", true, 0f, LungeRunSpeedMultiplier);
                if (!lungeHit && u >= 1f)
                {
                    lungeHit = true;
                    // Same guaranteed-base-plus-radius-bonus formula as the slam - the lunge steps in to
                    // LungeMinGap (closer than the slam's standoff), so it should never land fewer kills
                    // than the slam does.
                    if (squad.Count > 0)
                    {
                        Vector3 impactPoint = ImpactPoint(bossPos);
                        int n = ImpactLoss(squad.Count) + squad.CountBodiesNear(impactPoint, ImpactRadius);
                        squad.Lose(n, "boss");
                        Effects.Number(sp + Vector3.up * 2.2f, "-" + n, new Color(1f, 0.5f, 0.3f));
                        Effects.Burst(sp + Vector3.up * 1.1f, 8, new Color(1f, 0.5f, 0.35f), 4f);
                    }
                    gm.Shake(0.3f);
                    Haptics.Medium();
                    AudioManager.I?.Play(Sfx.SlamImpact, 0.7f, Random.Range(1.05f, 1.15f));
                    AudioManager.I?.Duck(0.3f, 0.4f);
                }
                return Mathf.Lerp(lungeFromZ, lungeToZ, u);
            }
            float back = Mathf.Clamp01((lungeT - outEnd) / LungeStepBack);
            return Mathf.Lerp(lungeToZ, lungeFromZ, back);
        }

        protected override void OnHit(bool fromBullet, float amount)
        {
            if (!fromBullet) return;
            recoil = Mathf.Min(RecoilMax, recoil + RecoilPerHit);
            var p = transform.position;
            Effects.Number(p + Vector3.up * 3.1f, Mathf.Max(1, Mathf.RoundToInt(amount)).ToString(), new Color(1f, 0.89f, 0.48f));
            if (Time.unscaledTime >= nextBossHitHapticAt)
            {
                nextBossHitHapticAt = Time.unscaledTime + BossHitHapticInterval;
                Haptics.Light();
            }
        }

        public override void TakeDamage(float amount, bool fromBullet = false)
        {
            base.TakeDamage(amount, fromBullet);
            if (fromBullet && amount >= 0.9f) GameManager.I?.HitStop(0.04f);
            int bucket = Mathf.FloorToInt(Mathf.Clamp01(hp / maxHp) * 10f);
            if (bucket < hpTenth)
            {
                hpTenth = bucket;
                GameManager.I?.Shake(HpThresholdShake);
                Haptics.Heavy();
            }
        }

        // Full-speed Dead clip (the fall lands around 2.2s into its authored 3.0s length) instead of the
        // old 2.2x-sped-up version, so the collapse reads clearly instead of the boss vanishing mid-fall.
        const float DeathClipLength = 3.0f;
        const float DeathHoldAfterClip = 1.6f;
        const float DeathSinkDuration = 0.8f;
        const float DeathSinkDepth = 3.5f;
        // Lets the player see the fall and the start of the hold before the victory UI can appear - the
        // UI itself may still show up while the corpse is holding/sinking, which is fine.
        const float WinDelay = 2.4f;

        protected override void Die()
        {
            Debug.Log("[BOSS] down in " + (Time.time - fightStart).ToString("F2") + "s hpWas=" + maxHp);
            ImpactFx.TelegraphCancel();
            Haptics.Success();
            Haptics.Heavy();
            AudioManager.I?.Play(Sfx.BossDeath, 1f);
            AudioManager.I?.Duck(0.55f, 1.5f);
            Effects.Burst(transform.position + Vector3.up * 2, 60, new Color(0.62f, 0.82f, 0.29f), 8f);
            Effects.Burst(transform.position + Vector3.up * 2, 30, new Color(1f, 0.38f, 0.19f), 6f);
            // Bigger than a mid-fight slam's impact - reuses the same pooled shockwave/dust/debris/crack
            // effects instead of allocating a one-off death-only VFX set.
            var groundPoint = transform.position; groundPoint.y = 0f;
            ImpactFx.Shockwave(groundPoint);
            ImpactFx.Dust(groundPoint);
            ImpactFx.Debris(groundPoint);
            ImpactFx.CrackDecal(groundPoint);
            GameManager.I.Invoke(nameof(GameManager.WinAfterBoss), WinDelay);
            if (anim != null) { anim.TriggerOnce("Dead"); StartCoroutine(DeathSink()); }
            else gameObject.SetActive(false);
        }

        /// <summary>Holds the Dead clip's last pose (EnemyAnimator already clamps one-shots there) for
        /// DeathHoldAfterClip once it finishes, then sinks the body into the ground over DeathSinkDuration
        /// before deactivating - purely cosmetic staging, the win delay above is independent of this.</summary>
        IEnumerator DeathSink()
        {
            yield return new WaitForSeconds(DeathClipLength + DeathHoldAfterClip);
            Vector3 start = modelRoot != null ? modelRoot.localPosition : Vector3.zero;
            float t = 0f;
            while (t < DeathSinkDuration)
            {
                t += Time.deltaTime;
                float sink = DeathSinkDepth * Mathf.Clamp01(t / DeathSinkDuration);
                if (modelRoot != null) modelRoot.localPosition = start + Vector3.down * sink;
                else transform.position -= Vector3.up * Time.deltaTime * (DeathSinkDepth / DeathSinkDuration);
                yield return null;
            }
            gameObject.SetActive(false);
        }
    }
}
