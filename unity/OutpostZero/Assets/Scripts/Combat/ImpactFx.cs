using UnityEngine;
using UnityEngine.Rendering;

namespace OutpostZero
{
    /// <summary>Pooled, allocation-free VFX for the boss's ground-slam impact: a pulsing wind-up glow on
    /// both fists, an expanding shockwave ring, a dust burst, a rock-debris burst, and a fading crack
    /// decal. Everything here is built once on first use and ticked by a single MonoBehaviour; Boss.cs only
    /// calls the trigger methods below, so repeated slams never allocate.</summary>
    public static class ImpactFx
    {
        class Ticker : MonoBehaviour { void Update() => Tick(Time.deltaTime); }
        static Ticker ticker;
        static void EnsureTicker()
        {
            if (ticker != null) return;
            ticker = new GameObject("ImpactFx").AddComponent<Ticker>();
        }

        static void Tick(float dt)
        {
            TickTelegraph(dt);
            TickGroundTelegraph(dt);
            TickRings(dt);
            TickFlash(dt);
            TickDebris(dt);
            TickCracks(dt);
        }

        static readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

        // ---------------- wind-up telegraph (pulsing glow on both fists) ----------------
        static Transform leftGlow, rightGlow, telegraphLeftHand, telegraphRightHand;
        static Renderer leftGlowR, rightGlowR;
        static float telegraphT, telegraphDuration;
        static bool telegraphOn;

        static void EnsureTelegraph()
        {
            if (leftGlow != null) return;
            var mat = Effects.FlameMaterial();
            leftGlow = BuildGlowQuad(mat); rightGlow = BuildGlowQuad(mat);
            leftGlowR = leftGlow.GetComponent<Renderer>(); rightGlowR = rightGlow.GetComponent<Renderer>();
        }

        static Transform BuildGlowQuad(Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(go.GetComponent<Collider>());
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            go.AddComponent<FaceCamera>();
            go.SetActive(false);
            return go.transform;
        }

        /// <summary>Starts the pulsing orange-red fist glow, growing toward impact over `duration` seconds.
        /// Either hand may be null (falls back to just the other fist); call TelegraphCancel if the slam
        /// gets interrupted before impact.</summary>
        public static void TelegraphStart(Transform leftHand, Transform rightHand, float duration)
        {
            EnsureTicker(); EnsureTelegraph();
            telegraphLeftHand = leftHand; telegraphRightHand = rightHand;
            telegraphDuration = Mathf.Max(0.01f, duration);
            telegraphT = telegraphDuration;
            telegraphOn = true;
            leftGlow.gameObject.SetActive(leftHand != null);
            rightGlow.gameObject.SetActive(rightHand != null);
        }

        public static void TelegraphCancel()
        {
            telegraphOn = false;
            if (leftGlow != null) leftGlow.gameObject.SetActive(false);
            if (rightGlow != null) rightGlow.gameObject.SetActive(false);
        }

        static void TickTelegraph(float dt)
        {
            if (!telegraphOn) return;
            telegraphT -= dt;
            if (telegraphT <= 0f) { TelegraphCancel(); return; }
            float grow = 1f - Mathf.Clamp01(telegraphT / telegraphDuration); // 0 at start, 1 at impact
            float pulseFreq = Mathf.Lerp(10f, 26f, grow); // pulses faster as impact nears
            float pulse = 0.75f + 0.25f * Mathf.Sin(Time.time * pulseFreq);
            // Bigger and brighter than before - the faster slam cadence shortens the windup, so the glow
            // needs to read clearly in less time rather than ramping up slowly.
            float size = Mathf.Lerp(0.34f, 1.05f, grow) * pulse;
            var c = new Color(1.7f, 0.55f, 0.15f, Mathf.Lerp(0.45f, 1f, grow));
            block.Clear();
            block.SetColor("_Color", c); block.SetColor("_TintColor", c); block.SetColor("_BaseColor", c);
            if (telegraphLeftHand != null && leftGlow.gameObject.activeSelf)
            {
                leftGlow.position = telegraphLeftHand.position;
                leftGlow.localScale = Vector3.one * size;
                leftGlowR.SetPropertyBlock(block);
            }
            if (telegraphRightHand != null && rightGlow.gameObject.activeSelf)
            {
                rightGlow.position = telegraphRightHand.position;
                rightGlow.localScale = Vector3.one * size;
                rightGlowR.SetPropertyBlock(block);
            }
        }

        // ---------------- ground telegraph (pulsing warning disc under the upcoming impact point) ----------------
        // A second, clearer "stand clear" read alongside the fist glow - sized to the attack's actual
        // blast radius so it also doubles as a preview of how far the impact reaches, visible even when
        // the boss's hands are off-screen.
        static Transform groundT; static Renderer groundR;
        static float groundLife, groundDuration; static bool groundOn;
        static Vector3 groundPoint; static float groundRadius;

        static void EnsureGroundTelegraph()
        {
            if (groundT != null) return;
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            var r = go.GetComponent<Renderer>();
            var baseMat = Prims.SharedAdditive();
            var mat = baseMat != null ? new Material(baseMat) : Prims.Unlit(new Color(1f, 0.25f, 0.1f));
            Prims.SetAnyTexture(mat, Prims.SoftCircle());
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            go.SetActive(false);
            groundT = go.transform; groundR = r;
        }

        public static void GroundTelegraphStart(Vector3 point, float radius, float duration)
        {
            EnsureTicker(); EnsureGroundTelegraph();
            groundPoint = point; groundRadius = Mathf.Max(0.5f, radius);
            groundDuration = Mathf.Max(0.01f, duration);
            groundLife = groundDuration;
            groundOn = true;
            groundT.gameObject.SetActive(true);
        }

        public static void GroundTelegraphCancel()
        {
            groundOn = false;
            if (groundT != null) groundT.gameObject.SetActive(false);
        }

        static void TickGroundTelegraph(float dt)
        {
            if (!groundOn) return;
            groundLife -= dt;
            if (groundLife <= 0f) { GroundTelegraphCancel(); return; }
            float grow = 1f - Mathf.Clamp01(groundLife / groundDuration); // 0 at start, 1 at impact
            float pulse = 0.8f + 0.2f * Mathf.Sin(Time.time * Mathf.Lerp(8f, 20f, grow));
            groundT.position = groundPoint + Vector3.up * 0.02f;
            groundT.localScale = Vector3.one * groundRadius * 2f * pulse;
            var c = new Color(1.3f, 0.3f, 0.12f, Mathf.Lerp(0.3f, 0.8f, grow));
            block.Clear();
            block.SetColor("_Color", c); block.SetColor("_TintColor", c); block.SetColor("_BaseColor", c);
            groundR.SetPropertyBlock(block);
        }

        // ---------------- shockwave ring (outer + a fainter, delayed inner ring) ----------------
        const int RingCount = 4;
        const float RingDuration = 0.7f, RingStart = 2.6f, RingEnd = 28f; // ~1m -> ~11m visible radius
        const float InnerRingDelay = 0.1f, InnerRingScale = 0.55f, InnerRingAlphaMul = 0.55f;
        static Transform[] ringT; static Renderer[] ringR;
        static Vector3[] ringPoint; static bool[] ringFaint, ringQueued; static float[] ringAge, ringDelay;
        static float[] ringScaleStart, ringScaleEnd, ringDuration;
        static int ringCursor;
        static Material ringMat;

        static void EnsureRing()
        {
            if (ringT != null) return;
            var baseMat = Prims.SharedAdditive();
            ringMat = baseMat != null ? new Material(baseMat) : Prims.Unlit(new Color(1f, 0.5f, 0.15f));
            var tex = Prims.RingTexture();
            if (tex != null) ringMat.SetTexture("_MainTex", tex);
            ringT = new Transform[RingCount]; ringR = new Renderer[RingCount];
            ringPoint = new Vector3[RingCount]; ringFaint = new bool[RingCount]; ringQueued = new bool[RingCount];
            ringAge = new float[RingCount]; ringDelay = new float[RingCount];
            ringScaleStart = new float[RingCount]; ringScaleEnd = new float[RingCount]; ringDuration = new float[RingCount];
            for (int i = 0; i < RingCount; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Object.Destroy(go.GetComponent<Collider>());
                go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                var r = go.GetComponent<Renderer>();
                r.sharedMaterial = ringMat;
                r.shadowCastingMode = ShadowCastingMode.Off;
                go.SetActive(false);
                ringT[i] = go.transform; ringR[i] = r;
            }
        }

        static void SpawnRing(Vector3 point, bool faint, float delay, float scaleStart, float scaleEnd, float duration)
        {
            int i = ringCursor; ringCursor = (ringCursor + 1) % RingCount;
            ringPoint[i] = point; ringFaint[i] = faint; ringDelay[i] = delay; ringAge[i] = 0f; ringQueued[i] = true;
            ringScaleStart[i] = scaleStart; ringScaleEnd[i] = scaleEnd; ringDuration[i] = duration;
            ringT[i].gameObject.SetActive(delay <= 0f);
        }

        public static void Shockwave(Vector3 point) => Shockwave(point, RingStart, RingEnd, RingDuration);

        /// <summary>Parameterized variant so other callers (e.g. the barrel explosion) can size their own
        /// ring without retuning the boss slam's RingStart/RingEnd/RingDuration defaults above.</summary>
        public static void Shockwave(Vector3 point, float startScale, float endScale, float duration)
        {
            EnsureTicker(); EnsureRing();
            SpawnRing(point, false, 0f, startScale, endScale, duration);
            SpawnRing(point, true, InnerRingDelay, startScale, Mathf.Lerp(startScale, endScale, InnerRingScale), duration);
            Flash(point);
        }

        static void TickRings(float dt)
        {
            if (ringT == null) return;
            for (int i = 0; i < RingCount; i++)
            {
                if (!ringQueued[i]) continue;
                ringAge[i] += dt;
                if (ringAge[i] < ringDelay[i]) continue;
                if (!ringT[i].gameObject.activeSelf) ringT[i].gameObject.SetActive(true);
                float t = ringAge[i] - ringDelay[i];
                float duration = ringDuration[i];
                if (t >= duration) { ringT[i].gameObject.SetActive(false); ringQueued[i] = false; continue; }
                float u = Mathf.Clamp01(t / duration);
                float eased = 1f - (1f - u) * (1f - u); // ease-out: fast expansion, slowing near the end
                ringT[i].position = ringPoint[i] + Vector3.up * 0.03f;
                ringT[i].localScale = Vector3.one * Mathf.Lerp(ringScaleStart[i], ringScaleEnd[i], eased);
                float alphaMul = ringFaint[i] ? InnerRingAlphaMul : 1f;
                var c = new Color(1f, 0.8f, 0.5f, (1f - u) * alphaMul);
                block.Clear();
                block.SetColor("_Color", c); block.SetColor("_TintColor", c); block.SetColor("_BaseColor", c);
                ringR[i].SetPropertyBlock(block);
            }
        }

        // ---------------- brief bright flash disc at the impact point ----------------
        const float FlashDuration = 0.12f, FlashSize = 3f;
        static Transform flashT; static Renderer flashR; static float flashLife;

        static void EnsureFlash()
        {
            if (flashT != null) return;
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = Prims.SharedAdditive();
            r.shadowCastingMode = ShadowCastingMode.Off;
            go.SetActive(false);
            flashT = go.transform; flashR = r;
        }

        static void Flash(Vector3 point)
        {
            EnsureFlash();
            flashT.position = point + Vector3.up * 0.04f;
            flashT.localScale = Vector3.one * FlashSize;
            flashT.gameObject.SetActive(true);
            flashLife = FlashDuration;
        }

        static void TickFlash(float dt)
        {
            if (flashT == null || flashLife <= 0f) return;
            flashLife -= dt;
            if (flashLife <= 0f) { flashT.gameObject.SetActive(false); return; }
            float a = Mathf.Clamp01(flashLife / FlashDuration);
            block.Clear();
            var c = new Color(1.6f, 1.3f, 0.9f, a);
            block.SetColor("_Color", c); block.SetColor("_TintColor", c); block.SetColor("_BaseColor", c);
            flashR.SetPropertyBlock(block);
        }

        // ---------------- dust burst (soft grey-brown, non-additive) ----------------
        static ParticleSystem dustPs;

        static void EnsureDust()
        {
            if (dustPs != null) return;
            var go = new GameObject("ImpactDust");
            dustPs = go.AddComponent<ParticleSystem>();
            dustPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = dustPs.main;
            main.playOnAwake = false;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.85f, 0.9f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 3.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(1.2f, 2.6f);
            main.startColor = new Color(0.7f, 0.62f, 0.5f, 0.75f);
            main.gravityModifier = -0.05f;
            main.maxParticles = 56;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = dustPs.emission; em.rateOverTime = 0;
            var shape = dustPs.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Hemisphere; shape.radius = 0.6f;
            var col = dustPs.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(0.7f, 0.62f, 0.5f), 0f), new GradientColorKey(new Color(0.7f, 0.62f, 0.5f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var baseMat = Prims.SharedAlphaBlend();
            var mat = baseMat != null ? new Material(baseMat) : Prims.Mat(new Color(0.7f, 0.62f, 0.5f, 0.75f), true);
            Prims.SetAnyTexture(mat, Prims.FlameTexture());
            var rend = go.GetComponent<ParticleSystemRenderer>();
            Effects.PrepareRenderer(rend, mat);
            rend.maxParticleSize = 1.5f;
        }

        public static void Dust(Vector3 point)
        {
            EnsureTicker(); EnsureDust();
            if (!dustPs.isPlaying) dustPs.Play(true);
            var ep = new ParticleSystem.EmitParams { position = point + Vector3.up * 0.15f, applyShapeToPosition = true };
            for (int i = 0; i < 40; i++)
            {
                float speed = Random.Range(1.5f, 3.2f);
                ep.velocity = new Vector3(Random.Range(-1f, 1f), Random.Range(0.15f, 0.45f), Random.Range(-1f, 1f)) * speed;
                dustPs.Emit(ep, 1);
            }
        }

        // ---------------- rock debris (small dark chunks, gravity, short life) ----------------
        const int DebrisCount = 24;
        static Transform[] debrisT; static Vector3[] debrisV; static float[] debrisLife; static int debrisCursor;
        static Material debrisMat;

        static void EnsureDebris()
        {
            if (debrisT != null) return;
            var baseMat = Prims.SharedAlphaBlend();
            debrisMat = baseMat != null ? new Material(baseMat) : Prims.Mat(new Color(0.17f, 0.14f, 0.11f), true);
            Prims.SetAnyTexture(debrisMat, Prims.SoftCircle());
            debrisMat.SetColor("_TintColor", new Color(0.17f, 0.14f, 0.11f, 1f));
            debrisMat.SetColor("_Color", new Color(0.17f, 0.14f, 0.11f, 1f));
            debrisT = new Transform[DebrisCount]; debrisV = new Vector3[DebrisCount]; debrisLife = new float[DebrisCount];
            for (int i = 0; i < DebrisCount; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Object.Destroy(go.GetComponent<Collider>());
                var r = go.GetComponent<Renderer>();
                r.sharedMaterial = debrisMat;
                r.shadowCastingMode = ShadowCastingMode.Off;
                go.SetActive(false);
                debrisT[i] = go.transform;
            }
        }

        public static void Debris(Vector3 point)
        {
            EnsureTicker(); EnsureDebris();
            for (int n = 0; n < DebrisCount; n++)
            {
                int i = debrisCursor; debrisCursor = (debrisCursor + 1) % DebrisCount;
                var t = debrisT[i];
                t.position = point + Vector3.up * 0.1f;
                float sc = Random.Range(0.25f, 0.5f);
                t.localScale = new Vector3(sc, sc * 0.7f, sc);
                t.rotation = Random.rotation;
                float a = Random.Range(0f, Mathf.PI * 2f), s = Random.Range(2f, 5f);
                debrisV[i] = new Vector3(Mathf.Cos(a) * s, Random.Range(3f, 7f), Mathf.Sin(a) * s);
                debrisLife[i] = Random.Range(0.7f, 0.8f);
                t.gameObject.SetActive(true);
            }
        }

        static void TickDebris(float dt)
        {
            if (debrisT == null) return;
            for (int i = 0; i < DebrisCount; i++)
            {
                if (debrisLife[i] <= 0f) continue;
                debrisLife[i] -= dt;
                debrisV[i].y -= 14f * dt;
                debrisT[i].position += debrisV[i] * dt;
                debrisT[i].Rotate(debrisV[i].normalized * dt * 480f, Space.World);
                if (debrisLife[i] <= 0f) debrisT[i].gameObject.SetActive(false);
            }
        }

        // ---------------- crack decal (flat, holds then fades over ~2.2s) ----------------
        const int CrackCount = 3;
        const float CrackDuration = 2.2f, CrackFadeFrac = 0.3f, CrackAlpha = 0.9f;
        static Transform[] crackT; static Renderer[] crackR; static float[] crackLife; static int crackCursor;
        static Material crackMat;

        static void EnsureCrack()
        {
            if (crackT != null) return;
            var baseMat = Prims.SharedAlphaBlend();
            crackMat = baseMat != null ? new Material(baseMat) : Prims.Mat(new Color(0.02f, 0.015f, 0.01f, CrackAlpha), true);
            Prims.SetAnyTexture(crackMat, Prims.CrackTexture());
            crackMat.SetColor("_TintColor", new Color(1f, 1f, 1f, CrackAlpha));
            crackMat.SetColor("_Color", new Color(1f, 1f, 1f, CrackAlpha));
            crackT = new Transform[CrackCount]; crackR = new Renderer[CrackCount]; crackLife = new float[CrackCount];
            for (int i = 0; i < CrackCount; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Object.Destroy(go.GetComponent<Collider>());
                go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                go.transform.localScale = Vector3.one * 5f;
                var r = go.GetComponent<Renderer>();
                r.sharedMaterial = crackMat;
                r.shadowCastingMode = ShadowCastingMode.Off;
                go.SetActive(false);
                crackT[i] = go.transform; crackR[i] = r;
            }
        }

        public static void CrackDecal(Vector3 point)
        {
            EnsureTicker(); EnsureCrack();
            int i = crackCursor; crackCursor = (crackCursor + 1) % CrackCount;
            crackT[i].position = point + Vector3.up * 0.03f;
            crackT[i].gameObject.SetActive(true);
            crackLife[i] = CrackDuration;
        }

        static void TickCracks(float dt)
        {
            if (crackT == null) return;
            for (int i = 0; i < CrackCount; i++)
            {
                if (crackLife[i] <= 0f) continue;
                crackLife[i] -= dt;
                float t = Mathf.Clamp01(crackLife[i] / CrackDuration); // 1 at start, 0 at end
                float a = (t > CrackFadeFrac ? 1f : t / CrackFadeFrac) * CrackAlpha;
                block.Clear();
                var c = new Color(0.02f, 0.015f, 0.01f, a);
                block.SetColor("_Color", c); block.SetColor("_BaseColor", c); block.SetColor("_TintColor", c);
                crackR[i].SetPropertyBlock(block);
                if (crackLife[i] <= 0f) crackT[i].gameObject.SetActive(false);
            }
        }
    }
}
