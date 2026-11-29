using UnityEngine;

namespace OutpostZero
{
    /// <summary>Organic crowd behind the hero: a full-circle golden-angle phyllotaxis ("sunflower") pack,
    /// sheared into a cardioid (heart-curve) teardrop so the whole blob stays strictly behind Rook with its
    /// single cusp right at his back - unlike the old back-half rejection filter (which had to scan roughly
    /// 2x as many raw spiral candidates as slots to find ones landing in the back half, O(visible^2) overall
    /// once visible got into the hundreds), slot i maps straight onto golden-angle index i, so this is O(1)
    /// per slot regardless of how many soldiers are visible. Small fixed per-soldier jitter (hashed from slot
    /// index, not re-rolled every frame) and a slow per-slot-phased breathing drift make a small pack read as
    /// a loose, living huddle; both fade to 0 once the pack is dense (see DenseOn/DenseOff) so a
    /// shoulder-to-shoulder 100+ blob doesn't shimmer or nudge into overlap. Soldier.Tick's SmoothDamp
    /// already supplies the lag chasing a moving slot; the steer-driven sway below is layered on top so the
    /// outer edge of the pack leans into a turn instead of the whole block snapping sideways together.
    /// </summary>
    public static class Formation
    {
        // Shoulder-to-shoulder width of the rigged soldier model at its in-game scale - SpacingFor never
        // returns less than this, regardless of what Tuning's squadSpacingMin is set to, so even the
        // tightest 120-soldier pack only lets shoulders slightly overlap rather than interpenetrate.
        // Scaled down with SoldierAvatar.TargetHeight's Nov 2026 shrink (device feedback: squad read too
        // big/spread for a "5% of road width" Last War look) - public so SquadController.TouchesBody's
        // soldier contact radius can't drift apart from the body size this was actually tuned against.
        public const float BodyWidth = 0.25f;
        const float GoldenAngle = 2.39996323f; // 137.5 degrees, in radians - classic sunflower packing step
        // Minimum clearance straight behind Rook's own back, independent of the pack's radius - without
        // this floor a soldier could land at almost zero depth offset from Rook.
        const float FrontGap = 0.8f;
        const float Jitter = 0.12f;
        // Above DenseOn, jitter/breathe linearly fade to 0 by DenseOff so a shoulder-to-shoulder pack never
        // shimmers or nudges itself into overlap.
        const int DenseOn = 40, DenseOff = 90;
        // A single soldier (or Rook alone) gets the loosest (Tuning squadSpacingMax) spacing; spacing
        // bottoms out (squadSpacingMin) by the time the squad reaches its visible cap.
        const int LooseCount = 1;
        const int TightCount = SquadController.MaxVisible;

        /// <summary>Spacing between soldier centers for a squad currently showing `visibleCount` bodies:
        /// loose for small squads, continuously tightening toward a still non-overlapping minimum by the
        /// time the squad reaches its visible cap. Plain linear interpolation (not smoothstep) on purpose -
        /// smoothstep's zero derivative at both ends reads as a flat "bucket" near 1 and near the cap, which
        /// is exactly the "not visibly dynamic" complaint this was tuned against. Callers are expected to
        /// ease their own spacing value toward this target over time (see SquadController.spacing) rather
        /// than snap to it the instant Count changes, so the whole pack doesn't jump in one frame.</summary>
        public static float SpacingFor(int visibleCount)
        {
            float min = Mathf.Max(BodyWidth, Tuning.Current.squadSpacingMin);
            float max = Mathf.Max(min, Tuning.Current.squadSpacingMax);
            float t = Mathf.InverseLerp(LooseCount, TightCount, visibleCount);
            return Mathf.Lerp(max, min, t);
        }

        public static Vector3 Offset(int i, int visibleCount, float steer, float spacing, float time)
        {
            if (i == 0) return new Vector3(0f, 0f, 0.15f);

            // Slot i is the i-th point of the unmodified golden-angle spiral, taken directly - no
            // rejection/rescan, so this is O(1) no matter how many soldiers are visible.
            float angle = i * GoldenAngle;
            float sin = Mathf.Sin(angle), cos = Mathf.Cos(angle);
            float r = spacing * Mathf.Sqrt(i);

            float calm = 1f - Mathf.Clamp01(Mathf.InverseLerp(DenseOn, DenseOff, visibleCount));
            float sway = steer * Mathf.Min(0.22f, r * 0.05f);
            // Slow sine drift, phased per slot (via Hash) so soldiers don't breathe in lockstep - small
            // enough next to Jitter/spacing that it never opens a gap wide enough to read as overlap risk.
            float breathe = Mathf.Sin(time * 0.55f + Hash(i, 3) * Mathf.PI) * 0.05f * calm;
            float jitter = Jitter * calm;

            float x = cos * r - sway + Hash(i, 1) * jitter + breathe;
            // Shearing z by -(1 - sin)*r instead of the raw sin*r folds the full circle into a cardioid
            // whose single cusp sits right behind Rook: for every angle, sin <= 1, so z is always <=
            // -FrontGap regardless of radius - the pack can spiral all the way around him without any slot
            // ever landing ahead of its leader.
            float z = -(1f - sin) * r - FrontGap + Hash(i, 2) * jitter + breathe * 0.5f;
            return new Vector3(x, 0f, z);
        }

        /// <summary>Cheap deterministic pseudo-random in [-1, 1], stable per slot index so the huddle's
        /// organic look doesn't crawl frame to frame.</summary>
        static float Hash(int i, int seed)
        {
            unchecked
            {
                int h = i * 374761393 + seed * 668265263;
                h = (h ^ (h >> 13)) * 1274126177;
                return ((h & 0x7fffffff) / (float)int.MaxValue) * 2f - 1f;
            }
        }

        // True sunflower radius for `visible` slots - slot i maps directly onto spiral index i now (no
        // scan-inflation factor needed), so the outermost slot's own radius is exactly spacing*sqrt(visible).
        // Plus a small edge margin. Callers (SquadController.Radius, the boss standoff math, shield wall
        // width) rely on this staying comfortably under roadHalfWidth at the 120-soldier cap. Trailing pad
        // dropped from 0.4 to 0.15 alongside the smaller BodyWidth/squadSpacingMin so the 120-soldier blob
        // reads as roughly half the 10m road's width (~56-60% coverage) instead of edge-to-edge.
        public static float Radius(int visible, float spacing) => spacing * Mathf.Sqrt(Mathf.Max(1, visible)) + 0.15f;
    }
}
