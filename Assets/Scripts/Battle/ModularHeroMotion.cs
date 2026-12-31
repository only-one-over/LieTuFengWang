using RiverMarch.Combat;
using UnityEngine;

namespace RiverMarch.Battle
{
    public sealed partial class ModularHeroAppearance
    {
        Animator _motionAnimator;
        Animator MotionAnimator => _motionAnimator ? _motionAnimator : (_motionAnimator = GetComponentInChildren<Animator>(true));
        bool _riding;
        string _riderPose;
        float _riderBlend;

        void BlendRiderArms()
        {
            if (!_riding || _arms < 0) return;
            float goal = _riderPose == null ? 0f : 1f;
            if (_riderBlend == goal) return;
            _riderBlend = PreviewPaused ? goal : Mathf.MoveTowards(_riderBlend, goal, Time.deltaTime * (goal > 0 ? 15f : 9f));
            if (MotionAnimator && MotionAnimator.layerCount > _arms) MotionAnimator.SetLayerWeight(_arms, _riderBlend);
        }
        int _arms = -1;
        public bool OnBattlefield { get; set; }
        public bool PreviewPaused { get; private set; }
        public float PreviewRate { get; private set; } = 1f;

        float GripHeight(int weapon)
        {
            float baseline = weapon switch { 1 or 7 or 8 or 9 or 10 or 21 or 23 => -.026f, 2 or 11 or 12 or 26 or 27 => .044f, 5 or 17 or 18 or 24 or 25 => .135f, _ => 0f };
            return baseline + GripOffset(weapon);
        }

        float GripOffset(int weapon)
        {
            int off = Current.gripMillimeters != null && weapon >= 0 && weapon < Current.gripMillimeters.Length ? Current.gripMillimeters[weapon] : 0;
            return off * .001f;
        }

        public string ResolveMotion(Animator anim, string request)
        {
            // Unified weapon-driven moveset controllers (AOC_MS_*): every weapon class shares one
            // conflict-free canonical slot layout (idle/walk/charge/right/left/up/down/heavy/guard_up/...)
            bool isUnified = !anim.HasState(0, Animator.StringToHash("sword_slash"))
                          && anim.HasState(0, Animator.StringToHash("upper_hold"));
            if (isUnified)
            {
                string canonical = request switch
                {
                    "block_idle" or "shield_guard" or "heavy_block" => "guard_up",
                    "break" or "head_hit" or "chest_hit" => "hit_right",
                    "solo_idle" or "shield_ready" or "sword_idle" or "heavy_idle" or "blade_idle" or "lance_idle" or "unarmed_idle" => "idle",
                    "sword_walk" or "heavy_walk" or "blade_walk" or "lance_walk" or "unarmed_walk" or "pike_drill" => "walk",
                    "sword_run" or "heavy_run" or "blade_run" or "lance_run" or "unarmed_run" => "charge",
                    "solo_cut" or "shield_cut" or "sword_slash" or "jab" or "heavy_right" or "blade_slash" or "unarmed_attack" => "right",
                    "shield_strike" or "sword_slash_2" or "cross" or "heavy_left" => "left",
                    "sword_slash_3" or "heavy_up" => "up",
                    "sword_slash_4" or "heavy_down" => "down",
                    "sword_heavy" => "heavy",
                    "spear_stab" => "spear_thrust",
                    _ => request
                };
                return anim.HasState(0, Animator.StringToHash(canonical)) ? canonical : "idle";
            }

            string state = request switch
            {
                "idle" => GetIdleState(),
                "walk" => GetWalkState(),
                "charge" or "dash" => GetRunState(),
                "left" or "right" or "up" or "down" or "heavy" => GetAttackState(request),
                "guard_up" or "block_idle" => Current.shieldIndex > 0 ? "shield_guard" :
                    GetWeaponClass() switch
                    {
                        WeaponClass.Polearm or WeaponClass.TwoHandHeavy => "heavy_block",
                        WeaponClass.Unarmed => "unarmed_idle",
                        _ => "guard_up"
                    },
                "break" => "head_hit",
                "hit_right" when Current.shieldIndex == 0 => "chest_hit",
                _ => request
            };
            if (anim.HasState(0, Animator.StringToHash(state)) ||
                (HeroMotion.OneShot(state) && anim.HasState(0, Animator.StringToHash("hero_" + state)))) return state;
            string fallback = state switch
            {
                "blade_idle" or "lance_idle" => "heavy_idle",
                "blade_walk" or "lance_walk" => "heavy_walk",
                "blade_run" or "lance_run" => "heavy_run",
                "blade_slash" => "heavy_right",
                "solo_cut" or "shield_cut" => "sword_slash",
                "jab" or "cross" => "unarmed_attack",
                "chest_hit" or "head_hit" => "hit_right",
                "shield_strike" => "sword_slash_2",
                "shield_guard" => "guard_up",
                "shield_ready" or "solo_idle" => "sword_idle",
                _ => "idle"
            };
            return anim.HasState(0, Animator.StringToHash(fallback)) ? fallback : "idle";
        }

        public static int MotionHash(Animator anim, int layer, string state)
        {
            if (HeroMotion.OneShot(state))
            {
                int action = Animator.StringToHash("hero_" + state);
                if (anim.HasState(layer, action)) return action;
            }
            return Animator.StringToHash(state);
        }

        public void SetRider(bool riding)
        {
            var anim = MotionAnimator;
            if (!anim || !anim.runtimeAnimatorController) return;
            if (_arms >= 0 && _riding == riding) return;
            if (_arms < 0) _arms = anim.GetLayerIndex(HeroMotion.RiderLayer);
            _riding = riding;
            if (_arms < 0) return;
            if (!riding || _riderPose == null)
            {
                _riderPose = null;
                _riderBlend = 0f;
                anim.SetLayerWeight(_arms, 0);
                anim.SetFloat(HeroMotion.RiderSpeed, 1f);
            }
        }

        public void RiderArms(string action, float speed, bool restart)
        {
            if (!_riding || _arms < 0) return;
            var anim = MotionAnimator;
            // Weapon source takes contain full swings. Never loop one as a saddle idle.
            string pose = action;
            if (pose == null && _riderPose == null) return;
            if (pose == null || !anim.HasState(_arms, MotionHash(anim, _arms, pose)))
            {
                _riderPose = null;
                return;
            }
            anim.SetFloat(HeroMotion.RiderSpeed, speed);
            if (_riderBlend <= .001f || PreviewPaused)
                anim.Play(MotionHash(anim, _arms, pose), _arms, 0);
            else if (_riderPose != pose || restart)
                anim.CrossFadeInFixedTime(MotionHash(anim, _arms, pose), restart ? .07f : .16f, _arms, 0);
            _riderPose = pose;
        }

        static bool Guarding(AnimatorStateInfo state) => state.IsName("guard_up") || state.IsName("block_idle") || state.IsName("shield_guard");

        float GuardWeight()
        {
            var anim = MotionAnimator;
            if (!anim || !anim.runtimeAnimatorController) return 0;
            int layer = _riding && _arms >= 0 ? _arms : 0;
            float a = Guarding(anim.GetCurrentAnimatorStateInfo(layer)) ? 1 : 0;
            return !anim.IsInTransition(layer) ? a : Mathf.SmoothStep(a, Guarding(anim.GetNextAnimatorStateInfo(layer)) ? 1 : 0,
                anim.GetAnimatorTransitionInfo(layer).normalizedTime);
        }

        private bool _trialRelease;
        private float _previewWindup;

        private string TrialState()
        {
            int weapon = Current?.weaponIndex ?? 1;
            return TroopLoadout.StrikeFor(weapon) switch
            {
                StrikeKind.Bolt => "bow_aim",
                StrikeKind.Arrow => "bow_draw",
                StrikeKind.Polearm => TroopLoadout.IsGlaive(weapon) ? "left" : "spear_thrust",
                StrikeKind.Hammer => "heavy",
                StrikeKind.Axe => "up",
                StrikeKind.GreatBlade => "down",
                _ => "right"
            };
        }

        public void PlayPreview(string request) => PlayPreview(request, 0f);

        internal void PlayPreview(string request, float windup)
        {
            var anim = MotionAnimator;
            if (!anim || !anim.runtimeAnimatorController) return;
            _preview = anim;
            bool attack = request == "mounted_attack";
            bool trial = attack || request == "weapon_attack";
            if (trial) request = TrialState();
            if (Current?.weaponIndex == 20 && request == "bow_draw") request = "bow_aim";
            DrawingArrow = request is "bow_draw" or "bow_aim";
            DrawProgress = 0f;
            _trialRelease = trial && DrawingArrow;
            _previewWindup = windup > 0f ? windup : request == "bow_aim" ? .55f :
                (_activeMoveset ? _activeMoveset.ClipSeconds(request, .6f) : .6f);
            bool mounted = attack || request.StartsWith("ride_");
            SetRider(mounted);
            float rate = windup > 0f && _activeMoveset
                ? _activeMoveset.ActionRate(request, windup, Current?.weaponIndex == 20) : 1f;
            anim.speed = PreviewPaused ? 0f : PreviewRate * (attack ? 1f : rate);
            if (attack && _arms < 0) SetRider(false);
            else if (attack)
            {
                string swing = ResolveMotion(anim, request);
                if (!anim.GetCurrentAnimatorStateInfo(0).IsName("ride_gallop"))
                    anim.Play("ride_gallop", 0, 0);
                RiderArms(swing, rate, true);
                _previewAttack = MotionHash(anim, _arms, swing);
                if (PreviewPaused) anim.Update(0);
                return;
            }
            if (_riding) RiderArms(null, 1, false);
            string state = ResolveMotion(anim, request);
            int hash = MotionHash(anim, 0, state);
            if (!anim.HasState(0, hash)) return;
            _previewAttack = DrawingArrow || HeroMotion.OneShot(state) ? hash : 0;
            if (PreviewPaused)
            {
                anim.Play(hash, 0, 0);
                anim.Update(0);
            }
            else anim.CrossFadeInFixedTime(hash, windup > 0f ? .065f : .13f, 0, 0);
        }

        public void SetPreviewRate(float rate)
        {
            _preview = MotionAnimator;
            PreviewPaused = rate <= 0;
            if (!PreviewPaused) PreviewRate = rate;
            if (_preview) _preview.speed = PreviewPaused ? 0 : PreviewRate;
        }

        public void StepPreview()
        {
            SetPreviewRate(0);
            if (!_preview) return;
            _preview.speed = 1;
            _preview.Update(1f / 30f);
            _preview.speed = 0;
            AdvancePreview(1f / 30f);
        }

        void UpdateMotionPreview()
        {
            if (_preview && !PreviewPaused && _previewAttack != 0) AdvancePreview(Time.deltaTime * PreviewRate);
        }

        private void AdvancePreview(float dt)
        {
            if (DrawingArrow)
            {
                DrawProgress = Mathf.MoveTowards(DrawProgress, 1f, dt / Mathf.Max(.05f, _previewWindup));
                if (DrawProgress < 1f || !_trialRelease) return;
                _trialRelease = false;
                DrawingArrow = false;
                if (_riding && _arms >= 0)
                {
                    float rate = _activeMoveset ? _activeMoveset.ActionRate("bow_fire", 0f, Current?.weaponIndex == 20) : 1f;
                    RiderArms("bow_fire", rate, true);
                    _previewAttack = MotionHash(_preview, _arms, "bow_fire");
                }
                else PlayPreview("bow_fire", _previewWindup);
                return;
            }
            int layer = _riding && _arms >= 0 ? _arms : 0;
            if (_previewAttack == 0 || _preview.IsInTransition(layer)) return;
            var state = _preview.GetCurrentAnimatorStateInfo(layer);
            if ((state.shortNameHash == _previewAttack && state.normalizedTime >= .93f) || state.IsName("idle"))
            {
                _previewAttack = 0;
                if (_riding) RiderArms(null, 1, false);
                else PlayPreview("idle");
            }
        }

        void OnAnimatorIK(int layer)
        {
            if (layer != 0 || Current == null || Current.disablePoseIK || _riding) return;
            var anim = MotionAnimator;
            if (!anim || !anim.isHuman) return;
            var st = anim.GetCurrentAnimatorStateInfo(0);
            if (st.IsName("fall") || st.IsName("fall_back")) return;
            bool thrust = st.IsName("hero_spear_stab") || st.IsName("spear_stab") || st.IsName("spear_thrust");
            bool heavy = st.IsName("hero_blade_slash") || st.IsName("hero_heavy_up") ||
                (GetWeaponClass() == WeaponClass.TwoHandHeavy && (st.IsName("up") || st.IsName("down") || st.IsName("heavy")));
            if (thrust || heavy)
            {
                // Bias the body only during the stroke, keeping the actor and hit volume in place.
                float phase = Mathf.Clamp01(st.normalizedTime);
                float lean = Mathf.Sin(phase * Mathf.PI);
                if (anim.IsInTransition(0)) lean *= 1 - Mathf.Clamp01(anim.GetAnimatorTransitionInfo(0).normalizedTime);
                anim.bodyPosition += (transform.forward * (thrust ? .046f : .024f) - transform.up * .016f) * lean;
                anim.bodyRotation = Quaternion.AngleAxis(lean * 3f, transform.right) * anim.bodyRotation;
            }
            if (OnBattlefield)
            {
                GroundFoot(anim, AvatarIKGoal.LeftFoot);
                GroundFoot(anim, AvatarIKGoal.RightFoot);
            }
            if (!_activeWeapon || _rightGrip == null || _leftGrip == null) return;
            var wCls = GetWeaponClass();
            if (wCls is not (WeaponClass.TwoHandHeavy or WeaponClass.Polearm)) return;
            var right = _handR.TransformPoint(_rightGrip.center);
            var left = _handL.TransformPoint(_leftGrip.center);
            Vector3 axis = _handR.TransformDirection(_rightGrip.shaft);
            Vector3 delta = left - right;
            float gap = delta.magnitude;
            if (gap < .045f) return;
            // Blend the mocap line with the wrist axis. Never move a wrist far to satisfy a grip.
            if (Vector3.Dot(delta,axis) < 0) axis = -axis;
            var line = Vector3.Slerp(delta.normalized,axis,.32f);
            float spacing = Current.weaponIndex is 2 or 11 or 12 or 26 or 27 ? .155f : Current.weaponIndex is 5 or 17 or 18 or 24 or 25 ? .24f : .38f;
            Vector3 correction = Vector3.ClampMagnitude(line * spacing * transform.lossyScale.y - delta, .115f);
            anim.SetIKPositionWeight(AvatarIKGoal.LeftHand, .88f);
            anim.SetIKPosition(AvatarIKGoal.LeftHand, _handL.position + correction);
        }

        static void GroundFoot(Animator anim, AvatarIKGoal goal)
        {
            var pos = anim.GetIKPosition(goal);
            float ground = BattleTerrainHeight.SampleHeight(pos.x, pos.z);
            float offset = goal == AvatarIKGoal.LeftFoot ? anim.leftFeetBottomHeight : anim.rightFeetBottomHeight;
            float lift = pos.y - anim.transform.position.y - offset;
            float weight = 1 - Mathf.SmoothStep(0,1,Mathf.InverseLerp(.025f,.16f,lift));
            pos.y += Mathf.Clamp(ground - anim.transform.position.y, -.12f, .12f);
            anim.SetIKPositionWeight(goal, weight);
            anim.SetIKPosition(goal, pos);
            if (weight < .05f) return;
            Vector3 normal = BattleTerrainHeight.SampleNormal(pos.x, pos.z);
            Quaternion tilt = Quaternion.RotateTowards(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, normal), 18f);
            anim.SetIKRotationWeight(goal, weight);
            anim.SetIKRotation(goal, tilt * anim.GetIKRotation(goal));
        }
    }
}
