using System.Collections.Generic;
using UnityEngine;

namespace OutpostZero
{
    public enum GameState { Menu, Running, BossFight, Victory, Defeat }

    /// <summary>Owns the run: state machine, spawning, win/lose. Everything else talks to GameManager.I.</summary>
    public class GameManager : MonoBehaviour
    {
        public static GameManager I { get; private set; }
        public LevelConfig level = new LevelConfig();
        public bool autoStart = false;

        public GameState State { get; private set; } = GameState.Menu;
        public int LevelNumber { get; private set; } = 1;
        public SquadController Squad { get; private set; }
        public Boss Boss { get; private set; }
        public float Distance => Squad ? Squad.Distance : 0f;
        public int Kills { get; set; }

        readonly List<Damageable> targets = new List<Damageable>();
        public IReadOnlyList<Damageable> Targets => targets;
        public void Register(Damageable d) { if (!targets.Contains(d)) targets.Add(d); }
        public void Unregister(Damageable d) { targets.Remove(d); }

        GameObject runRoot;
        CameraFollow cam;
        float hitstop, nextStop;

        void Awake()
        {
            I = this;
            Application.targetFrameRate = 60;
            Screen.orientation = ScreenOrientation.Portrait;
            Haptics.Init();
        }

        void Start()
        {
            cam = Camera.main ? Camera.main.GetComponent<CameraFollow>() : null;
            LevelNumber = Mathf.Max(1, Tuning.Current.startingLevel);
            BuildRun();
            if (autoStart) { GameUI.I?.ShowMenu(); StartRun(); }
            else GameUI.I?.ShowSelect();
        }

        /// <summary>Used by the tuning screen's level-select field; clamped the same way LevelNumber already is.</summary>
        public void SetLevelNumber(int n) { LevelNumber = Mathf.Max(1, n); }

        public void BuildRun()
        {
            if (runRoot) Destroy(runRoot);
            targets.Clear(); Kills = 0; Boss = null;
            level = Levels.Build(LevelNumber);
            Tuning.Current.Apply(level);
            runRoot = new GameObject("Run");
            LevelBuilder.Build(level, runRoot.transform);
            var squadGo = new GameObject("Squad"); squadGo.transform.SetParent(runRoot.transform);
            Squad = squadGo.AddComponent<SquadController>();
            Squad.Init(level);
            if (cam) { cam.target = Squad.transform; cam.SnapToTarget(); }
            State = GameState.Menu;
        }

        // One per level, picked by level index (not random) so a given level always opens with the same
        // line rather than flickering between runs - still varied across the run's levels.
        static readonly string[] StartLines = {
            "Hold the line, Rook!", "Push forward!", "Don't let them through!", "The road is yours!",
            "Form up and fire!", "Keep the outpost standing!", "Sweep the highway!", "No one gets past the squad!",
            "Eyes up, weapons ready!", "Move out!",
        };

        public void StartRun()
        {
            if (State == GameState.Victory || State == GameState.Defeat) BuildRun();
            State = GameState.Running;
            cam?.SnapToTarget();
            AudioManager.I?.PlayMusic();
            AudioManager.I?.Play(Sfx.UIClick);
            GameUI.I?.ShowHud();
            string line = StartLines[(LevelNumber - 1) % StartLines.Length];
            GameUI.I?.ShowMissionBanner($"Level {LevelNumber}: {line}");
        }

        void Update()
        {
            Effects.TickNumbers();
            if (hitstop > 0f)
            {
                hitstop -= Time.unscaledDeltaTime;
                Time.timeScale = 0.06f;
                if (hitstop <= 0f) Time.timeScale = 1f;
            }
            if (State == GameState.Running && Squad.Distance >= level.bossDistance) BeginBoss();
        }

        /// <summary>Brief slow-motion punch for a bullet impact. Capped short (normal hits should barely
        /// register as slow-mo) and cooldown-gated so a big squad's volume of fire can't freeze the boss.</summary>
        public void HitStop(float seconds)
        {
            if (Time.unscaledTime < nextStop) return;
            hitstop = Mathf.Max(hitstop, Mathf.Min(seconds, 0.06f));
            nextStop = Time.unscaledTime + 0.18f;
        }

        void BeginBoss()
        {
            State = GameState.BossFight;
            var go = new GameObject("Boss"); go.transform.SetParent(runRoot.transform);
            go.transform.position = new Vector3(0, 0, level.bossDistance + Boss.EntranceDistance); // charges in from the fog, see Boss.EntranceDistance
            Boss = go.AddComponent<Boss>();
            Boss.Init(level.bossHp, level.bossSpeed);
            AudioManager.I?.Play(Sfx.BossRoar);
            AudioManager.I?.StartBossMusic();
            cam?.Shake(0.6f);
            GameUI.I?.Popup("BOSS!", false);
        }

        public bool IsPlaying => State == GameState.Running || State == GameState.BossFight;

        public void EndRun(bool win)
        {
            if (!IsPlaying) return;
            hitstop = 0f; Time.timeScale = 1f;
            State = win ? GameState.Victory : GameState.Defeat;
            // Final-defeat-only slow-mo, capped well under a second so it reads as dramatic punctuation
            // rather than the old multi-second freeze; Update() always ticks this back down to timeScale 1.
            if (!win) hitstop = 0.6f; else LevelNumber++;
            Boss?.LogFightEnd();
            AudioManager.I?.StopFlame();
            AudioManager.I?.SetSquadFire(0);
            AudioManager.I?.StopBossMusic();
            AudioManager.I?.Duck(0.6f, 1.4f); // dips the bed under the sting instead of hard-cutting it
            AudioManager.I?.Play(win ? Sfx.Victory : Sfx.Defeat);
            if (win) Haptics.Success(); else Haptics.Error();
            GameUI.I?.ShowEnd(win, Squad.Count, Kills, Squad.Distance);
        }

        public void WinAfterBoss() { EndRun(true); }

        public void Shake(float amount) { cam?.Shake(amount); }
    }
}
