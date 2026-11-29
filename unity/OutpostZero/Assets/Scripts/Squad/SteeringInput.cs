using UnityEngine;

namespace OutpostZero
{
    /// <summary>Linear drag steering: each frame's pointer delta (in screen pixels) maps directly to a
    /// fixed amount of world-space x - no velocity cap, smoothing, acceleration, snapping, or dead zone.
    /// Touch or mouse drag steers the squad; arrow keys / A-D also work in the editor. Uses the legacy
    /// Input Manager (default for new projects).</summary>
    public class SteeringInput : MonoBehaviour
    {
        /// <summary>This frame's world-space steering delta. SquadController adds it straight to its own
        /// x and clamps once at the road edges - never clamped, smoothed, or capped here.</summary>
        public float DeltaX { get; private set; }

        float halfWidth = 5f;
        float lastPointerX;
        bool grabbed, wasHeld;

        // QA hook (QaShotRunner, outside this repo): when set this frame, overrides hardware touch/mouse
        // so the scripted drag is the only pointer source for that frame.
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
                grabbed = wasHeld = false; qaActive = false; DeltaX = 0f; return;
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

            float delta = 0f;
            bool down = held && !wasHeld;
            if (down)
            {
                // A touch/mouse-down (or a re-grab after lift) just resets the reference pixel - it never
                // moves the squad on its own frame, so lifting and pressing down somewhere else can't jump it.
                grabbed = !GameUI.PointerOverButton(px);
                lastPointerX = px;
            }
            else if (held && grabbed)
            {
                float pixelToWorld = (2f * halfWidth) / Screen.width; // full-screen-width drag = full road width
                delta = (px - lastPointerX) * pixelToWorld;
                lastPointerX = px;
            }
            if (!held) grabbed = false;
            wasHeld = held;

            // Editor-only fallback, not the phone path: a constant world-units-per-second nudge.
            float k = Input.GetAxisRaw("Horizontal");
            if (Mathf.Abs(k) > 0.1f) delta += k * 8f * Time.deltaTime;
            DeltaX = delta;

            if (Input.GetKeyDown(KeyCode.Space)) GetComponent<HeroRook>()?.ActivateShield();
        }
    }
}
