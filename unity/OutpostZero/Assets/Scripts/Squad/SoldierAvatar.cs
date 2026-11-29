using UnityEngine;

namespace OutpostZero
{
    /// <summary>Visual body for one rank-and-file squad member. Tries the rigged Meshy FBX first (one shared
    /// material and import settings tuned for a crowd of up to 120, unlike Rook's single hero-grade body), falling
    /// back to the old primitive body if Resources.Load misses so a partial checkout never breaks the squad.</summary>
    public class SoldierAvatar
    {
        public Transform Root;
        public WeaponVisual Weapon;
        public HeroAnimator Anim;

        /// <summary>True for the rigged Meshy model (has its own run/idle clips), false for the code-built
        /// primitive fallback (still wants the procedural bob Soldier.Tick applies to its root).</summary>
        public bool IsRigged => Anim != null;

        // Tuned against RookAvatar's own in-gameplay height (RiggedTargetHeight), not life-size, so soldiers
        // read as clearly smaller than their commander instead of to-scale with him. QA screenshots at 0.825
        // showed the squad reading almost as tall as Rook once camera-distance perspective was factored in
        // (soldiers sit closer to the camera than he does), swallowing him entirely at big squad sizes.
        // Dropped further (0.62 -> 0.40) on device feedback (Nov 2026): even at 60-65% the squad still read
        // too big and too spread across the road - Last War's own reference reads soldiers at roughly 5% of
        // road width, packed into a compact blob behind the leader. See Formation.BodyWidth/squadSpacingMin
        // for the matching spacing/hit-radius shrink.
        const float HeightRatioToRook = 0.40f;
        // Public so Zombie/Boss can derive their own target heights off the squad's actual scale instead of
        // a separately-tuned number that could drift apart from it (see Zombie.TargetHeight/BossTargetHeight).
        public const float TargetHeight = RookAvatar.RiggedTargetHeight * HeightRatioToRook;

        static Material sharedMaterial;
        static bool loggedScale;

        // Past this many visible bodies, extra soldiers get the cheaper skin quality/LOD pass below - the
        // squad's own slot index (not actual camera distance) is used as a stable, free-to-compute stand-in
        // for "lower visual priority", since computing real distances for 120 bodies every spawn isn't worth
        // it for a crowd this size.
        const int LodThreshold = 36;

        public static SoldierAvatar Build(Transform parent, int index)
        {
            return BuildRigged(parent, index) ?? BuildPrimitive(parent);
        }

        static SoldierAvatar BuildRigged(Transform parent, int index)
        {
            var prefab = Resources.Load<GameObject>("Models/Soldier/soldier");
            if (prefab == null) return null;

            var go = Object.Instantiate(prefab);
            go.name = "Body";
            var root = go.transform;
            root.SetParent(parent, false);

            var animator = go.GetComponentInChildren<Animator>();
            var skinned = go.GetComponentInChildren<SkinnedMeshRenderer>();
            if (animator == null || skinned == null) { Object.Destroy(go); return null; }
            animator.applyRootMotion = false;
            bool lod = index > LodThreshold;
            // CullCompletely used to apply past LodThreshold, but Unity's own visibility test for both the
            // animator culling state and the SkinnedMeshRenderer's render-or-skip decision is driven by the
            // same renderer bounds; a sideways steer moving the whole squad in x faster than those bounds
            // got re-evaluated (see updateWhenOffscreen below) made soldiers blink out and pop back for a
            // few frames. AlwaysAnimate for every soldier removes that failure mode entirely - the Bone1
            // skin quality / LowDetail graph-rate halving below are the actual, safe perf levers instead.
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            var bounds = Prims.CombinedBounds(root);
            if (bounds == null) { Object.Destroy(go); return null; }
            root.localScale = Vector3.one * (TargetHeight / Mathf.Max(0.01f, bounds.Value.size.y));
            if (!loggedScale) { loggedScale = true; Debug.Log("[SCALE] soldier height=" + (bounds.Value.size.y * root.localScale.y)); }
            var mat = RiggedMaterial();
            var renderers = go.GetComponentsInChildren<Renderer>();
            for (int i = 0; i < renderers.Length; i++)
            {
                renderers[i].sharedMaterial = mat;
                // Up to 120 of these on a phone: no shadow casting and the cheapest skin quality that still
                // reads fine at this body size; soldiers past LodThreshold drop a further notch (Bone1) since
                // they're the deepest, least-prominent part of the crowd.
                renderers[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (renderers[i] is SkinnedMeshRenderer smr)
                {
                    smr.quality = lod ? SkinQuality.Bone1 : SkinQuality.Bone2;
                    // updateWhenOffscreen=false (the old setting) skips recomputing world bounds while the
                    // renderer is deemed off-screen, so its cached bounds go stale the instant a steer moves
                    // the squad sideways - Unity's frustum test then uses a bounds box that no longer
                    // matches the body's actual position and intermittently culls it even though it's
                    // plainly on screen. Always recomputing is the real fix for that; the weapon socket
                    // riding the hand bone also means the bind-pose localBounds can be a bit tight around
                    // the gun's reach, so it's inflated too as a second line of defense.
                    smr.updateWhenOffscreen = true;
                    var lb = smr.localBounds;
                    lb.Expand(0.6f);
                    smr.localBounds = lb;
                }
            }

            // Same hand-bone socket convention as RookAvatar.BuildRigged: zero local offset, so the socket
            // just rides the hand bone's rotation exactly - HeroAnimator.LockAimPose forces that bone back
            // to a fixed forward-facing pose every frame instead of letting the Running/Run_and_Shoot clip's
            // own arm swing carry the rifle through random angles.
            var handBone = RookAvatar.FindDeep(root, "mixamorig:RightHand");
            if (handBone == null) Debug.LogWarning("[Outpost Zero] soldier.fbx has no mixamorig:RightHand bone; weapon will attach to the body root instead of the hand.");
            var socket = new GameObject("WeaponSocket").transform;
            socket.SetParent(handBone != null ? handBone : root, false);
            socket.localPosition = Vector3.zero;
            socket.localRotation = Quaternion.identity;

            var avatar = new SoldierAvatar { Root = root };
            // Same body-blow-up factor as RookAvatar.BuildRigged, so the squad's rifles read at the same
            // proportions as the hero's instead of as a tiny sliver lost against the inflated rigged body.
            // This is a fixed multiplier on top of the socket's inherited ancestor scale (root.localScale
            // above, set from TargetHeight) rather than a replacement for it, so the gun-to-body ratio stays
            // constant and the rifle shrinks right along with TargetHeight - it never needs to be touched
            // separately when HeightRatioToRook changes.
            avatar.Weapon = WeaponVisual.Create(socket, false, Vector3.zero, RookAvatar.GameplayScale);
            var anim = go.AddComponent<HeroAnimator>();
            avatar.Anim = anim.Build(animator, "Models/Soldier/soldier") ? anim : null;
            if (avatar.Anim == null) Object.Destroy(anim);
            else
            {
                avatar.Anim.LockHipsHeight(RookAvatar.FindDeep(root, "mixamorig:Hips"));
                avatar.Anim.LockAimPose(root,
                    RookAvatar.FindDeep(root, "mixamorig:RightArm"), RookAvatar.FindDeep(root, "mixamorig:RightForeArm"), handBone,
                    RookAvatar.FindDeep(root, "mixamorig:LeftArm"), RookAvatar.FindDeep(root, "mixamorig:LeftForeArm"), RookAvatar.FindDeep(root, "mixamorig:LeftHand"),
                    RookAvatar.FindDeep(root, "mixamorig:Spine2"));
                // Slight per-soldier speed jitter plus a randomized run-cycle start phase (see HeroAnimator.
                // Play's startTime) so a crowd of otherwise-identical rigs doesn't move in lockstep.
                avatar.Anim.Speed = Random.Range(0.92f, 1.08f);
                avatar.runStartTime = Random.Range(0f, 1f);
                // Deepest, least-prominent part of the pack: the PlayableGraph only actually evaluates every
                // other frame (see HeroAnimator.LowDetail), halving its per-frame cost.
                avatar.Anim.LowDetail = lod;
            }

            return avatar;
        }

        float runStartTime;

        static Material RiggedMaterial()
        {
            if (sharedMaterial != null) return sharedMaterial;
            var shader = Prims.FindShader("Standard");
            Material mat = shader != null ? new Material(shader) : Prims.Mat(Color.white, true);
            var tex = Resources.Load<Texture2D>("Models/Soldier/soldier");
            if (tex != null && mat != null) mat.mainTexture = tex;
            if (mat != null)
            {
                // The scene's ambient (OutpostSceneBuilder) is tuned in Gamma color space (ProjectSettings
                // m_ActiveColorSpace: 0), where bright sky-ambient plus the directional sun sum to well past
                // 1.0 on upward-facing surfaces with no linear-space falloff to soften it. The soldier
                // texture's khaki (~0.67 sRGB) clips to near-white there while Rook's darker teal/gunmetal
                // palette doesn't - same material recipe, same light, different result. A flat albedo tint
                // pulls the khaki back under the clip point without touching global lighting (which every
                // other already-reviewed scene element depends on). Glossiness/Metallic dropped near zero so
                // the rounded helmet doesn't pick up a bright specular highlight on top of that - the
                // reference art is a flat/matte stylized render, not a glossy plastic one.
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", new Color(0.72f, 0.7f, 0.64f));
                if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.04f);
                if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
                // Harmless even though skinned renderers can't actually batch via GPU instancing - this is
                // the one shared material every soldier body uses, so the flag costs nothing to set.
                mat.enableInstancing = true;
            }
            sharedMaterial = mat;
            return sharedMaterial;
        }

        static SoldierAvatar BuildPrimitive(Transform parent)
        {
            var avatar = new SoldierAvatar();
            var go = new GameObject("Body");
            go.transform.SetParent(parent, false);
            avatar.Root = go.transform;
            var t = avatar.Root;

            Prims.Box(t, new Vector3(0, 0.16f, 0), new Vector3(0.36f, 0.32f, 0.24f), Palette.Gunmetal);
            Prims.Box(t, new Vector3(0, 0.55f, 0), new Vector3(0.42f, 0.5f, 0.3f), Palette.Teal);
            Prims.Part(PrimitiveType.Sphere, t, new Vector3(0, 0.98f, 0), Vector3.one * 0.38f, Prims.Mat(Palette.TealDark));
            // Rescaled to the same TargetHeight the rigged body targets (measured off these boxes' own
            // combined bounds, same recipe as BuildRigged) rather than left at this geometry's native ~1.17m -
            // the fallback must read the same size as the rigged body, not whatever its hand-placed box
            // coordinates happen to add up to. Measured before the weapon is parented on so the weapon's own
            // bounds don't skew the body height reading.
            var bounds = Prims.CombinedBounds(t);
            if (bounds.HasValue) t.localScale = Vector3.one * (TargetHeight / Mathf.Max(0.01f, bounds.Value.size.y));
            avatar.Weapon = WeaponVisual.Create(t, false, new Vector3(0.18f, 0.62f, 0.18f));
            return avatar;
        }

        /// <summary>Running while the squad is actually moving forward, Idle otherwise (parked at the boss,
        /// menu, defeat); no-op on the primitive body (Anim is null), which has no locomotion clips of its own.</summary>
        public void Tick(bool moving)
        {
            Anim?.Play(moving ? "Running" : "Idle", true, moving ? runStartTime : 0f);
        }
    }
}
