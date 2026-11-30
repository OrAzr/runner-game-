using UnityEngine;

namespace OutpostZero
{
    /// <summary>Rook the commander: the starting hero (assault rifle).</summary>
    public class HeroRook : MonoBehaviour
    {
        public Transform Body { get; private set; }
        public float Height => avatar != null ? avatar.Height : RookAvatar.BaseRiggedHeight;
        public bool IsRigged => avatar != null && avatar.IsRigged;
        public float HitFlinch => avatar != null ? avatar.FlinchPitch : 0f;
        public Transform Muzzle => avatar != null && avatar.Mount != null ? avatar.Mount.Muzzle
            : weapon != null && weapon.Muzzle != null ? weapon.Muzzle : Body;
        RookAvatar avatar;
        WeaponVisual weapon;

        public void Build()
        {
            avatar = RookAvatar.Build(transform, false);
            Body = avatar.Root;
            weapon = avatar.Weapon;
        }

        public void ShowWeapon(WeaponType type)
        {
            if (avatar != null && avatar.Mount != null) avatar.Mount.Show(type);
            else if (weapon != null) weapon.Show(type);
        }

        public void Kick(float amount)
        {
            if (avatar != null && avatar.Mount != null) avatar.Mount.Kick(amount);
            else if (weapon != null) weapon.Kick(amount);
        }
        public void PlayHitReaction() { avatar?.PlayHitReaction(); }
        public void PlayDeath() { avatar?.PlayDeath(); }

        public void Tick(float dt, float squadRadius, bool moving)
        {
            if (avatar != null) avatar.Tick(dt, moving);
        }
    }
}
