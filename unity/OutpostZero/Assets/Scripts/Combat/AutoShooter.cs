using UnityEngine;

namespace OutpostZero
{
    /// <summary>Squad auto-fire. Fire rate scales with head count (capped at visible bodies);
    /// timed pickups swap the weapon for PickupDuration seconds.</summary>
    public class AutoShooter : MonoBehaviour
    {
        public WeaponType Current { get; private set; } = WeaponType.AssaultRifle;
        public float PickupTimeLeft { get; private set; }
        SquadController squad; float rookShotAcc, soldierShotAcc, emberT; bool flameOn; FlameStream flameFx;
        WeaponType shown = (WeaponType)(-1);

        public void Init(SquadController s)
        {
            squad = s;
            var muzzle = s.Rook != null ? s.Rook.Muzzle : transform;
            flameFx = Effects.CreateFlame(muzzle);
            Effects.LogKeyShaders(flameFx != null ? flameFx.ShaderLabel : "null");
        }

        public void GiveWeapon(WeaponType w, float seconds)
        {
            Current = w; PickupTimeLeft = seconds;
            GameUI.I?.Popup(WeaponDef.Get(w).label + "!", true);
            ApplyLook();
        }

        void Update()
        {
            var gm = GameManager.I;
            if (gm == null || !gm.IsPlaying) { SetFlame(false); AudioManager.I?.SetSquadFire(0); return; }
            float dt = Time.deltaTime;
            if (Current != WeaponType.AssaultRifle) { PickupTimeLeft -= dt; if (PickupTimeLeft <= 0) Current = WeaponType.AssaultRifle; }
            ApplyLook();
            var tune = Tuning.Current;
            int totalVisible = Mathf.Min(squad.Count, SquadController.MaxVisible);
            // During the boss fight, aim each shot at the boss instead of firing world-forward - otherwise
            // only shooters already lined up within the boss's hitRadius of center ever land a hit, so most
            // of the squad's fire visibly misses a stationary target. Gates are always passed during the
            // run (never BossFight), so this never touches gate-counter aim.
            bool aimBoss = gm.State == GameState.BossFight && gm.Boss != null && gm.Boss.Alive;

            // Rook carries whatever's currently equipped (rifle, or a timed flamethrower/shotgun pickup);
            // the rest of the squad never re-skins or re-arms off his pickup (see SquadController.ShowWeapon/
            // SpawnSoldier) and keeps firing its own rifles in the same Update so a flamethrower pickup
            // doesn't silently turn off the whole squad's bullet damage.
            FireRook(gm, tune, aimBoss, dt);
            FireSoldiers(gm, tune, aimBoss, dt, totalVisible);
        }

        /// <summary>Rook's own weapon only - flame DPS while a flamethrower pickup is active (scaled by his
        /// own fire-rate multiplier, not the whole squad's shooter count), otherwise rifle/shotgun bullets
        /// fired from his muzzle alone.</summary>
        void FireRook(GameManager gm, TuningSettings tune, bool aimBoss, float dt)
        {
            var w = WeaponDef.Get(Current);
            if (Current == WeaponType.Flamethrower)
            {
                SetFlame(true);
                if (flameFx != null) flameFx.Tick(w.range);
                float R = w.range + squad.Radius * 0.5f;
                float dps = w.dps * Mathf.Max(0f, tune.damageMult) * Mathf.Max(0f, tune.rookFireRateMult);
                var targets = gm.Targets; var sp = transform.position;
                emberT += dt;
                bool toasted = false;
                Vector3 toastAt = sp;
                for (int i = targets.Count - 1; i >= 0; i--)
                {
                    var t = targets[i]; if (t == null || !t.Alive) continue;
                    var tp = t.transform.position; float dz = tp.z - sp.z, dx = tp.x - sp.x;
                    if (dz > -0.5f && dz < R && Mathf.Abs(dx) < squad.Radius + 0.8f + dz * w.cone)
                    {
                        t.TakeDamage(dps * dt);
                        toasted = true; toastAt = tp + Vector3.up * 0.6f;
                    }
                }
                if (toasted && emberT > 0.16f) { emberT = 0f; Effects.Embers(toastAt); Haptics.ShotHit(); }
                Gate.FlameTick(sp, R, w.gateRate * dt);
                return;
            }
            SetFlame(false);
            float damage = w.damage * Mathf.Max(0f, tune.damageMult);
            float rate = Mathf.Max(0f, tune.rookFireRateMult) * w.rate;
            if (tune.maxShotsPerSecond > 0f) rate = Mathf.Min(rate, tune.maxShotsPerSecond);
            rookShotAcc += rate * dt;
            int shots = Mathf.FloorToInt(rookShotAcc); rookShotAcc -= shots;
            if (shots > 0) AudioManager.I?.Play(w.sfx, Current == WeaponType.AssaultRifle ? 0.46f : 0.62f, Random.Range(0.92f, 1.12f), Current == WeaponType.AssaultRifle ? 0.055f : 0.12f);
            bool shotgun = Current == WeaponType.Shotgun;
            while (shots-- > 0)
            {
                Vector3 m = squad.Rook != null ? squad.Rook.Muzzle.position : transform.position;
                Vector3 baseDir = Vector3.forward;
                if (aimBoss)
                {
                    Vector3 toBoss = gm.Boss.transform.position - m; toBoss.y = 0f;
                    if (toBoss.sqrMagnitude > 0.0001f) baseDir = toBoss.normalized;
                }
                Effects.MuzzleFlash(m, baseDir, w.tracer, shotgun ? 0.72f : 0.26f);
                if (squad.Rook != null) squad.Rook.Kick(shotgun ? 1f : 0.35f);
                if (shotgun) gm.Shake(0.08f);
                if (!shotgun && Random.value < 0.22f) Effects.Shell(m);
                for (int p = 0; p < w.pellets; p++)
                {
                    float a = Random.Range(-w.spread, w.spread);
                    Vector3 dir = aimBoss ? Quaternion.AngleAxis(a * Mathf.Rad2Deg, Vector3.up) * baseDir : new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a));
                    Projectile.Fire(m, dir, w.speed, w.range, damage, w.tracer, w.gate, shotgun);
                }
            }
        }

        /// <summary>Rank-and-file always fire the assault rifle from their own muzzles, independent of
        /// whatever Rook has equipped - this is the only place soldiers deal bullet damage, so it keeps
        /// firing (at its own soldierFireRateMult-scaled rate) even while Rook is mid-flamethrower.</summary>
        void FireSoldiers(GameManager gm, TuningSettings tune, bool aimBoss, float dt, int totalVisible)
        {
            int soldierCount = Mathf.Max(0, totalVisible - 1);
            if (soldierCount <= 0) { AudioManager.I?.SetSquadFire(0); return; }
            var rifle = WeaponDef.Get(WeaponType.AssaultRifle);
            float damage = rifle.damage * Mathf.Max(0f, tune.damageMult);
            int soldierShooters = Mathf.RoundToInt(soldierCount * Mathf.Clamp01(tune.soldierShootFraction));
            AudioManager.I?.SetSquadFire(soldierShooters);
            float rate = soldierShooters * Mathf.Max(0f, tune.soldierFireRateMult) * rifle.rate;
            if (tune.maxShotsPerSecond > 0f) rate = Mathf.Min(rate, tune.maxShotsPerSecond);
            soldierShotAcc += rate * dt;
            int shots = Mathf.FloorToInt(soldierShotAcc); soldierShotAcc -= shots;
            // The squad-fire loop above (SetSquadFire) is the soldiers' actual sound at any real squad
            // size; this just layers a very infrequent crack on top instead of firing once per volley, which
            // at a 120-shooter cap would otherwise read as a continuous barrage of overlapping one-shots.
            if (shots > 0) AudioManager.I?.Play(rifle.sfx, 0.3f, Random.Range(0.92f, 1.12f), 0.5f);
            while (shots-- > 0)
            {
                Vector3 m = squad.MuzzleOf(Random.Range(1, totalVisible));
                Vector3 baseDir = Vector3.forward;
                if (aimBoss)
                {
                    Vector3 toBoss = gm.Boss.transform.position - m; toBoss.y = 0f;
                    if (toBoss.sqrMagnitude > 0.0001f) baseDir = toBoss.normalized;
                }
                Effects.MuzzleFlash(m, baseDir, rifle.tracer, 0.26f);
                if (Random.value < 0.22f) Effects.Shell(m);
                float a = Random.Range(-rifle.spread, rifle.spread);
                Vector3 dir = aimBoss ? Quaternion.AngleAxis(a * Mathf.Rad2Deg, Vector3.up) * baseDir : new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a));
                Projectile.Fire(m, dir, rifle.speed, rifle.range, damage, rifle.tracer, rifle.gate, false);
            }
        }

        void ApplyLook()
        {
            if (shown == Current) return;
            shown = Current;
            if (squad != null) squad.ShowWeapon(Current);
        }

        void SetFlame(bool on)
        {
            if (flameFx == null) return;
            if (on == flameOn) return;
            flameOn = on;
            flameFx.SetPlaying(on);
            if (on) AudioManager.I?.StartFlame(); else AudioManager.I?.StopFlame();
        }
    }
}
