using RiverMarch.Battle;
using UnityEngine;

namespace RiverMarch.Combat
{
    public sealed partial class BattleSoldier
    {
        private int _motionKit;
        private float _naturalPace = 1f;
        private float _riderSwingTime;

        private string MeleeMotion()
        {
            int variant = (_seed + _bossAttackCount) % 3;
            if (!IsBoss)
            {
                if (_motionKit == 1) return "spear_thrust";
                if (_motionKit == 4) return variant == 0 ? "spear_thrust" : variant == 1 ? "left" : "up";
                if (_motionKit == 5) return variant == 0 ? "right" : "up";
                if (IsMounted) return variant == 1 ? "left" : "right";
            }
            return variant == 0 ? "right" : variant == 1 ? "left" : "up";
        }

        private string NearMotion()
        {
            if (IsBoss || _currentState == "fall") return _currentState;
            if (IsMounted)
            {
                if (_anim != null && _anim.isHuman)
                {
                    float spd = _aiMount != null ? Mathf.Abs(_aiMount.Speed) : 0f;
                    return RiverMarch.Battle.WarHorseVisual.RiderGait(spd);
                }
                return _currentState switch
                {
                    "right" => "seat_right", "left" => "seat_left",
                    "up" => "seat_up", "down" => "seat_down",
                    "guard_up" => Role == SoldierRole.Archer ? "seat_bow" :
                        Role == SoldierRole.Spearman ? "seat_lance" : "seat_guard",
                    "bow_draw" => "seat_bow_draw", "spear_thrust" => "seat_spear_thrust",
                    "hit_right" => "seat_hit_right", "hit_left" => "seat_hit_left",
                    "hit_up" => "seat_hit_up", "hit_down" => "seat_hit_down",
                    _ => Role == SoldierRole.Archer ? "seat_bow" :
                        Role == SoldierRole.Spearman ? "seat_lance" : "seat_sword"
                };
            }
            if (_currentState == "guard_up" && Role == SoldierRole.Archer)
                return _motionKit is 3 or 7 ? "crossbow_idle" : "bow_idle";
            if (_currentState == "guard_up" && Role == SoldierRole.Spearman) return "pike_idle";
            if (_currentState is not ("idle" or "walk" or "charge")) return _currentState;
            bool idle = _currentState == "idle", walk = _currentState == "walk";
            return _motionKit switch
            {
                1 or 4 => idle ? "pike_idle" : walk ? "pike_walk" : "pike_charge",
                2 or 6 => idle ? "bow_idle" : walk ? "bow_walk" : "bow_charge",
                3 or 7 => idle ? "crossbow_idle" : walk ? "crossbow_walk" : "crossbow_charge",
                5 => idle ? "axe_idle" : walk ? "axe_walk" : "axe_charge",
                _ => _currentState
            };
        }

        private int TroopMotionHash()
        {
            int hash = Animator.StringToHash(NearMotion());
            if (_anim.HasState(0, hash)) return hash;
            int fallback = Animator.StringToHash(CurrentAnimState);
            return _anim.HasState(0, fallback) ? fallback : Animator.StringToHash("idle");
        }

        private float MotionRate(string state)
        {
            if (IsBoss) return _naturalPace;
            // The Generic bow releases at 78% of its eleven frame intervals. Match AI timers.
            if (state == "bow_draw" && _pendingWindup > 0)
                return Mathf.Clamp(.78f * 11f / (24f * _pendingWindup), .19f, 1.6f);
            if (state == "spear_thrust" && _pendingWindup > 0)
                return Mathf.Clamp(.50f * 11f / (24f * _pendingWindup), .6f, 1.55f);
            if (state is "right" or "left" or "up" or "down" && _pendingWindup > 0)
                return Mathf.Clamp((state == "up" ? .33f : .29f) / _pendingWindup, .7f, 1.55f);
            if (state is "walk" or "charge")
                return _naturalPace * Mathf.Clamp(_unitSpeedMult, .8f, 1.25f);
            return _naturalPace;
        }

        private void RestoreTroopMotion()
        {
            if (IsUsingBat || !_anim || !_anim.runtimeAnimatorController || !_anim.isActiveAndEnabled) return;
            _anim.speed = AnimSpeed;
            // Frame spans of Soldier.fbx at 24 fps. Do not loop an interrupted strike on LOD entry.
            bool seated = IsMounted && IsAlive;
            int span = _currentState switch
            {
                "idle" => seated ? 11 : 8,
                "charge" => seated ? 11 : 9,
                "right" or "left" or "fall" => 14,
                "up" => 16,
                "down" => 14,
                "guard_up" => seated ? 11 : 4,
                "hit_up" or "hit_left" or "hit_right" or "hit_down" => 6,
                _ => 11
            };
            float phase = AnimStateTime * AnimSpeed * 24f / span;
            bool loop = _currentState is "idle" or "walk" or "charge" or "ride_legs" || (seated && _currentState == "guard_up");
            _anim.Play(TroopMotionHash(), 0, loop ? Mathf.Repeat(phase,1f) : Mathf.Clamp01(phase));
            SyncUpperBodyAdvanceLayer(_currentState, 0f);
        }

        private void SyncUpperBodyAdvanceLayer(string stateName, float fade)
        {
            if (IsUsingBat || !_anim || !_anim.isHuman || _anim.layerCount < 2 || !_anim.runtimeAnimatorController) return;
            if (!IsAlive || _guardBrokenTimer > 0f || _guardHitAnimTimer > 0f || _knockdownPhase > 0)
            {
                _anim.SetLayerWeight(1, 0f);
                return;
            }

            // Mounted Humanoid cavalry: Layer 0 drives horse gait, Layer 1 drives sword swings / lance thrusts / bow shots / guard!
            if (IsMounted)
            {
                bool isMountedAction = stateName is "right" or "left" or "up" or "down" or "heavy" or "spear_thrust"
                    or "bow_aim" or "bow_draw" or "bow_fire" or "guard_up" or "guard_hit";
                if (!isMountedAction)
                {
                    _anim.SetLayerWeight(1, 0f);
                    return;
                }
                int mHash = Animator.StringToHash(stateName);
                if (!_anim.HasState(1, mHash))
                {
                    _anim.SetLayerWeight(1, 0f);
                    return;
                }
                _anim.SetLayerWeight(1, 1f);
                if (fade > 0.001f) _anim.CrossFadeInFixedTime(mHash, fade, 1, 0f);
                else _anim.Play(mHash, 1, 0f);
                return;
            }

            if (stateName is not ("walk" or "charge"))
            {
                _anim.SetLayerWeight(1, 0f);
                return;
            }

            string upperState = _movesetKind switch
            {
                WeaponMovesetKind.OneHandShield => "guard_up",
                WeaponMovesetKind.TwoHandHeavy => "upper_hold",
                WeaponMovesetKind.Polearm => "upper_hold",
                WeaponMovesetKind.Bow => "upper_hold",
                _ => null
            };
            float targetWeight = _movesetKind switch
            {
                WeaponMovesetKind.OneHandShield => 0.90f,
                WeaponMovesetKind.TwoHandHeavy => 0.85f,
                WeaponMovesetKind.Polearm => 0.85f,
                WeaponMovesetKind.Bow => 0.72f,
                _ => 0f
            };
            if (string.IsNullOrEmpty(upperState) || targetWeight <= 0f)
            {
                _anim.SetLayerWeight(1, 0f);
                return;
            }
            int hash = Animator.StringToHash(upperState);
            if (!_anim.HasState(1, hash))
            {
                _anim.SetLayerWeight(1, 0f);
                return;
            }
            _anim.SetLayerWeight(1, targetWeight);
            if (fade > 0.001f) _anim.CrossFadeInFixedTime(hash, fade, 1, 0f);
            else _anim.Play(hash, 1, 0f);
        }
    }
}
