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
            TickRings(dt);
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
            float pulse = 0.75f + 0.25f * Mathf.Sin(Time.time * 14f);
            float size = Mathf.Lerp(0.18f, 0.55f, grow) * pulse;
            var c = new Color(1f, 0.35f, 0.1f, Mathf.Lerp(0.25f, 0.85f, grow));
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

        // ---------------- shockwave ring ----------------
        const int RingCount = 3;
        const float RingDuration = 0.45f, RingStart = 0.5f, RingEnd = 9f;
        static Transform[] ringT; static Renderer[] ringR; static float[] ringLife; static int ringCursor;
        static Material ringMat;

        static void EnsureRing()
        {
            if (ringT != null) return;
            var baseMat = Prims.SharedAdditive();
            ringMat = baseMat != null ? new Material(baseMat) : Prims.Unlit(new Color(1f, 0.5f, 0.15f));
            var tex = Prims.RingTexture();
            if (tex != null) ringMat.SetTexture("_MainTex", tex);
            ringT = new Transform[RingCount]; ringR = new Renderer[RingCount]; ringLife = new float[RingCount];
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

        public static void Shockwave(Vector3 point)
        {
            EnsureTicker(); EnsureRing();
            int i = ringCursor; ringCursor = (ringCursor + 1) % RingCount;
            ringT[i].position = point + Vector3.up * 0.03f;
            ringT[i].localScale = Vector3.one * RingStart;
            ringT[i].gameObject.SetActive(true);
            ringLife[i] = RingDuration;
        }

        static void TickRings(float dt)
        {
            if (ringT == null) return;
            for (int i = 0; i < RingCount; i++)
            {
                if (ringLife[i] <= 0f) continue;
                ringLife[i] -= dt;
                float u = 1f - Mathf.Clamp01(ringLife[i] / RingDuration);
                ringT[i].localScale = Vector3.one * Mathf.Lerp(RingStart, RingEnd, u);
                var c = new Color(1f, 0.55f, 0.2f, (1f - u) * 0.8f);
                block.Clear();
                block.SetColor("_Color", c); block.SetColor("_TintColor", c); block.SetColor("_BaseColor", c);
                ringR[i].SetPropertyBlock(block);
                if (ringLife[i] <= 0f) ringT[i].gameObject.SetActive(false);
            }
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
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 0.9f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 3.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.5f, 1.1f);
            main.startColor = new Color(0.46f, 0.38f, 0.3f, 0.35f);
            main.gravityModifier = -0.1f;
            main.maxParticles = 48;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = dustPs.emission; em.rateOverTime = 0;
            var shape = dustPs.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Hemisphere; shape.radius = 0.6f;
            var col = dustPs.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(0.5f, 0.42f, 0.33f), 0f), new GradientColorKey(new Color(0.3f, 0.26f, 0.22f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.4f, 0.25f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var baseMat = Prims.SharedAlphaBlend();
            var mat = baseMat != null ? new Material(baseMat) : Prims.Mat(new Color(0.46f, 0.38f, 0.3f, 0.3f), true);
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
            for (int i = 0; i < 24; i++)
            {
                float speed = Random.Range(1.5f, 3.2f);
                ep.velocity = new Vector3(Random.Range(-1f, 1f), Random.Range(0.3f, 1f), Random.Range(-1f, 1f)) * speed;
                dustPs.Emit(ep, 1);
            }
        }

        // ---------------- rock debris (small dark chunks, gravity, short life) ----------------
        const int DebrisCount = 14;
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
                float sc = Random.Range(0.08f, 0.18f);
                t.localScale = new Vector3(sc, sc * 0.7f, sc);
                t.rotation = Random.rotation;
                float a = Random.Range(0f, Mathf.PI * 2f), s = Random.Range(2f, 5f);
                debrisV[i] = new Vector3(Mathf.Cos(a) * s, Random.Range(3f, 5.5f), Mathf.Sin(a) * s);
                debrisLife[i] = Random.Range(0.35f, 0.6f);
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

        // ---------------- crack decal (flat, fades over ~1.6s) ----------------
        const int CrackCount = 3;
        const float CrackDuration = 1.6f;
        static Transform[] crackT; static Renderer[] crackR; static float[] crackLife; static int crackCursor;
        static Material crackMat;

        static void EnsureCrack()
        {
            if (crackT != null) return;
            var baseMat = Prims.SharedAlphaBlend();
            crackMat = baseMat != null ? new Material(baseMat) : Prims.Mat(new Color(0.05f, 0.04f, 0.03f, 0.85f), true);
            Prims.SetAnyTexture(crackMat, Prims.CrackTexture());
            crackMat.SetColor("_TintColor", new Color(1f, 1f, 1f, 0.85f));
            crackMat.SetColor("_Color", new Color(1f, 1f, 1f, 0.85f));
            crackT = new Transform[CrackCount]; crackR = new Renderer[CrackCount]; crackLife = new float[CrackCount];
            for (int i = 0; i < CrackCount; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Object.Destroy(go.GetComponent<Collider>());
                go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                go.transform.localScale = Vector3.one * 3.4f;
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
            crackT[i].position = point + Vector3.up * 0.02f;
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
                float a = Mathf.Clamp01(crackLife[i] / CrackDuration) * 0.85f;
                block.Clear();
                var c = new Color(0.05f, 0.04f, 0.03f, a);
                block.SetColor("_Color", c); block.SetColor("_BaseColor", c); block.SetColor("_TintColor", c);
                crackR[i].SetPropertyBlock(block);
                if (crackLife[i] <= 0f) crackT[i].gameObject.SetActive(false);
            }
        }
    }
}
