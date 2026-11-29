using System;
using System.Collections;
using UnityEngine;
#if UNITY_2020_1_OR_NEWER
using Unity.Profiling;
#endif

namespace OutpostZero
{
    /// <summary>On-demand perf sampler for the 120-soldier crowd. StartSample(label) begins collecting
    /// per-frame draw/SetPass-call counts (via ProfilerRecorder) and unscaled frame time; EndSample() logs
    /// one stable summary line. The sample buffer is pre-sized at StartSample time so Update's hot path never
    /// allocates. The tester's QaShotRunner calls StartSample/EndSample directly from outside this repo;
    /// launching with -qaPerf also runs one short sample automatically so a plain player.log capture already
    /// has a [PERF] line to grep for.</summary>
    public class PerfProbe : MonoBehaviour
    {
        public static PerfProbe I { get; private set; }

        const int BufferFrames = 600; // ~10s at 60fps - caps the P95 sample buffer, not the sample duration itself

#if UNITY_2020_1_OR_NEWER
        ProfilerRecorder drawRecorder, setPassRecorder;
#endif
        bool drawSupported, setPassSupported, sampling;
        string label;
        int frames;
        double dtSum, drawSum, setPassSum;
        float[] dtSamples;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (I != null) return;
            var go = new GameObject("PerfProbe");
            DontDestroyOnLoad(go);
            I = go.AddComponent<PerfProbe>();
            if (HasFlag("-qaPerf")) I.StartCoroutine(I.AutoRun());
        }

        static bool HasFlag(string flag)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++) if (args[i] == flag) return true;
            return false;
        }

        IEnumerator AutoRun()
        {
            yield return null; // let the first frame settle before sampling
            StartSample("qaPerf");
            for (int i = 0; i < 120 && sampling; i++) yield return null;
            EndSample();
        }

        /// <summary>Begins collecting stats under `label`. Any sample already in progress is ended (and
        /// logged) first.</summary>
        public void StartSample(string sampleLabel)
        {
            if (sampling) EndSample();
            label = sampleLabel;
            frames = 0; dtSum = 0; drawSum = 0; setPassSum = 0;
            if (dtSamples == null) dtSamples = new float[BufferFrames];
#if UNITY_2020_1_OR_NEWER
            drawRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            setPassRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
            drawSupported = drawRecorder.Valid;
            setPassSupported = setPassRecorder.Valid;
#else
            drawSupported = false; setPassSupported = false;
#endif
            sampling = true;
        }

        /// <summary>Stops collecting and logs the summary line. No-op if no sample is in progress.</summary>
        public void EndSample()
        {
            if (!sampling) return;
            sampling = false;
#if UNITY_2020_1_OR_NEWER
            if (drawRecorder.Valid) drawRecorder.Dispose();
            if (setPassRecorder.Valid) setPassRecorder.Dispose();
#endif

            if (frames == 0) { Debug.Log("[PERF] label=" + label + " n=" + SquadVisibleCount() + " frames=0"); return; }

            int sampleCount = Mathf.Min(frames, dtSamples.Length);
            Array.Sort(dtSamples, 0, sampleCount);
            float dtMsAvg = (float)(dtSum / frames) * 1000f;
            float dtMsP95 = dtSamples[Mathf.Clamp(Mathf.CeilToInt(sampleCount * 0.95f) - 1, 0, sampleCount - 1)] * 1000f;
            float fpsAvg = dtMsAvg > 0f ? 1000f / dtMsAvg : 0f;
            string draws = drawSupported ? (drawSum / frames).ToString("F1") : "na";
            string setPass = setPassSupported ? (setPassSum / frames).ToString("F1") : "na";
            Debug.Log("[PERF] label=" + label + " n=" + SquadVisibleCount() + " frames=" + frames
                + " dtMsAvg=" + dtMsAvg.ToString("F2") + " dtMsP95=" + dtMsP95.ToString("F2")
                + " fpsAvg=" + fpsAvg.ToString("F1") + " drawsAvg=" + draws + " setPassAvg=" + setPass);
        }

        static int SquadVisibleCount()
        {
            var squad = GameManager.I != null ? GameManager.I.Squad : null;
            return squad != null ? Mathf.Min(squad.Count, SquadController.MaxVisible) : 0;
        }

        void Update()
        {
            if (!sampling) return;
            float dt = Time.unscaledDeltaTime;
            dtSum += dt;
            if (frames < dtSamples.Length) dtSamples[frames] = dt;
#if UNITY_2020_1_OR_NEWER
            if (drawSupported) drawSum += drawRecorder.LastValue;
            if (setPassSupported) setPassSum += setPassRecorder.LastValue;
#endif
            frames++;
        }

        void OnDestroy()
        {
#if UNITY_2020_1_OR_NEWER
            if (drawRecorder.Valid) drawRecorder.Dispose();
            if (setPassRecorder.Valid) setPassRecorder.Dispose();
#endif
        }
    }
}
