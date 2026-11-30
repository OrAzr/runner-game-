using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace OutpostZero
{
    /// <summary>
    /// Offline screenshot walker. Completely idle unless the player was launched with -qaShots,
    /// so it is safe to leave in iOS builds: that flag is never passed there.
    /// </summary>
    public class QaShotRunner : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (!HasFlag("-qaShots")) return;
            var go = new GameObject("QaShotRunner");
            DontDestroyOnLoad(go);
            go.AddComponent<QaShotRunner>();
        }

        IEnumerator Start()
        {
            var outDir = Arg("-qaOut") ?? Path.Combine(Application.persistentDataPath, "qa");
            Directory.CreateDirectory(outDir);
            AudioListener.volume = 0f;
            Application.runInBackground = true;
            Application.targetFrameRate = 60;

            var deadline = Time.unscaledTime + 20f;
            while (GameUI.I == null && Time.unscaledTime < deadline)
                yield return null;
            if (GameUI.I == null)
            {
                Fail(outDir, "GameUI never appeared");
                yield break;
            }

            if (HasFlag("-qaOffscreen")) SetupOffscreen();

            // Character select is the default landing screen.
            yield return WaitFrames(8);
            yield return Capture(outDir, "01-select");

            GameUI.I.ShowMenu();
            Canvas.ForceUpdateCanvases();
            yield return WaitFrames(4);
            yield return Capture(outDir, "02-menu");

            GameUI.I.ShowTuning();
            Canvas.ForceUpdateCanvases();
            yield return WaitFrames(6);
            yield return Capture(outDir, "03-tuning-top");

            var scroll = FindTuningScroll();
            if (scroll != null)
            {
                scroll.verticalNormalizedPosition = 0.5f;
                Canvas.ForceUpdateCanvases();
                yield return WaitFrames(4);
                yield return Capture(outDir, "04-tuning-mid");

                scroll.verticalNormalizedPosition = 0f;
                Canvas.ForceUpdateCanvases();
                yield return WaitFrames(4);
                yield return Capture(outDir, "05-tuning-bottom");
            }
            else
            {
                File.WriteAllText(Path.Combine(outDir, "WARN-no-scroll.txt"),
                    "Tuning ScrollRect was not found; mid/bottom shots skipped.");
            }

            if (GameManager.I == null)
            {
                Fail(outDir, "GameManager missing; cannot start a run");
                yield break;
            }

            // Full end-to-end pass: road, gates, zombies, boss fight, end screen, all in one unbroken run.
            // Levels.Build returns the short QA layout automatically while -qaShots is set (see
            // LevelConfig.cs), so this reaches the boss in ~25s instead of the shipped level's ~35s+.
            var gm = GameManager.I;
            // The default 1-soldier start (Tuning.Current.startingSquadSize) is too thin to reliably survive
            // the QA level's early zombie group once a zombie's aggroRange closes the gap faster than the
            // squad can out-walk it; rebuilding with a bigger starting squad here (rather than in
            // LevelConfig.QaLevel's startCount, which Tuning.Apply overwrites unconditionally right after
            // Levels.Build returns it) gives this E2E pass a reliable buffer without touching shipped tuning.
            Tuning.Current.startingSquadSize = Mathf.RoundToInt(Levels.QaArg("-qaStartSquad", 6f));
            bool realBoss = Levels.QaArg("-qaBossHp", 0f) > 0f; // -qaBossHp N: real-length boss fight, more frames
            gm.BuildRun();
            gm.StartRun();
            Canvas.ForceUpdateCanvases();

            yield return new WaitForSecondsRealtime(1f);
            yield return Capture(outDir, "06-early-road");

            float gateZ = gm.level.gates.Count > 0 ? gm.level.gates[0].distance : 20f;
            yield return WaitUntil(() => gm.State != GameState.Running || gm.Distance >= gateZ + 2f, 15f);
            yield return Capture(outDir, "07-gate-pass");

            float zombieZ = gm.level.zombies.Count > 1 ? gm.level.zombies[1].distance : gateZ;
            yield return WaitUntil(() => gm.State != GameState.Running || gm.Distance >= zombieZ + 1f, 15f);
            yield return Capture(outDir, "08-zombie-combat");

            yield return WaitUntil(() => gm.State == GameState.BossFight, 15f);
            yield return new WaitForSecondsRealtime(0.5f); // let the boss roar/entrance settle before capturing
            yield return Capture(outDir, "09-boss-arrival");
            yield return new WaitForSecondsRealtime(2f);
            yield return Capture(outDir, "09b-boss-charging");

            // 3-4 frames ~0.3s apart during the fight itself, to check soldiers/Rook keep the aim-locked
            // rifle pose (and keep firing at the boss) instead of the idle/look-around clip this covers.
            int fightFrames = realBoss ? 16 : 4;
            for (int b = 0; b < fightFrames; b++)
            {
                if (b > 0) yield return new WaitForSecondsRealtime(realBoss ? 0.4f : 0.3f);
                yield return Capture(outDir, "10-boss-fight-" + b);
            }

            // Boss HP is tuned low for the QA level, but effective boss dps is well below a naive shooter
            // count * rate estimate (see LevelConfig.QaLevel) since only centrally-aligned shooters' bullets
            // actually connect with a single, centered target - give a generous margin.
            yield return WaitUntil(() => !gm.IsPlaying, 60f);
            yield return new WaitForSecondsRealtime(0.8f); // GameUI.ShowEnd reveals the panel after its own 0.7s delay
            yield return Capture(outDir, "11-end-screen");

            // squadCapMult stays fixed at 4x (level 1's base squadCap=12, so cap=48) for the rest of this
            // run - big enough to hold even the largest squad-size shot below - so only startingSquadSize
            // changes from here on.
            Tuning.Current.squadCapMult = 4f;

            // Close-up burst: a small squad, zoomed camera, four frames ~0.15s apart while running/shooting
            // so QA can check the rifle pose (HeroAnimator.LockAimPose) stays pointed forward throughout the
            // run cycle instead of just at whichever single instant an earlier one-shot screenshot landed on.
            Tuning.Current.startingSquadSize = 4;
            gm.BuildRun();
            gm.StartRun();
            Canvas.ForceUpdateCanvases();
            yield return new WaitForSecondsRealtime(1f);
            var camFollow = Camera.main != null ? Camera.main.GetComponent<CameraFollow>() : null;
            Vector3 savedOffset = default; float savedLookAhead = 0f;
            if (camFollow != null)
            {
                savedOffset = camFollow.offset; savedLookAhead = camFollow.lookAhead;
                camFollow.offset = new Vector3(0f, 4.2f, -5.4f);
                camFollow.lookAhead = 1.4f;
            }
            yield return new WaitForSecondsRealtime(0.4f); // let the camera's own smoothing settle into the closer framing
            for (int b = 0; b < 4; b++)
            {
                if (b > 0) yield return new WaitForSecondsRealtime(0.15f);
                yield return Capture(outDir, "12-burst-" + b);
            }
            if (camFollow != null) { camFollow.offset = savedOffset; camFollow.lookAhead = savedLookAhead; }

            // Restart at a spread of squad sizes (well above the default level-1 squadCap at the big end)
            // so QA can compare Formation's dynamic spacing across the whole range in one pass: 3 and 10
            // should read loose/airy, 20 and 40 progressively tighter but still organic, never a grid.
            int[] squadShotSizes = { 3, 10, 20, 40 };
            string[] squadShotNames = { "13-squad-03", "14-squad-10", "15-squad-20", "16-squad-40" };
            for (int i = 0; i < squadShotSizes.Length; i++)
            {
                Tuning.Current.startingSquadSize = squadShotSizes[i];
                gm.BuildRun();
                gm.StartRun();
                Canvas.ForceUpdateCanvases();
                yield return new WaitForSecondsRealtime(2f);
                yield return Capture(outDir, squadShotNames[i]);
            }

            File.WriteAllText(Path.Combine(outDir, "DONE"),
                DateTime.UtcNow.ToString("o") + "\n" + Screen.width + "x" + Screen.height + "\n");
            Debug.Log("[QA] shots written to " + outDir);
            Application.Quit();
        }

        static ScrollRect FindTuningScroll()
        {
            var all = FindObjectsOfType<ScrollRect>(true);
            for (int i = 0; i < all.Length; i++)
            {
                var s = all[i];
                if (s == null) continue;
                if (s.gameObject.name == "Viewport") return s;
                var t = s.transform;
                while (t != null)
                {
                    if (t.name == "Tuning") return s;
                    t = t.parent;
                }
            }
            return all.Length > 0 ? all[0] : null;
        }

        static RenderTexture offscreenRt;
        static Camera uiCam;

        /// <summary>Offscreen QA mode: every enabled camera renders into one RenderTexture and a dedicated UI camera draws the
        /// canvases on top, with a constant UI scale equal to what ScaleWithScreenSize would pick for that size.
        /// Size: -qaSize WxH (default 1170x2532). QA only; never used outside -qaShots.</summary>
        static void SetupOffscreen()
        {
            int w = 1170, h = 2532;
            var size = Arg("-qaSize");
            if (size != null)
            {
                var parts = size.Split('x');
                if (parts.Length == 2) { int.TryParse(parts[0], out w); int.TryParse(parts[1], out h); }
            }
            offscreenRt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            offscreenRt.Create();
            var go = new GameObject("QaUiCamera", typeof(Camera));
            DontDestroyOnLoad(go);
            uiCam = go.GetComponent<Camera>();
            uiCam.clearFlags = CameraClearFlags.Depth;
            // Canvases live on layer 0 like the world, so isolate them by position instead of by layer: park the camera far
            // from the scene with a short clip range so only the canvas (planeDistance 1) is inside it.
            uiCam.cullingMask = -1;
            go.transform.position = new Vector3(100000f, 100000f, 100000f);
            uiCam.nearClipPlane = 0.1f; uiCam.farClipPlane = 5f;
            uiCam.depth = 1000f;
            uiCam.orthographic = true;
            uiCam.targetTexture = offscreenRt;
            Debug.Log("[QA] offscreen render " + w + "x" + h);
        }

        static void RenderOffscreen()
        {
            int w = offscreenRt.width, h = offscreenRt.height;
            float scale = Mathf.Exp(Mathf.Lerp(Mathf.Log(w / 1080f), Mathf.Log(h / 1920f), 0.5f));
            foreach (var canvas in FindObjectsOfType<Canvas>())
            {
                if (canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                {
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = uiCam;
                    canvas.planeDistance = 1f;
                    var scaler = canvas.GetComponent<CanvasScaler>();
                    if (scaler != null) { scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize; scaler.scaleFactor = scale; }
                }
            }
            Canvas.ForceUpdateCanvases();
            var cams = FindObjectsOfType<Camera>();
            System.Array.Sort(cams, (x, y) => x.depth.CompareTo(y.depth));
            foreach (var cam in cams)
            {
                cam.targetTexture = offscreenRt;
                cam.Render(); // -batchmode players skip the automatic per-frame render
            }
            RenderTexture.active = offscreenRt;
        }

        static IEnumerator Capture(string dir, string name)
        {
            yield return new WaitForEndOfFrame();
            // Offscreen mode (-qaOffscreen): the camera and UI render into a RenderTexture, so no window or
            // display is needed (run the player with -batchmode, but NOT -nographics).
            if (offscreenRt != null) RenderOffscreen();
            int w = offscreenRt != null ? offscreenRt.width : Screen.width;
            int h = offscreenRt != null ? offscreenRt.height : Screen.height;
            if (w <= 0 || h <= 0)
            {
                File.WriteAllText(Path.Combine(dir, name + ".error.txt"), "Screen size was " + w + "x" + h);
                yield break;
            }
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            // ImageConversion module isn't in the project, so write a binary PPM; run_qa.sh converts it to PNG.
            var px = tex.GetPixels32();
            var header = System.Text.Encoding.ASCII.GetBytes("P6\n" + w + " " + h + "\n255\n");
            var bytes = new byte[header.Length + w * h * 3];
            System.Buffer.BlockCopy(header, 0, bytes, 0, header.Length);
            int k = header.Length;
            for (int y = h - 1; y >= 0; y--)
                for (int x = 0; x < w; x++) { var c = px[y * w + x]; bytes[k++] = c.r; bytes[k++] = c.g; bytes[k++] = c.b; }
            var path = Path.Combine(dir, name + ".ppm");
            File.WriteAllBytes(path, bytes);
            Destroy(tex);
            Debug.Log("[QA] wrote " + path + " (" + w + "x" + h + ")");
        }

        static IEnumerator WaitFrames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        /// <summary>Polls a condition every frame instead of guessing a fixed delay, so the capture tracks
        /// whatever the current level/run actually does (distance to a gate, state change, run ending)
        /// rather than a number tuned against one specific level layout. Gives up silently at the timeout -
        /// callers still capture whatever is on screen so a stall shows up as a wrong-looking screenshot
        /// rather than the whole QA pass hanging.</summary>
        static IEnumerator WaitUntil(Func<bool> condition, float timeoutSeconds)
        {
            float deadline = Time.unscaledTime + timeoutSeconds;
            while (!condition() && Time.unscaledTime < deadline) yield return null;
        }

        static void Fail(string dir, string message)
        {
            Debug.LogError("[QA] " + message);
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "FAILED"), message + "\n");
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            Application.Quit();
        }

        static bool HasFlag(string flag)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
                if (args[i] == flag) return true;
            return false;
        }

        static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return args[i + 1];
            return null;
        }
    }
}
