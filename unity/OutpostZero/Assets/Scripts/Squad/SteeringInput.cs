using UnityEngine;

namespace OutpostZero
{
    /// <summary>Last War-style steering: exposes TargetX (world-space), not a one-frame pixel delta - touch
    /// events don't arrive every render frame, so a delta-based model either reads as a stepped jump (a big
    /// accumulated pixel delta landing on one frame) or stalls (a frame with no event getting delta=0).
    /// TargetX instead tracks where the finger currently is relative to where the drag started, so
    /// SquadController's own exponential follow (see Update) is what actually smooths the motion. Touch or
    /// mouse drag steers the squad; arrow keys / A-D also work in the editor. Uses the legacy Input Manager
    /// (default for new projects).</summary>
    public class SteeringInput : MonoBehaviour
    {
        /// <summary>This frame's desired world-space x for the squad leader. SquadController follows this
        /// with its own smoothing and clamps to the road edges - never clamped or smoothed here.</summary>
        public float TargetX { get; private set; }

        float halfWidth = 5f;
        float startPx, startX;
        bool grabbed, wasHeld;

        // QA hook (QaShotRunner, outside this repo): when set this frame, overrides hardware touch/mouse
        // so the scripted drag is the only pointer source for that frame. A frame where this is never
        // called (the irregular-touch case) falls through to hardware touch/mouse, which QA scripting
        // doesn't drive - so TargetX is simply left unchanged, exactly like a dropped real touch event.
        bool qaActive, qaPressed;
        float qaPointerX;

        public void Init(float roadHalfWidth) { halfWidth = roadHalfWidth; }

        /// <summary>Drives the same down/held/pixel path as a real touch, for QA scripting: pressed=true
        /// is held, a false-to-true transition is a down/re-grab, pressed=false is lift. Call every frame
        /// while scripting a drag - if never called, hardware touch/mouse drives steering as normal.</summary>
        public void QaSetPointer(float pixelX, bool pressed)
        {
            qaActive = true;
            qaPointerX = pixelX;
            qaPressed = pressed;
        }

        void Update()
        {
            if (GameManager.I == null || !GameManager.I.IsPlaying)
            {
                grabbed = wasHeld = false; qaActive = false; return;
            }
            bool held; float px;
            if (qaActive) { held = qaPressed; px = qaPointerX; }
            else if (Input.touchCount > 0)
            {
                var t = Input.GetTouch(0); px = t.position.x;
                held = t.phase != TouchPhase.Ended && t.phase != TouchPhase.Canceled;
            }
            else { px = Input.mousePosition.x; held = Input.GetMouseButton(0); }
            qaActive = false;

            bool down = held && !wasHeld;
            if (down)
            {
                // A touch/mouse-down (or a re-grab after lift) just resets the reference pixel/target pair -
                // it never moves the squad on its own frame, and capturing the CURRENT TargetX (not 0 or the
                // squad's live x) means a re-grab can never yank the target to wherever the finger happens
                // to land.
                grabbed = !GameUI.PointerOverButton(px);
                startPx = px;
                startX = TargetX;
            }
            else if (held && grabbed)
            {
                float pixelToWorld = (2f * halfWidth) / Screen.width; // full-screen-width drag = full road width
                TargetX = startX + (px - startPx) * pixelToWorld;
            }
            if (!held) grabbed = false;
            wasHeld = held;

            // Editor-only fallback, not the phone path: a constant world-units-per-second nudge.
            float k = Input.GetAxisRaw("Horizontal");
            if (Mathf.Abs(k) > 0.1f) TargetX += k * 8f * Time.deltaTime;

            if (Input.GetKeyDown(KeyCode.Space)) GetComponent<HeroRook>()?.ActivateShield();
        }
    }
}
