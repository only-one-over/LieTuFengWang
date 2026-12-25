using System;
using UnityEngine;

namespace RiverMarch.Battle
{
    public enum WeaponMovesetKind
    {
        Unarmed = 0,
        OneHandBlade = 1,
        OneHandShield = 2,
        TwoHandHeavy = 3,
        Polearm = 4,
        Bow = 5,
        DualWield = 6
    }

    /// <summary>
    /// Single-source-of-truth weapon-driven combat moveset asset.
    /// Any Humanoid character (Hero, T1/T2/T3 troops, workshop preview) holding a weapon
    /// assigned to this moveset plays the exact same pre-generated AnimatorOverrideController,
    /// socket offsets, and base slash feel parameters.
    /// </summary>
    [CreateAssetMenu(menuName = "RiverMarch/Combat/Weapon Moveset", fileName = "MS_NewWeapon")]
    public sealed class WeaponMovesetDef : ScriptableObject
    {
        public WeaponMovesetKind kind = WeaponMovesetKind.OneHandBlade;
        public string displayName = "单手剑";
        public AnimatorOverrideController overrideController;

        [Header("Core Animation Clips (unique base slots prevent override collisions)")]
        public AnimationClip idle;
        public AnimationClip walk;
        public AnimationClip run;
        public AnimationClip sprint;
        public AnimationClip attack1;
        public AnimationClip attack2;
        public AnimationClip attack3;
        public AnimationClip attack4;
        public AnimationClip heavy;
        public AnimationClip guardLoop;
        public AnimationClip guardHit;
        public AnimationClip dodge;
        public AnimationClip hit1;
        public AnimationClip hit2;
        public AnimationClip death;
        public AnimationClip upperHold;

        [Header("Socket Calibration")]
        public Vector3 weaponSocketPos = new(0.03f, 0.02f, 0.02f);
        public Vector3 weaponSocketEuler = new(0f, 0f, -90f);
        public Vector3 shieldSocketPos = new(-0.08f, 0.03f, 0.04f);
        public Vector3 shieldSocketEuler = new(0f, -90f, 0f);

        [Header("Combat Feel")]
        public float attackDurationScale = 1.0f;
        public float lungePeakSpeed = 6.6f;
        public float contactStart = 0.28f;
        public float contactEnd = 0.58f;
        public Color slashCoreColor = new(1.0f, 0.98f, 0.90f, 1f);
        public Color slashEdgeColor = new(0.95f, 0.65f, 0.20f, 1f);
        public float slashArcWidth = 0.48f;
    }
}
