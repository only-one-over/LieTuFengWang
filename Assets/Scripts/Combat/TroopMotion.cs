using RiverMarch.Battle;
using UnityEngine;

namespace RiverMarch.Combat
{
    public sealed partial class BattleSoldier
    {
        private int _motionKit;
        private float _naturalPace = 1f;
        private float _riderSwingTime;

        private int _gaitHash, _upperHash;
        private float _upperWeight, _upperGoal;
        private static readonly int ArmSpeed = Animator.StringToHash(HeroMotion.RiderSpeed);

        private string MeleeMotion()
        {
            int variant = (_seed + _bossAttackCount) & 3;
            if (!IsBoss)
            {
                if (_motionKit == 1) return IsMounted || variant != 2 ? "spear_thrust" : "up";
                if (_motionKit == 4 && IsMounted) return variant % 2 == 0 ? "left" : "right";
                if (_motionKit == 4) return variant switch { 0 => "spear_thrust", 1 => "left", 2 => "up", _ => "down" };
                if (_motionKit == 5) return variant switch { 0 => "right", 1 => "up", 2 => "left", _ => "heavy" };
                if (IsMounted || _loadout.Weapon is 30 or 31) return variant % 2 == 0 ? "left" : "right";
                if (_movesetKind == WeaponMovesetKind.OneHandShield) return variant switch { 1 => "left", 3 => "up", _ => "right" };
            }
            return variant switch { 0 => "right", 1 => "left", 2 => "up", _ => "down" };
        }

        private string NearMotion()
        {
            if (IsBoss || _currentState == "fall") return _currentState;
            if (IsMounted)
            {
                if (_anim != null && _anim.isHuman)
                {
                    return WarHorseVisual.RiderGait(Velocity.magnitude);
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
            if (_anim && _anim.isHuman)
                return _currentState == "guard_up" && Role == SoldierRole.Archer ? "bow_aim" : _currentState;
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
            if (_troopMoveset && (state == "bow_fire" || _pendingWindup > 0f))
                return _troopMoveset.ActionRate(state, _pendingWindup, _loadout.Bolt);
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
            if (IsUsingBat || !IsAnimReady) return;
            _anim.speed = IsMounted && _anim.isHuman ? 1f : AnimSpeed;
            if (_anim.isHuman)
            {
                int state = TroopMotionHash();
                float length = _troopMoveset ? _troopMoveset.ClipSeconds(NearMotion(), 1f) : 1f;
                float t = AnimStateTime * _anim.speed / length;
                _gaitHash = IsMounted ? state : 0;
                _anim.Play(state, 0, IsMounted || _currentState is "idle" or "walk" or "charge" ? Mathf.Repeat(t, 1f) : Mathf.Clamp01(t));
                SyncUpperBodyAdvanceLayer(_currentState, 0f);
                return;
            }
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

        private void UpdateMotionBlend(float dt)
        {
            if (IsUsingBat || !IsAnimReady) return;
            if (_upperWeight != _upperGoal)
            {
                _upperWeight = Mathf.MoveTowards(_upperWeight, _upperGoal, dt * (_upperGoal > 0f ? 12f : 8f));
                if (_anim.layerCount >= 2) _anim.SetLayerWeight(1, _upperWeight);
            }
            if (!IsMounted || !IsAlive || !_anim.isHuman) return;
            int gait = Animator.StringToHash(WarHorseVisual.RiderGait(Velocity.magnitude));
            if (gait == _gaitHash || !_anim.HasState(0, gait)) return;
            _gaitHash = gait;
            _anim.CrossFadeInFixedTime(gait, .15f, 0);
        }

        private void SyncUpperBodyAdvanceLayer(string stateName, float fade)
        {
            if (IsUsingBat || !_anim || !_anim.isHuman || _anim.layerCount < 2 || !_anim.runtimeAnimatorController) return;
            string pose = null;
            _upperGoal = 0f;
            if (IsAlive && _guardBrokenTimer <= 0f && _guardHitAnimTimer <= 0f && _knockdownPhase == 0)
            {
                if (IsMounted && stateName is "right" or "left" or "up" or "down" or "heavy" or "spear_thrust"
                    or "bow_aim" or "bow_draw" or "bow_fire" or "guard_up" or "guard_hit")
                {
                    pose = stateName;
                    _upperGoal = 1f;
                }
                else if (!IsMounted && stateName is "walk" or "charge")
                {
                    if (_movesetKind == WeaponMovesetKind.OneHandShield) { pose = "guard_up"; _upperGoal = .78f; }
                    if (_movesetKind is WeaponMovesetKind.TwoHandHeavy or WeaponMovesetKind.Polearm or WeaponMovesetKind.Bow)
                    {
                        pose = "upper_hold";
                        _upperGoal = _movesetKind == WeaponMovesetKind.Bow ? .68f : .8f;
                    }
                }
            }
            int hash = pose != null ? Animator.StringToHash(pose) : 0;
            if (hash != 0 && !_anim.HasState(1, hash)) { hash = 0; _upperGoal = 0f; }
            if (fade <= .001f || !IsAlive)
            {
                _upperWeight = _upperGoal;
                _anim.SetLayerWeight(1, _upperWeight);
            }
            if (hash != 0)
            {
                if (_troopMoveset) _anim.SetFloat(ArmSpeed, IsMounted ? AnimSpeed : 1f);
                if (_upperWeight <= .001f || fade <= .001f) _anim.Play(hash, 1, 0f);
                else if (_upperHash != hash || IsMounted) _anim.CrossFadeInFixedTime(hash, fade, 1, 0f);
            }
            _upperHash = hash;
        }
    }
}
