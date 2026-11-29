using UnityEngine;
using UnityEngine.Rendering;

namespace OutpostZero
{
    /// <summary>Code-built sparks, muzzle flashes, and the flamethrower stream. No imported textures.</summary>
    public static class Effects
    {
        static ParticleSystem burstPs;
        static Material particleMat, flameMat;
        static bool shadersLogged;

        static readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        static Transform[] flashT;
        static Renderer[] flashR;
        static float[] flashLife;
        static int flashCursor;
        static Transform[] shellT;
        static Vector3[] shellV;
        static float[] shellLife;
        static int shellCursor;

        static Material PMat()
        {
            if (particleMat != null) return particleMat;
            particleMat = Prims.SharedAdditive();
            if (particleMat == null) particleMat = Prims.Unlit(new Color(1f, 0.55f, 0.15f));
            return particleMat;
        }

        /// <summary>Derives a fresh additive material off the same shader Prims.SharedAdditive() resolved
        /// (never a new Shader.Find - reuses Prims' own stripped-build-safe fallback list) and swaps in the
        /// procedural flame texture, so the flamethrower's particles read as a soft wispy flame instead of
        /// SharedAdditive's hard-edged circle.</summary>
        public static Material FlameMaterial()
        {
            if (flameMat != null) return flameMat;
            var baseMat = PMat();
            flameMat = baseMat != null ? new Material(baseMat) : null;
            if (flameMat != null)
            {
                var tex = Prims.FlameTexture();
                if (tex != null) flameMat.SetTexture("_MainTex", tex);
            }
            return flameMat;
        }

        internal static void PrepareRenderer(ParticleSystemRenderer r, Material mat)
        {
            r.enabled = true;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.alignment = ParticleSystemRenderSpace.View;
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.minParticleSize = 0.01f;
            r.maxParticleSize = 0.8f;
        }

        static ParticleSystem Burster()
        {
            if (burstPs) return burstPs;
            var go = new GameObject("Bursts");
            burstPs = go.AddComponent<ParticleSystem>();
            burstPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = burstPs.main;
            main.startLifetime = 0.45f; main.startSpeed = 3f; main.startSize = 0.16f; main.gravityModifier = 1f;
            main.maxParticles = 800; main.simulationSpace = ParticleSystemSimulationSpace.World; main.playOnAwake = false;
            var em = burstPs.emission; em.rateOverTime = 0;
            var shape = burstPs.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = 0.05f;
            PrepareRenderer(go.GetComponent<ParticleSystemRenderer>(), PMat());
            return burstPs;
        }

        public static void Burst(Vector3 pos, int n, Color c, float speed = 3f)
        {
            var ps = Burster();
            if (!ps.isPlaying) ps.Play(true);
            var ep = new ParticleSystem.EmitParams { position = pos, startColor = c, applyShapeToPosition = true };
            for (int i = 0; i < n; i++) { ep.velocity = Random.insideUnitSphere * speed + Vector3.up * speed * 0.5f; ps.Emit(ep, 1); }
        }
        public static void Spark(Vector3 pos) => Spark(pos, new Color(1f, 0.94f, 0.6f));
        public static void Spark(Vector3 pos, Color c) => Burst(pos, 4, c, 4.5f);
        public static void Embers(Vector3 pos)
        {
            Burst(pos, 14, new Color(1f, 0.45f, 0.07f), 3.2f);
            MuzzleFlash(pos, Vector3.up, new Color(1f, 0.55f, 0.12f), 0.68f);
        }
        public static void Flash(Vector3 pos, Color c) => MuzzleFlash(pos, Vector3.forward, c, 0.22f);

        public static void MuzzleFlash(Vector3 pos, Vector3 dir, Color c, float size)
        {
            EnsureFx();
            int i = flashCursor; flashCursor = (flashCursor + 1) % flashT.Length;
            var t = flashT[i];
            t.gameObject.SetActive(true);
            t.position = pos;
            var cam = Camera.main;
            t.rotation = cam != null ? Quaternion.LookRotation(cam.transform.forward, cam.transform.up) : Quaternion.LookRotation(dir.sqrMagnitude > 0.01f ? dir : Vector3.forward);
            t.localScale = new Vector3(size, size, 1f);
            block.Clear();
            block.SetColor("_Color", c);
            block.SetColor("_TintColor", c);
            block.SetColor("_BaseColor", c);
            flashR[i].SetPropertyBlock(block);
            flashLife[i] = 0.06f;
        }

        public static void Impact(Vector3 pos, Color c) => MuzzleFlash(pos, Vector3.up, c, 0.42f);

        // Barrel-sized ring: smaller and quicker than the boss slam's 2.6->28 scale/0.7s (ExplosionRadius
        // in RewardBarrel.cs is 4.5m, so ~6m visible diameter reads as "about as big as the blast").
        const float ExplosionRingStart = 1.3f, ExplosionRingEnd = 7.7f, ExplosionRingDuration = 0.5f;

        /// <summary>Barrel-pop payoff: a big camera-facing fireball flash (own pool/lifetime, not
        /// MuzzleFlash's 0.06s timer), a billow of dark smoke, ember/spark Bursts on top, and a
        /// barrel-sized ground shockwave ring (ImpactFx.Shockwave's parameterized overload, so the boss
        /// slam's own ring defaults stay untouched).</summary>
        public static void Explosion(Vector3 pos)
        {
            Fireball(pos);
            QueueSmoke(pos - Vector3.up * 0.15f); // sits a touch lower than the fireball's center
            Burst(pos, 22, new Color(1f, 0.55f, 0.12f), 6f);
            Burst(pos, 14, new Color(1f, 0.85f, 0.45f), 4.5f);
            ImpactFx.Shockwave(new Vector3(pos.x, 0f, pos.z), ExplosionRingStart, ExplosionRingEnd, ExplosionRingDuration);
        }

        // ---------------- fireball flash (barrel explosion's main payoff) ----------------
        // A camera-facing inner core + outer shell, pooled separately from MuzzleFlash so its lifetime
        // (FireballDuration) never collides with MuzzleFlash's hardcoded 0.06s flashLife.
        const int FireballCount = 3;
        const float FireballDuration = 0.4f, FireballStartScale = 1.8f, FireballPeakScale = 4.6f;
        const float FireballBrightHold = 0.25f; // seconds spent at full white-yellow brightness before fading
        static readonly Color FireballCoreStart = new Color(1.5f, 1.3f, 0.7f, 1f); // HDR-ish white-yellow core
        static readonly Color FireballCoreEnd = new Color(1f, 0.55f, 0.12f, 1f); // settles into the shell's orange
        static readonly Color FireballOuterColor = new Color(1f, 0.45f, 0.08f, 1f);
        static Transform[] fireballT, fireballInner, fireballOuter;
        static Renderer[] fireballInnerR, fireballOuterR;
        static float[] fireballLife;
        static int fireballCursor;
        static Material fireballMat;

        /// <summary>Own clone of PMat() (not the shared instance) so its render queue can sit above the
        /// smoke puff's without bumping every other additive effect that shares PMat().</summary>
        static Material FireballMat()
        {
            if (fireballMat != null) return fireballMat;
            var baseMat = PMat();
            fireballMat = baseMat != null ? new Material(baseMat) : null;
            if (fireballMat != null) fireballMat.renderQueue = 3001;
            return fireballMat;
        }

        static void EnsureFireballs()
        {
            if (fireballT != null) return;
            var mat = FireballMat();
            fireballT = new Transform[FireballCount];
            fireballInner = new Transform[FireballCount]; fireballOuter = new Transform[FireballCount];
            fireballInnerR = new Renderer[FireballCount]; fireballOuterR = new Renderer[FireballCount];
            fireballLife = new float[FireballCount];
            for (int i = 0; i < FireballCount; i++)
            {
                var root = new GameObject("Fireball");
                root.AddComponent<FaceCamera>();
                var outer = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Object.Destroy(outer.GetComponent<Collider>());
                outer.transform.SetParent(root.transform, false);
                var outerR = outer.GetComponent<Renderer>();
                outerR.sharedMaterial = mat; outerR.shadowCastingMode = ShadowCastingMode.Off;

                var inner = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Object.Destroy(inner.GetComponent<Collider>());
                inner.transform.SetParent(root.transform, false);
                inner.transform.localPosition = new Vector3(0f, 0f, -0.01f); // in front of the outer shell
                var innerR = inner.GetComponent<Renderer>();
                innerR.sharedMaterial = mat; innerR.shadowCastingMode = ShadowCastingMode.Off;

                root.SetActive(false);
                fireballT[i] = root.transform; fireballOuter[i] = outer.transform; fireballInner[i] = inner.transform;
                fireballOuterR[i] = outerR; fireballInnerR[i] = innerR;
            }
        }

        public static void Fireball(Vector3 pos)
        {
            EnsureFireballs();
            int i = fireballCursor; fireballCursor = (fireballCursor + 1) % FireballCount;
            fireballT[i].gameObject.SetActive(true);
            fireballT[i].position = pos;
            fireballOuter[i].localScale = Vector3.one * FireballStartScale;
            fireballInner[i].localScale = Vector3.one * FireballStartScale * 0.5f;
            fireballLife[i] = FireballDuration;
        }

        static void TickFireballs(float dt)
        {
            if (fireballT == null) return;
            for (int i = 0; i < fireballT.Length; i++)
            {
                if (fireballLife[i] <= 0f) continue;
                fireballLife[i] -= dt;
                if (fireballLife[i] <= 0f) { fireballT[i].gameObject.SetActive(false); continue; }
                float elapsed = FireballDuration - fireballLife[i]; // 0 at spawn -> FireballDuration at death
                float u = Mathf.Clamp01(elapsed / FireballDuration);
                float grow = 1f - (1f - u) * (1f - u); // ease-out: fast expansion, slowing near the end
                float scale = Mathf.Lerp(FireballStartScale, FireballPeakScale, grow);
                fireballOuter[i].localScale = Vector3.one * scale;
                fireballInner[i].localScale = Vector3.one * scale * 0.5f;
                // Full brightness through FireballBrightHold (the flash), then fades for the remainder.
                float alpha = elapsed < FireballBrightHold ? 1f : 1f - (elapsed - FireballBrightHold) / (FireballDuration - FireballBrightHold);
                // Core cools from white-yellow to orange over the same bright-hold window.
                float colorT = Mathf.Clamp01(elapsed / FireballBrightHold);
                block.Clear();
                var outerC = FireballOuterColor; outerC.a = alpha;
                block.SetColor("_Color", outerC); block.SetColor("_TintColor", outerC); block.SetColor("_BaseColor", outerC);
                fireballOuterR[i].SetPropertyBlock(block);
                block.Clear();
                var innerC = Color.Lerp(FireballCoreStart, FireballCoreEnd, colorT); innerC.a = alpha;
                block.SetColor("_Color", innerC); block.SetColor("_TintColor", innerC); block.SetColor("_BaseColor", innerC);
                fireballInnerR[i].SetPropertyBlock(block);
            }
        }

        // ---------------- dark-grey smoke puff (barrel explosion's billow, non-additive) ----------------
        // Stays small, dim and behind the fireball (lower render queue, sub-0.8 particle size, peak alpha
        // well under 1) so it reads as a billow trailing the flash instead of a hole punched through it.
        static ParticleSystem smokePuffPs;
        static Material smokePuffMat;
        static Vector3[] pendingSmokePos;
        static float[] pendingSmokeTimer;
        static int pendingSmokeCursor;
        const int PendingSmokeSlots = 4;
        const float SmokeEmitDelay = 0.25f; // waits for the fireball's bright-yellow peak before billowing in

        static Material SmokePuffMat()
        {
            if (smokePuffMat != null) return smokePuffMat;
            var baseMat = Prims.SharedAlphaBlend();
            smokePuffMat = baseMat != null ? new Material(baseMat) : Prims.Mat(new Color(0.4f, 0.38f, 0.36f, 0.5f), true);
            Prims.SetAnyTexture(smokePuffMat, Prims.SoftCircle());
            smokePuffMat.renderQueue = 2999; // below FireballMat's 3001 so the flash draws on top
            return smokePuffMat;
        }

        static ParticleSystem SmokePuffPs()
        {
            if (smokePuffPs) return smokePuffPs;
            var go = new GameObject("SmokePuff");
            smokePuffPs = go.AddComponent<ParticleSystem>();
            smokePuffPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = smokePuffPs.main;
            main.startLifetime = 0.9f; main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.7f, 1.3f);
            main.startColor = new Color(0.42f, 0.4f, 0.38f, 1f);
            main.gravityModifier = -0.22f;
            main.maxParticles = 24; main.simulationSpace = ParticleSystemSimulationSpace.World; main.playOnAwake = false;
            var em = smokePuffPs.emission; em.rateOverTime = 0;
            var shape = smokePuffPs.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = 0.4f;
            var col = smokePuffPs.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(0.45f, 0.43f, 0.4f), 0f), new GradientColorKey(new Color(0.37f, 0.35f, 0.33f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.5f, 0.15f), new GradientAlphaKey(0.45f, 0.7f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            PrepareRenderer(rend, SmokePuffMat());
            return smokePuffPs;
        }

        public static void SmokePuff(Vector3 pos)
        {
            var ps = SmokePuffPs();
            if (!ps.isPlaying) ps.Play(true);
            var ep = new ParticleSystem.EmitParams { position = pos, applyShapeToPosition = true };
            for (int i = 0; i < 6; i++)
            {
                ep.velocity = new Vector3(Random.Range(-0.6f, 0.6f), Random.Range(1.2f, 2.3f), Random.Range(-0.6f, 0.6f));
                ep.startSize = Random.Range(0.7f, 1.3f);
                ps.Emit(ep, 1);
            }
        }

        /// <summary>Defers the smoke emit by SmokeEmitDelay so it only billows in once the fireball flash
        /// has peaked, instead of punching a dark hole through the flash at spawn.</summary>
        static void QueueSmoke(Vector3 pos)
        {
            if (pendingSmokePos == null)
            {
                pendingSmokePos = new Vector3[PendingSmokeSlots];
                pendingSmokeTimer = new float[PendingSmokeSlots];
            }
            int i = pendingSmokeCursor; pendingSmokeCursor = (pendingSmokeCursor + 1) % PendingSmokeSlots;
            pendingSmokePos[i] = pos;
            pendingSmokeTimer[i] = SmokeEmitDelay;
        }

        static void TickPendingSmoke(float dt)
        {
            if (pendingSmokePos == null) return;
            for (int i = 0; i < pendingSmokeTimer.Length; i++)
            {
                if (pendingSmokeTimer[i] <= 0f) continue;
                pendingSmokeTimer[i] -= dt;
                if (pendingSmokeTimer[i] <= 0f) SmokePuff(pendingSmokePos[i]);
            }
        }

        public static void Shell(Vector3 pos)
        {
            EnsureFx();
            int i = shellCursor; shellCursor = (shellCursor + 1) % shellT.Length;
            shellT[i].gameObject.SetActive(true);
            shellT[i].position = pos;
            shellT[i].localScale = new Vector3(0.035f, 0.035f, 0.07f);
            float side = Random.value < 0.5f ? -1f : 1f;
            shellV[i] = new Vector3(side * 1.6f, 2.1f, -0.3f);
            shellLife[i] = 0.45f;
        }

        static void EnsureFx()
        {
            if (flashT != null) return;
            var glow = PMat();
            flashT = new Transform[8]; flashR = new Renderer[8]; flashLife = new float[8];
            for (int i = 0; i < flashT.Length; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Object.Destroy(go.GetComponent<Collider>());
                var r = go.GetComponent<Renderer>();
                r.sharedMaterial = glow;
                r.shadowCastingMode = ShadowCastingMode.Off;
                go.SetActive(false);
                flashT[i] = go.transform; flashR[i] = r;
            }
            var metal = Prims.Mat(new Color(0.55f, 0.48f, 0.28f));
            shellT = new Transform[8]; shellV = new Vector3[8]; shellLife = new float[8];
            for (int i = 0; i < shellT.Length; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.Destroy(go.GetComponent<Collider>());
                var r = go.GetComponent<Renderer>();
                r.sharedMaterial = metal;
                r.shadowCastingMode = ShadowCastingMode.Off;
                go.SetActive(false);
                shellT[i] = go.transform;
            }
        }

        static readonly TextMesh[] numbers = new TextMesh[12];
        static float[] numberLife = new float[12];
        static int numberCursor;
        public static void Number(Vector3 pos, string text, Color c)
        {
            if (numbers[0] == null)
            {
                for (int i = 0; i < numbers.Length; i++)
                {
                    numbers[i] = Prims.Label3D(null, "", Vector3.zero, 0.5f, Color.white);
                    numbers[i].gameObject.SetActive(false);
                }
            }
            var tm = numbers[numberCursor];
            // Hit positions sit dead ahead in the hero's own firing lane, so a run of hits used to stack
            // every number right over his line of fire. Spreading them to alternating sides keeps the lane
            // clear while still reading as "numbers near the hit".
            float side = (numberCursor % 2 == 0 ? -1f : 1f) * (0.3f + (numberCursor % 3) * 0.12f);
            numberLife[numberCursor] = 0.55f; numberCursor = (numberCursor + 1) % numbers.Length;
            tm.gameObject.SetActive(true); tm.text = text; tm.color = c; tm.transform.position = pos + Vector3.right * side;
        }

        public static void TickNumbers()
        {
            float dt = Time.deltaTime;
            for (int i = 0; i < numbers.Length; i++)
            {
                if (numbers[i] == null || numberLife[i] <= 0f) continue;
                numberLife[i] -= dt;
                numbers[i].transform.position += Vector3.up * dt * 1.8f;
                var c = numbers[i].color; c.a = Mathf.Clamp01(numberLife[i] / 0.55f); numbers[i].color = c;
                if (numberLife[i] <= 0f) numbers[i].gameObject.SetActive(false);
            }
            if (flashT != null)
            {
                for (int i = 0; i < flashT.Length; i++)
                {
                    if (flashLife[i] <= 0f) continue;
                    flashLife[i] -= dt;
                    if (flashLife[i] <= 0f) flashT[i].gameObject.SetActive(false);
                }
            }
            if (shellT != null)
            {
                for (int i = 0; i < shellT.Length; i++)
                {
                    if (shellLife[i] <= 0f) continue;
                    shellLife[i] -= dt;
                    shellV[i].y -= 12f * dt;
                    shellT[i].position += shellV[i] * dt;
                    if (shellLife[i] <= 0f) shellT[i].gameObject.SetActive(false);
                }
            }
            TickFireballs(dt);
            TickPendingSmoke(dt);
        }

        public static FlameStream CreateFlame(Transform parent)
        {
            var go = new GameObject("Flame");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            var stream = go.AddComponent<FlameStream>();
            stream.Build();
            return stream;
        }

        public static void LogKeyShaders(string flameShader)
        {
            if (shadersLogged) return;
            shadersLogged = true;
            Debug.Log("[Outpost Zero] shaders hero=" + Prims.ShaderName(Prims.Mat(Palette.Teal))
                + " weapon=" + Prims.ShaderName(Prims.Mat(Palette.Gunmetal))
                + " tracer=" + Prims.ShaderName(Prims.SharedAdditive())
                + " flame=" + flameShader);
        }
    }

    /// <summary>Three particle systems (fire, smoke, embers) plus a pulsing muzzle flare, parented to a
    /// muzzle. Local space so it stays on the moving squad. No lights, no imported textures - the flame
    /// texture is Prims.FlameTexture(), generated once and shared with every FlameStream instance.</summary>
    public class FlameStream : MonoBehaviour
    {
        ParticleSystem fire, smoke, embers;
        Transform glow;
        Renderer glowR;
        readonly MaterialPropertyBlock glowBlock = new MaterialPropertyBlock();
        bool playing;
        public string ShaderLabel { get; private set; } = "null";

        // Particles leave the muzzle at this speed; Tick(range) derives the lifetime that makes the
        // stream's reach track the weapon's actual range (so a longer range still reaches its target)
        // instead of a lifetime baked in at Build time.
        const float MuzzleSpeed = 11f;
        const float RangeOvershoot = 1.08f;
        const float MinLifetime = 0.22f;

        // The gameplay damage cone (WeaponDef.cone) is intentionally wide for hit detection; the visual jet
        // must read as a tight directed stream, so it uses its own narrower half-angle instead of deriving
        // one from the damage cone.
        const float VisualConeDeg = 8f;

        public void Build()
        {
            var mat = Effects.FlameMaterial();
            ShaderLabel = Prims.ShaderName(mat);

            fire = BuildFire(VisualConeDeg, mat);
            smoke = BuildSmoke(VisualConeDeg);
            embers = BuildEmbers(VisualConeDeg, mat);
            BuildGlow(mat);
        }

        ParticleSystem BuildFire(float coneDeg, Material mat)
        {
            var go = new GameObject("Fire");
            go.transform.SetParent(transform, false);
            var p = go.AddComponent<ParticleSystem>();
            p.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = p.main;
            main.playOnAwake = false;
            main.loop = true;
            main.prewarm = false;
            main.duration = 1f;
            main.startLifetime = 0.4f;
            main.startSpeed = MuzzleSpeed;
            main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.2f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, 360f * Mathf.Deg2Rad);
            main.startColor = Color.white;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.maxParticles = 220;
            main.gravityModifier = -0.05f;
            var em = p.emission;
            em.enabled = false;
            em.rateOverTime = 180f;
            var shape = p.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = coneDeg;
            shape.radius = 0.045f;
            var size = p.sizeOverLifetime;
            size.enabled = true;
            // 0.2m start size growing to at most ~0.7m at the tip (3.5x over lifetime).
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 3.5f)));
            var rot = p.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-120f * Mathf.Deg2Rad, 120f * Mathf.Deg2Rad);
            var noise = p.noise;
            noise.enabled = true;
            noise.strength = 0.22f;
            noise.frequency = 0.6f;
            noise.scrollSpeed = 1.1f;
            noise.damping = true;
            noise.quality = ParticleSystemNoiseQuality.Low;
            var col = p.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1f, 0.97f, 0.9f), 0f),
                    new GradientColorKey(new Color(1f, 0.86f, 0.25f), 0.25f),
                    new GradientColorKey(new Color(1f, 0.46f, 0.08f), 0.55f),
                    new GradientColorKey(new Color(0.5f, 0.08f, 0.03f), 0.8f),
                    new GradientColorKey(new Color(0.3f, 0.05f, 0.02f), 1f),
                },
                new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(0.85f, 0.3f),
                    new GradientAlphaKey(0.4f, 0.7f),
                    new GradientAlphaKey(0f, 1f),
                });
            col.color = g;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            Effects.PrepareRenderer(rend, mat);
            // Velocity-stretched billboards make the stream read as a directed jet rather than a cloud of
            // round puffs; skip gracefully if the resolved shader can't render a stretched mesh correctly.
            rend.renderMode = ParticleSystemRenderMode.Stretch;
            rend.lengthScale = 1.5f;
            rend.velocityScale = 0.05f;
            return p;
        }

        ParticleSystem BuildSmoke(float coneDeg)
        {
            var go = new GameObject("Smoke");
            go.transform.SetParent(transform, false);
            var p = go.AddComponent<ParticleSystem>();
            p.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = p.main;
            main.playOnAwake = false;
            main.loop = true;
            main.prewarm = false;
            main.duration = 1f;
            main.startLifetime = 0.9f;
            main.startSpeed = 1.6f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.25f, 0.45f);
            main.startColor = new Color(0.3f, 0.29f, 0.27f, 0.35f);
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.maxParticles = 40;
            main.gravityModifier = -0.25f;
            var em = p.emission;
            em.enabled = false;
            em.rateOverTime = 11f;
            var shape = p.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = coneDeg * 0.7f;
            shape.radius = 0.05f;
            var col = p.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(0.32f, 0.3f, 0.28f), 0f), new GradientColorKey(new Color(0.18f, 0.17f, 0.16f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.3f, 0.3f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            // Non-additive alpha blend (true transparency, not glowing) via Prims' shared alpha-blend
            // particle shader - a unique instance so tinting/texturing it doesn't bleed into the shared one.
            var smokeBase = Prims.SharedAlphaBlend();
            var smokeMat = smokeBase != null ? new Material(smokeBase) : Prims.Mat(new Color(0.3f, 0.29f, 0.27f, 0.3f), true);
            Prims.SetAnyTexture(smokeMat, Prims.FlameTexture());
            var rend = go.GetComponent<ParticleSystemRenderer>();
            Effects.PrepareRenderer(rend, smokeMat);
            rend.maxParticleSize = 0.9f;
            return p;
        }

        ParticleSystem BuildEmbers(float coneDeg, Material mat)
        {
            var go = new GameObject("Embers");
            go.transform.SetParent(transform, false);
            var p = go.AddComponent<ParticleSystem>();
            p.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = p.main;
            main.playOnAwake = false;
            main.loop = true;
            main.prewarm = false;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.4f, 0.7f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 5.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.09f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.85f, 0.35f), new Color(1f, 0.45f, 0.08f));
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.maxParticles = 45;
            main.gravityModifier = 0.55f; // sparks arc and fall, unlike the rising fire/smoke
            var em = p.emission;
            em.enabled = false;
            em.rateOverTime = 60f;
            var shape = p.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = coneDeg * 1.1f;
            shape.radius = 0.05f;
            var col = p.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.4f, 0.07f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            Effects.PrepareRenderer(go.GetComponent<ParticleSystemRenderer>(), mat);
            return p;
        }

        void BuildGlow(Material mat)
        {
            var go = Prims.Part(PrimitiveType.Quad, transform, new Vector3(0f, 0.02f, 0.08f), Vector3.one * 0.4f, mat);
            go.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            go.AddComponent<FaceCamera>();
            glow = go.transform;
            glowR = go.GetComponent<Renderer>();
            glowR.enabled = false;
        }

        public void SetPlaying(bool on)
        {
            if (fire == null || on == playing) return;
            playing = on;
            SetEmitting(fire, on);
            SetEmitting(smoke, on);
            SetEmitting(embers, on);
            if (glowR != null) glowR.enabled = on;
        }

        static void SetEmitting(ParticleSystem p, bool on)
        {
            if (p == null) return;
            var em = p.emission;
            em.enabled = on;
            if (on) p.Play(true);
            else p.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        public void Tick(float range)
        {
            if (!playing || fire == null) return;
            float scaleZ = Mathf.Max(0.001f, transform.lossyScale.z);
            float worldRange = range / scaleZ;
            float lifetime = Mathf.Max(MinLifetime, worldRange * RangeOvershoot / MuzzleSpeed);

            var main = fire.main;
            main.startLifetime = lifetime;

            if (smoke != null)
            {
                var sm = smoke.main;
                sm.startLifetime = lifetime * 2.2f;
                smoke.transform.localPosition = new Vector3(0f, 0.15f, worldRange * 0.75f);
            }
            if (embers != null)
            {
                var em = embers.main;
                em.startLifetime = new ParticleSystem.MinMaxCurve(lifetime * 0.5f, lifetime * 0.85f);
            }
            if (glow != null)
            {
                float pulse = 0.78f + 0.3f * Mathf.PerlinNoise(Time.time * 7.3f, 0.5f);
                glow.localScale = Vector3.one * (0.38f * pulse);
                glowBlock.Clear();
                var c = new Color(1f, 0.82f, 0.35f, pulse);
                glowBlock.SetColor("_Color", c);
                glowBlock.SetColor("_TintColor", c);
                glowBlock.SetColor("_BaseColor", c);
                if (glowR != null) glowR.SetPropertyBlock(glowBlock);
            }
        }
    }
}
