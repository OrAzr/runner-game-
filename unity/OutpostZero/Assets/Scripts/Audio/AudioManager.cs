using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace OutpostZero
{
    public enum Sfx
    {
        Rifle, Shotgun, FlameLoop, GateGood, GateBad, GateTick, ZombieGroan, ZombieHit, SoldierLost, CrateOpen,
        BossRoar, Victory, Defeat, UIClick, SquadFireLoop, ZombieDeath, SlamWindup, SlamImpact, BossDeath,
        BarrelHit, BarrelExplode, RecruitJoin, RadioBark, LevelStart,
        BossFootstep, BossSwing, BossSlamHeavy, BossAttackRoar, ZombieSnarl, SquadHit
    }

    /// <summary>Plays the original synthesized clips in Assets/Audio. Clips are wired by the scene builder
    /// (Outpost Zero > Build Main Scene); a shared voice pool avoids allocation, with per-sound throttling so
    /// a big squad's volume of fire/hits never spawns one overlapping one-shot per body.</summary>
    public class AudioManager : MonoBehaviour
    {
        public static AudioManager I { get; private set; }

        [System.Serializable] public class Entry { public Sfx id; public AudioClip clip; }
        public List<Entry> clips = new List<Entry>();
        public AudioClip music, bossMusic, ambience;
        [Range(0, 1)] public float sfxVolume = 0.65f, musicVolume = 0.6f;
        public int voices = 20;

        readonly Dictionary<Sfx, AudioClip> map = new Dictionary<Sfx, AudioClip>();
        readonly Dictionary<Sfx, float> lastPlayed = new Dictionary<Sfx, float>();
        AudioSource[] pool; int next;
        AudioSource musicSrc, bossMusicSrc, flameSrc, squadFireSrc, ambienceSrc;
        const float AmbienceVolume = 0.45f; // quiet bed under the music
        public bool Muted { get; private set; }

        // Boss music layer: 0 (silent, regular run) <-> 1 (full, boss fight), eased over ~1s either way so
        // the switch reads as a build rather than a hard cut.
        float bossMusicLevel, bossMusicTargetLevel;
        const float BossMusicFadeRate = 1f; // level units/sec -> ~1s full fade

        // Squad-fire bed, eased toward whatever SetSquadFire last requested so a jump in firing count (a
        // gate, a wave clearing) doesn't snap the loop's volume instantly.
        float squadFireVol, squadFireTargetVol;
        const float SquadFireEaseRate = 1.5f;
        const int SquadFireReferenceCount = 120;

        // Ducks both music layers down under a slam/explosion/stinger and back - amount/seconds come from
        // the call site so a barrel pop and a boss slam can duck by different amounts/durations.
        float duckMul = 1f;
        Coroutine duckRoutine;

        void Awake()
        {
            I = this;
            foreach (var e in clips) if (e.clip) map[e.id] = e.clip;
            pool = new AudioSource[voices];
            for (int i = 0; i < voices; i++) { pool[i] = gameObject.AddComponent<AudioSource>(); pool[i].playOnAwake = false; }
            musicSrc = gameObject.AddComponent<AudioSource>(); musicSrc.loop = true; musicSrc.playOnAwake = false; musicSrc.clip = music;
            bossMusicSrc = gameObject.AddComponent<AudioSource>(); bossMusicSrc.loop = true; bossMusicSrc.playOnAwake = false; bossMusicSrc.clip = bossMusic; bossMusicSrc.volume = 0f;
            ambienceSrc = gameObject.AddComponent<AudioSource>(); ambienceSrc.loop = true; ambienceSrc.playOnAwake = false; ambienceSrc.clip = ambience;
            flameSrc = gameObject.AddComponent<AudioSource>(); flameSrc.loop = true; flameSrc.playOnAwake = false;
            if (map.TryGetValue(Sfx.FlameLoop, out var f)) flameSrc.clip = f;
            squadFireSrc = gameObject.AddComponent<AudioSource>(); squadFireSrc.loop = true; squadFireSrc.playOnAwake = false;
            if (map.TryGetValue(Sfx.SquadFireLoop, out var sf)) squadFireSrc.clip = sf;
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            bossMusicLevel = Mathf.MoveTowards(bossMusicLevel, bossMusicTargetLevel, dt * BossMusicFadeRate);
            ApplyMusicVolumes();
            TickSquadFire(dt);
        }

        public void Play(Sfx id, float volume = 1f, float pitch = 1f, float throttle = 0f)
        {
            if (Muted || !map.TryGetValue(id, out var clip)) return;
            float now = Time.unscaledTime;
            if (throttle > 0 && lastPlayed.TryGetValue(id, out var t) && now - t < throttle) return;
            lastPlayed[id] = now;
            var src = pool[next]; next = (next + 1) % pool.Length;
            src.pitch = pitch * Random.Range(0.97f, 1.04f);
            src.PlayOneShot(clip, volume * sfxVolume * Random.Range(0.93f, 1.05f));
        }

        public void PlayMusic()
        {
            if (music && !musicSrc.isPlaying) musicSrc.Play();
            if (bossMusic && !bossMusicSrc.isPlaying) bossMusicSrc.Play();
            if (ambience && !ambienceSrc.isPlaying) ambienceSrc.Play();
            ApplyMusicVolumes();
        }

        public void StopMusic() { musicSrc.Stop(); bossMusicSrc.Stop(); ambienceSrc.Stop(); bossMusicLevel = 0f; bossMusicTargetLevel = 0f; }

        /// <summary>Fades the already-playing (but silent during the regular run) boss layer up to full over
        /// ~1s - called once, from GameManager.BeginBoss alongside the first BossRoar.</summary>
        public void StartBossMusic() { bossMusicTargetLevel = 1f; if (bossMusic && !bossMusicSrc.isPlaying) bossMusicSrc.Play(); }
        public void StopBossMusic() { bossMusicTargetLevel = 0f; }

        public void StartFlame() { if (flameSrc.clip && !flameSrc.isPlaying) { flameSrc.volume = Muted ? 0 : 0.55f * sfxVolume; flameSrc.Play(); } }
        public void StopFlame() { if (flameSrc) flameSrc.Stop(); }

        /// <summary>Squad's aggregate rifle bed: silent at 0, eases up with a sqrt curve so the first few
        /// soldiers read as a build rather than a jump, and caps well under full blast at
        /// SquadFireReferenceCount shooters so a 120-cap squad is a bed, not a wall of clipped one-shots.</summary>
        public void SetSquadFire(int firingCount)
        {
            squadFireTargetVol = firingCount <= 0 ? 0f :
                Mathf.Lerp(0.2f, 0.85f, Mathf.Sqrt(Mathf.Clamp01(firingCount / (float)SquadFireReferenceCount)));
        }

        void TickSquadFire(float dt)
        {
            float target = Muted ? 0f : squadFireTargetVol * sfxVolume;
            squadFireVol = Mathf.MoveTowards(squadFireVol, target, dt * SquadFireEaseRate);
            if (squadFireSrc.clip == null) return;
            if (squadFireVol > 0.001f)
            {
                if (!squadFireSrc.isPlaying) squadFireSrc.Play();
                squadFireSrc.volume = squadFireVol;
            }
            else if (squadFireSrc.isPlaying) squadFireSrc.Stop();
        }

        /// <summary>Eases both music layers down to (1-amount) then back to full over `seconds` - used under
        /// slams, explosions and victory/defeat stingers so they read over the bed instead of alongside it.</summary>
        public void Duck(float amount, float seconds)
        {
            if (duckRoutine != null) StopCoroutine(duckRoutine);
            duckRoutine = StartCoroutine(DuckRoutine(Mathf.Clamp01(amount), Mathf.Max(0.05f, seconds)));
        }

        IEnumerator DuckRoutine(float amount, float seconds)
        {
            float down = Mathf.Min(0.08f, seconds * 0.25f);
            float floor = 1f - amount;
            float t = 0f;
            while (t < down) { t += Time.unscaledDeltaTime; duckMul = Mathf.Lerp(1f, floor, t / down); yield return null; }
            duckMul = floor;
            t = 0f;
            while (t < seconds) { t += Time.unscaledDeltaTime; duckMul = Mathf.Lerp(floor, 1f, t / seconds); yield return null; }
            duckMul = 1f;
            duckRoutine = null;
        }

        void ApplyMusicVolumes()
        {
            float m = Muted ? 0f : musicVolume * duckMul;
            musicSrc.volume = m;
            bossMusicSrc.volume = m * bossMusicLevel;
            ambienceSrc.volume = Muted ? 0f : AmbienceVolume * sfxVolume * duckMul;
        }

        public void SetMuted(bool m)
        {
            Muted = m;
            ApplyMusicVolumes();
            flameSrc.volume = m ? 0 : 0.55f * sfxVolume;
            if (m) { squadFireVol = 0f; squadFireSrc.volume = 0f; if (squadFireSrc.isPlaying) squadFireSrc.Stop(); }
        }
    }
}
