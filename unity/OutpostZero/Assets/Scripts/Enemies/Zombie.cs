using System.Collections;
using UnityEngine;

namespace OutpostZero
{
    /// <summary>Basic shambler. Walks toward the squad once close; touching the squad kills one soldier (and the zombie).</summary>
    public class Zombie : Damageable
    {
        public float moveSpeed = 1.6f, aggroRange = 30f;
        protected Transform armL, armR; protected Renderer[] skin; protected float phase; protected Vector3 baseScale = Vector3.one;
        /// <summary>Non-null only for the rigged Meshy body (has its own Walking/Running/Punch_Combo/Dead
        /// clips); null for the primitive box fallback, which still wants the procedural arm swing/bob.</summary>
        protected EnemyAnimator anim;
        float animStartTime;
        static float groanCooldown;
        bool waveScaled;

        // Hit-feedback scale pop (item 3): a tiny 1.0 -> 1.06 -> 1.0 bump on every hit, applied to this
        // whole transform (which cascades to the rigged body's child root the same way a parent scale
        // always cascades to its children) rather than baseScale, since baseScale is only actually applied
        // to transform.localScale for the primitive fallback body - restScale instead captures whatever the
        // resting localScale really is for either body type.
        Vector3 restScale = Vector3.one;
        float popT = -1f;
        float popCooldown;
        const float PopDuration = 0.08f;
        const float PopBump = 0.06f;
        const float FlamePopInterval = 0.15f;

        /// <summary>Historical reference height (metres) the old box placeholder/hitRadius formula was tuned
        /// against - the rigged body's actual height now comes from TargetHeight/BossTargetHeight below, but
        /// hitRadius is still expressed as a scale factor off this baseline so it grows in proportion.</summary>
        protected const float BaseHeight = 1.6f;

        /// <summary>Target rigged heights (metres). Originally derived live from SoldierAvatar.TargetHeight
        /// (zombies a bit taller than a soldier, the boss about 3x) so they couldn't drift apart from the
        /// squad's own scale - but the Nov 2026 device-feedback pass shrinks SoldierAvatar.TargetHeight on
        /// its own (squad read too big/spread), and enemies must not shrink along with it. Frozen against
        /// SoldierHeightBaseline, a snapshot of SoldierAvatar.TargetHeight from before that shrink, so the
        /// boss/zombies keep reading at their existing in-game size.</summary>
        public const float ZombieHeightRatioToSoldier = 1.07f;
        public const float BossHeightRatioToSoldier = 3.0f;
        // SoldierAvatar.TargetHeight as it was pre-shrink (RookAvatar.RiggedTargetHeight * the old 0.62
        // HeightRatioToRook) - a frozen snapshot, not a live reference, so enemy height stops tracking the
        // squad's own size.
        const float SoldierHeightBaseline = RookAvatar.RiggedTargetHeight * 0.62f;
        public const float TargetHeight = SoldierHeightBaseline * ZombieHeightRatioToSoldier; // ~2.44m
        public const float BossTargetHeight = SoldierHeightBaseline * BossHeightRatioToSoldier; // ~6.84m

        /// <summary>Hit radius never grows past this even if TargetHeight grows further, so a taller zombie
        /// doesn't start eating damage/contact rolls far beyond its actual silhouette.</summary>
        const float MaxHitRadius = 0.65f;

        // Crowd variety: each zombie rolls one of these bodies at spawn (weights sum to 1). The mechanic is a
        // very wide body, so it is normalized a little shorter to keep its width sane. Gameplay stats
        // (hitRadius, speed, HP) never depend on the variant.
        struct Variant { public string path; public float weight, heightMul; public Variant(string p, float w, float h) { path = p; weight = w; heightMul = h; } }
        static readonly Variant[] Variants = {
            new Variant("Models/Zombie/zombie", 0.34f, 1f),
            new Variant("Models/Zombie/zombie_soldier", 0.26f, 1f),
            new Variant("Models/Zombie/zombie_office", 0.26f, 1f),
            new Variant("Models/Zombie/zombie_mechanic", 0.14f, 0.9f),
        };
        string variantPath = "Models/Zombie/zombie";
        float variantHeightMul = 1f;

        static Variant PickVariant()
        {
            float r = Random.value, acc = 0f;
            for (int i = 0; i < Variants.Length; i++) { acc += Variants[i].weight; if (r <= acc) return Variants[i]; }
            return Variants[0];
        }

        protected virtual string ResourcePath => variantPath;
        protected virtual bool IsBossModel => false;

        // Charging packs need to already be at full running speed/size by the time they're visible - raised
        // well past the old 30m default so they close the gap, in the Running clip, long before they enter
        // view instead of popping from a slow idle Walking gait into Running right as the player sees them.
        const float ChargingAggroRange = 90f;

        public static Zombie Create(Transform parent, Vector3 pos, float hp, float scale = 1f, float speed = 1.6f)
        {
            var go = new GameObject("Zombie"); go.transform.SetParent(parent, false); go.transform.position = pos;
            var z = go.AddComponent<Zombie>();
            z.moveSpeed = speed;
            var v = PickVariant(); z.variantPath = v.path; z.variantHeightMul = v.heightMul;
            if (speed >= 2.4f) z.aggroRange = ChargingAggroRange;
            z.Build(scale);
            z.maxHp = z.hp = hp;
            return z;
        }

        protected void Build(float scale)
        {
            baseScale = Vector3.one * scale;
            // Scales in proportion to how much taller the rigged body is than the old BaseHeight baseline,
            // capped so a taller zombie doesn't out-reach its actual silhouette by much.
            hitRadius = Mathf.Min(MaxHitRadius, 0.45f * (TargetHeight / BaseHeight));
            phase = Random.value * 6f;
            if (!BuildRigged()) BuildPrimitive(scale);
            restScale = transform.localScale;
            // Floating health bar above the head: always on for the boss, appears after the first hit for zombies.
            if (IsBossModel) EnemyHealthBar.Attach(this, BossTargetHeight + 0.7f, 3.4f, 0.32f, true);
            else EnemyHealthBar.Attach(this, TargetHeight + 0.35f, 1.0f, 0.12f, false);
            // Face the squad (which approaches from -Z) immediately instead of the model's authored +Z
            // rest pose - without this a zombie stood with its back to the squad until aggroRange flipped
            // it around in Update, which read as a visible snap-turn right as it started moving.
            transform.rotation = Quaternion.LookRotation(anim != null ? Vector3.back : Vector3.forward);
            // Idle shamble in place (no root motion baked into the clip either way) so it reads as alive
            // rather than standing in a frozen bind pose before it's close enough to aggro. A charging
            // zombie (moveSpeed already set by Create, before this runs) starts in Running at full speed
            // from spawn instead - it should never be seen taking a slow idle Walking pose that then has to
            // visibly snap to Running once it aggros.
            anim?.Play(moveSpeed >= 2.4f ? "Running" : "Walking", true, animStartTime, 1f);
        }

        bool BuildRigged()
        {
            var rigged = EnemyAvatar.Build(transform, ResourcePath, IsBossModel ? BossTargetHeight : TargetHeight * variantHeightMul, IsBossModel);
            if (rigged == null && !IsBossModel && variantPath != Variants[0].path)
            {
                // A variant that fails to load (missing asset, no Animator/skin) falls back to the original zombie.
                variantPath = Variants[0].path; variantHeightMul = 1f;
                rigged = EnemyAvatar.Build(transform, ResourcePath, TargetHeight, false);
            }
            if (rigged == null) return false;
            skin = new Renderer[] { rigged.Skin };
            anim = rigged.Anim;
            if (anim != null)
            {
                // Per-instance phase/speed jitter so a crowd of otherwise-identical bodies doesn't shamble
                // in lockstep (same trick SoldierAvatar uses for the squad's run cycle).
                animStartTime = Random.Range(0f, 1f);
                anim.Speed = Random.Range(0.9f, 1.1f);
            }
            return true;
        }

        void BuildPrimitive(float scale)
        {
            var t = transform;
            var legs = Prims.Box(t, new Vector3(0, 0.25f, 0), new Vector3(0.5f, 0.5f, 0.3f), new Color(0.24f, 0.23f, 0.2f));
            var body = Prims.Part(PrimitiveType.Cube, t, new Vector3(0, 0.85f, 0), new Vector3(0.6f, 0.7f, 0.4f), Prims.Mat(Palette.ZombieShirt, true));
            var head = Prims.Part(PrimitiveType.Cube, t, new Vector3(0, 1.42f, -0.02f), Vector3.one * 0.42f, Prims.Mat(Palette.ZombieSkin, true));
            var eyeM = Prims.Unlit(new Color(1f, 0.23f, 0.16f));
            Prims.Part(PrimitiveType.Cube, t, new Vector3(-0.1f, 1.46f, -0.22f), new Vector3(0.08f, 0.06f, 0.02f), eyeM);
            Prims.Part(PrimitiveType.Cube, t, new Vector3(0.1f, 1.46f, -0.22f), new Vector3(0.08f, 0.06f, 0.02f), eyeM);
            armL = Prims.Part(PrimitiveType.Cube, t, new Vector3(-0.38f, 1.05f, -0.28f), new Vector3(0.16f, 0.16f, 0.6f), head.GetComponent<Renderer>().sharedMaterial).transform;
            armR = Prims.Part(PrimitiveType.Cube, t, new Vector3(0.38f, 1.05f, -0.28f), new Vector3(0.16f, 0.16f, 0.6f), head.GetComponent<Renderer>().sharedMaterial).transform;
            skin = new[] { body.GetComponent<Renderer>(), head.GetComponent<Renderer>() };
            t.localScale = baseScale;
        }

        const float BarrelAvoidRadius = 1.9f;
        /// <summary>A standing barrel never stops a zombie: if one is just ahead, slide sideways around it
        /// (away from its centre) while still closing on the squad.</summary>
        static Vector3 SteerAroundBarrels(Vector3 p, Vector3 dir)
        {
            var list = RewardBarrel.All;
            for (int i = 0; i < list.Count; i++)
            {
                var b = list[i]; if (b == null) continue;
                var off = p - b.transform.position; off.y = 0f;
                float d = off.magnitude;
                if (d >= BarrelAvoidRadius || Vector3.Dot(off, dir) > 0.3f) continue; // not near / already past it
                var side = new Vector3(-dir.z, 0f, dir.x);
                if (Vector3.Dot(side, off) < 0f) side = -side;
                float k = 1f - d / BarrelAvoidRadius;
                dir = (dir + side * (1.5f + 2f * k)).normalized;
            }
            return dir;
        }

        protected virtual void Update()
        {
            var gm = GameManager.I; if (gm == null || !Alive) return;
            float dt = Time.deltaTime; phase += dt * 6f;
            if (anim == null)
            {
                armL.localRotation = Quaternion.Euler(Mathf.Sin(phase) * 15f, 0, 0);
                armR.localRotation = Quaternion.Euler(-Mathf.Sin(phase) * 15f, 0, 0);
            }
            Flash(dt);
            if (popCooldown > 0f) popCooldown -= dt;
            TickPop(dt);
            if (!gm.IsPlaying) return;
            var squad = gm.Squad; var sp = squad.transform.position; var p = transform.position;
            float dz = p.z - sp.z;
            if (dz < aggroRange && dz > -3f)
            {
                if (!waveScaled) { waveScaled = true; ScaleForSquad(gm, squad); }
                var dir = new Vector3(sp.x - p.x, 0, sp.z - p.z).normalized;
                dir = SteerAroundBarrels(p, dir);
                p += dir * moveSpeed * dt;
                if (anim == null) p.y = Mathf.Abs(Mathf.Sin(phase)) * 0.06f;
                transform.position = p;
                // Meshy model faces +Z; the old box placeholder faced -Z.
                transform.rotation = Quaternion.LookRotation(anim != null ? dir : -dir);
                anim?.Play(moveSpeed >= 2.4f ? "Running" : "Walking", true, animStartTime);
                groanCooldown -= dt / 8f; // shared across zombies (each zombie ticks it)
                if (groanCooldown <= 0) { AudioManager.I?.Play(Random.value < 0.4f ? Sfx.ZombieSnarl : Sfx.ZombieGroan, 0.5f, Random.Range(0.85f, 1.15f)); groanCooldown = Random.Range(2.5f, 4.5f); }
            }
            // Contact uses the actual rendered bodies (TouchesBody), not the formation's enclosing circle -
            // that circle is centered ahead of Rook and much bigger than any individual body, so it used to
            // trigger a loss metres before a zombie was anywhere near a visible soldier.
            if (squad.TouchesBody(p, hitRadius))
            {
                {
                    int n = Mathf.Max(0, Mathf.RoundToInt(Tuning.Current.zombieContactDamageMult));
                    squad.Lose(n, "zombie");
                    if (n > 0) GameUI.I?.DamageFlash(0.15f);
                }
                Alive = false; gm.Unregister(this);
                Effects.Burst(p + Vector3.up, 10, new Color(0.56f, 0.69f, 0.29f), 4f);
                // Pop() grows and floats the zombie in place for its last 0.16s - played at the raw
                // contact position that could still be right against (or just inside) Rook's rendered
                // silhouette, so the dying zombie ballooning in size visibly clipped through him. Nudging
                // the start position away from the squad first keeps the whole animation clear of him.
                var away = new Vector3(p.x - sp.x, 0f, p.z - sp.z);
                transform.position = away.sqrMagnitude > 0.0001f ? p + away.normalized * 0.6f : p + Vector3.back * 0.6f;
                StartCoroutine(Pop(true));
                return;
            }
            if (dz < -6f) Destroy(gameObject);
        }

        /// <summary>Runs once, the first time this zombie aggros, so a wave's HP reflects how big the squad
        /// has actually grown (via gates passed earlier in the run) rather than the fixed value it was
        /// spawned with at BuildRun time - only meaningful once the owner's waveSquadScale knob is above 0.</summary>
        void ScaleForSquad(GameManager gm, SquadController squad)
        {
            float factor = Mathf.Clamp01(Tuning.Current.waveSquadScale);
            if (factor <= 0f) return;
            int baseline = Mathf.Max(1, gm.level.startCount);
            float ratio = Mathf.Max(1f, (float)squad.Count / baseline);
            float scale = Mathf.Lerp(1f, ratio, factor);
            hp *= scale; maxHp *= scale;
        }

        static readonly Color FlashTint = new Color(1f, 0.95f, 0.55f);
        static readonly MaterialPropertyBlock hitBlock = new MaterialPropertyBlock();
        protected void Flash(float dt)
        {
            if (flash > 0f) flash -= dt;
            bool white = flash > 0f;
            if (skin == null) return;
            for (int i = 0; i < skin.Length; i++)
            {
                var r = skin[i];
                if (r == null) continue;
                var c = white || r.sharedMaterial == null ? FlashTint : r.sharedMaterial.color;
                hitBlock.Clear();
                hitBlock.SetColor("_Color", c);
                hitBlock.SetColor("_BaseColor", c);
                r.SetPropertyBlock(hitBlock);
            }
        }

        void TriggerPop() { popT = 0f; }

        void TickPop(float dt)
        {
            if (popT < 0f) return;
            popT += dt;
            float k = Mathf.Clamp01(popT / PopDuration);
            float bump = Mathf.Sin(k * Mathf.PI) * PopBump;
            transform.localScale = restScale * (1f + bump);
            if (popT >= PopDuration) { popT = -1f; transform.localScale = restScale; }
        }

        protected override void OnHit(bool fromBullet, float amount)
        {
            if (fromBullet)
            {
                var p = transform.position;
                p.z += 0.16f;
                transform.position = p;
                if (amount >= 0.9f) Effects.Number(p + Vector3.up * 1.6f, Mathf.Max(1, Mathf.RoundToInt(amount)).ToString(), new Color(1f, 0.89f, 0.48f));
                TriggerPop();
            }
            // Flame damage lands every frame while the cone overlaps - rate-limit the scale pop (not the
            // flash, which should read as a continuous burn) so it doesn't fire at 60Hz per target.
            else if (popCooldown <= 0f)
            {
                popCooldown = FlamePopInterval;
                TriggerPop();
            }
        }

        protected override void Die()
        {
            GameManager.I.Kills++;
            Haptics.Kill();
            AudioManager.I?.Play(Sfx.ZombieDeath, 0.72f, Random.Range(0.9f, 1.14f), 0.05f);
            var p = transform.position + Vector3.up;
            Effects.Impact(p, new Color(1f, 0.95f, 0.65f));
            Effects.Burst(p, 22, new Color(0.56f, 0.69f, 0.29f), 5.5f);
            Effects.Spark(p, new Color(0.84f, 1f, 0.6f));
            StartCoroutine(Pop(false));
        }

        /// <summary>Barrel-explosion kill: skips the normal Die() animation hold and instead flings the body
        /// outward from `origin` and up on a short spinning arc before despawning - a cheap stand-in for a
        /// ragdoll with no PhysX rigidbody/collider added.</summary>
        public void ExplosionKill(Vector3 origin)
        {
            if (!Alive) return;
            Alive = false;
            GameManager.I?.Unregister(this);
            GameManager.I.Kills++;
            Haptics.Kill();
            AudioManager.I?.Play(Sfx.ZombieDeath, 0.72f, Random.Range(0.9f, 1.14f), 0.05f);
            var p = transform.position + Vector3.up;
            Effects.Impact(p, new Color(1f, 0.95f, 0.65f));
            Effects.Burst(p, 22, new Color(0.56f, 0.69f, 0.29f), 6.5f);
            anim?.TriggerOnce("Dead", DeadSpeed);
            StartCoroutine(ExplosionFling(origin));
        }

        // Shock-launch: bodies are thrown straight up and tumble end-over-end with only a small outward drift,
        // closest ones highest and first, so the blast reads as a concussive pop instead of a radial spray.
        const float ExplosionFlingSeconds = 0.95f;
        public const float BlastRadiusForFalloff = 4.5f;
        IEnumerator ExplosionFling(Vector3 origin)
        {
            var start = transform.position;
            var away = new Vector3(start.x - origin.x, 0f, start.z - origin.z);
            float dist = away.magnitude;
            if (away.sqrMagnitude < 0.0001f) away = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f));
            away.Normalize();
            float near = 1f - Mathf.Clamp01(dist / BlastRadiusForFalloff);
            float height = Mathf.Lerp(2.2f, 5.2f, near) * Random.Range(0.85f, 1.1f);
            var end = start + away * Mathf.Lerp(0.4f, 1.3f, near) + new Vector3(Random.Range(-0.3f, 0.3f), 0f, Random.Range(-0.3f, 0.3f));
            var flip = Vector3.Cross(Vector3.up, away); // tumble forward/back relative to the push, not random axes
            if (flip.sqrMagnitude < 0.0001f) flip = Vector3.right;
            float spinDeg = Random.Range(300f, 540f) * (Random.value < 0.5f ? -1f : 1f);
            var startRot = transform.rotation;
            float delay = dist * 0.035f; // shock front ripples outward
            if (delay > 0f) yield return new WaitForSeconds(delay);
            float t = 0f;
            while (t < ExplosionFlingSeconds)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / ExplosionFlingSeconds);
                var pos = Vector3.Lerp(start, end, k);
                pos.y = start.y + 4f * k * (1f - k) * height; // parabola: up fast, down with gravity
                transform.position = pos;
                transform.rotation = Quaternion.AngleAxis(spinDeg * k, flip.normalized) * startRot;
                yield return null;
            }
            Destroy(gameObject);
        }

        const float DeathHoldSeconds = 1.2f;
        const float PunchBeforeDeathSeconds = 0.4f;
        // Authored Dead clip is 90 frames @30fps (3.0s) and barely starts falling before 1.4s - sped up so
        // the fall lands well inside DeathHoldSeconds instead of reading as a freeze-and-vanish.
        const float DeadSpeed = 2.6f;

        /// <summary>Plays the rigged body's death out (Punch_Combo into Dead for a kill-on-contact, straight
        /// to Dead for a bullet kill), holding the corpse for DeathHoldSeconds before despawning - the actual
        /// kill/HP math already happened the instant this was called, so this delay is purely cosmetic.
        /// Falls back to the old grow-and-float pop for the primitive body, which has no clips of its own.</summary>
        protected IEnumerator Pop(bool combatKill)
        {
            if (anim != null)
            {
                if (combatKill) anim.TriggerOnce("Punch_Combo");
                else anim.TriggerOnce("Dead", DeadSpeed);
                bool deadStarted = !combatKill;
                float t = 0f;
                while (t < DeathHoldSeconds)
                {
                    t += Time.deltaTime;
                    if (!deadStarted && t >= PunchBeforeDeathSeconds) { anim.TriggerOnce("Dead", DeadSpeed); deadStarted = true; }
                    yield return null;
                }
                Destroy(gameObject);
                yield break;
            }

            float pt = 0f;
            while (pt < 0.16f)
            {
                pt += Time.deltaTime;
                transform.localScale = baseScale * (1f + pt * 3.2f);
                transform.position += Vector3.up * Time.deltaTime * 2.2f;
                yield return null;
            }
            Destroy(gameObject);
        }
    }
}
