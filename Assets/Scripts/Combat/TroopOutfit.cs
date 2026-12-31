using RiverMarch.Battle;
using UnityEngine;
using HandGrip = RiverMarch.Battle.ModularHeroAppearance.HandGrip;

namespace RiverMarch.Combat
{
    public sealed partial class BattleSoldier
    {
        private HandGrip _weaponGrip, _supportGrip;
        private Transform _handWeapon, _handShield;
        private RangedGrip _rangeGrip;
        private int _visualWeapon;
        private bool _twoHanded;
        private float _shieldRaise;
        private Texture _troopPalette;
        private Renderer _paletteShield;

        // Resolve the forge selection once per formation. Only the selected meshes and rig
        // are cloned for each soldier, never the wardrobe, preview controller or unused parts.
        public static GameObject BuildUniform(ModularHeroAppearance library, CustomTroopDef unit) =>
            unit != null ? BuildUniform(library, unit.ToHeroRecipe()) : null;

        public static GameObject BuildUniform(ModularHeroAppearance library, ModularHeroRecipe sourceRecipe)
        {
            if (!library || sourceRecipe == null) return null;
            var source = Instantiate(library);
            var anim = source.GetComponent<Animator>();
            if (!anim || !anim.isHuman)
            {
                Destroy(source.gameObject);
                return null;
            }
            var recipe = sourceRecipe.Clone();
            recipe.weaponIndex = recipe.shieldIndex = 0;
            source.Apply(recipe);
            source.enabled = false;
            anim.enabled = false;
            var template = new GameObject("TroopUniform");
            template.SetActive(false);
            var visual = new GameObject("VisualRoot");
            visual.transform.SetParent(template.transform, false);
            visual.transform.localScale = source.transform.localScale;
            // Keep the source root as the discard bin. Do not destroy any imported assets.
            foreach (var part in source.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (!part.gameObject.activeSelf && part.transform.childCount == 0)
                    part.transform.SetParent(source.transform, false);
            for (int i = source.transform.childCount - 1; i >= 0; i--)
            {
                var child = source.transform.GetChild(i);
                if (!child.gameObject.activeSelf && child.childCount == 0) continue;
                child.SetParent(visual.transform, false);
            }
            var runtime = visual.AddComponent<Animator>();
            runtime.avatar = anim.avatar;
            runtime.runtimeAnimatorController = anim.runtimeAnimatorController;
            runtime.applyRootMotion = false;
            source.gameObject.SetActive(false);
            Destroy(source.gameObject);
            return template;
        }

        // Called before Init takes its renderer snapshot, including on the small legacy wave roster.
        internal void Dress(ModularHeroAppearance library, int weapon, int shield, int palette = -1)
        {
            if (!library) return;
            _anim = GetComponentInChildren<Animator>(true);
            if (!_anim || !_anim.isHuman) return;
            Transform right = _anim.GetBoneTransform(HumanBodyBones.RightHand);
            Transform left = _anim.GetBoneTransform(HumanBodyBones.LeftHand);
            if (!right || !left) return;

            if (palette >= 0 && library.palettes != null && library.palettes.Length > 0)
                _troopPalette = library.palettes[palette % library.palettes.Length];
            _visualWeapon = weapon;
            _twoHanded = ModularHeroAppearance.ClassFor(weapon) is ModularHeroAppearance.WeaponClass.Polearm
                or ModularHeroAppearance.WeaponClass.TwoHandHeavy;
            _handWeapon = MountProp(weapon == 19 ? left : right, library.weapons, weapon);
            _handShield = MountProp(left, library.shields, shield);
            // Only the modular shields share body UVs. Imported shields have a dedicated material.
            if (_handShield && _troopPalette && library.shieldMaterials != null &&
                shield <= library.shieldMaterials.Length && !library.shieldMaterials[shield - 1])
                _paletteShield = _handShield.GetComponentInChildren<Renderer>();
            if (_handWeapon || weapon == 0)
            {
                HideStock(right, "WeaponSocket");
                HideStock(left, "BowSocket");
            }
            if (_handShield || shield == 0) HideStock(left, "ShieldSocket");
            if (!_handWeapon && !_handShield) return;

            _weaponGrip = new HandGrip(right, true);
            _supportGrip = new HandGrip(left, false);
            if (_handWeapon && weapon is 19 or 20)
                _rangeGrip = new RangedGrip(_handWeapon, weapon, _weaponGrip, _supportGrip);
            _weaponGrip.SetClosed(_handWeapon && weapon != 19);
            _supportGrip.SetClosed(_handShield || _twoHanded || weapon is 19 or 20);
            AlignHands();
        }

        private static void HideStock(Transform hand, string socket)
        {
            var old = hand.Find(socket);
            if (old) old.gameObject.SetActive(false);
        }

        private Transform MountProp(Transform hand, GameObject[] items, int index)
        {
            if (index < 1 || items == null || index > items.Length || !items[index - 1]) return null;
            var prefab = items[index - 1];
            var prop = Instantiate(prefab, hand, false).transform;
            float scale = transform.InverseTransformVector(hand.TransformVector(Vector3.right)).magnitude;
            prop.localScale = prefab.transform.localScale / Mathf.Max(.0005f, scale);
            return prop;
        }

        private void AlignHands()
        {
            if (_rangeGrip != null)
            {
                float draw = _pendingArrow ? 1f - _pendingWindup / Mathf.Max(.1f, _loadout.Windup) : 0f;
                _rangeGrip.AdjustHands(transform, _pendingArrow, draw, _movingShot ? _shotBearing : Vector3.zero);
            }
            bool polearm = _handWeapon && _movesetKind == WeaponMovesetKind.Polearm &&
                PolearmGrip.Apply(transform, _handWeapon, _weaponGrip, _supportGrip, _anim, IsMounted,
                    TroopLoadout.IsGlaive(_visualWeapon), 0f);
            if (_handWeapon && !polearm)
                ModularHeroAppearance.PoseWeapon(transform, _handWeapon, _visualWeapon, _weaponGrip, _supportGrip,
                    _twoHanded, shotAxis: _rangeGrip?.AimForward ?? Vector3.zero);
            _rangeGrip?.ShowRound(_pendingArrow);
            if (_handShield)
                ModularHeroAppearance.PoseShield(transform, _handShield, _supportGrip, _shieldRaise);
        }

        private void LateUpdate()
        {
            // One-handed props already follow their bone. Only solve a second contact up close.
            if (IsUsingBat || !IsAlive || _weaponGrip == null || (!_twoHanded && !_handShield && _visualWeapon is not (19 or 20))) return;
            if (_battle && _battle.Feedback && !_battle.Feedback.IsNearCamera(transform.position,
                !IsBoss && _battle.AllSoldiers.Count > 350 ? 17f : 28f))
            {
                _rangeGrip?.ShowRound(false);
                return;
            }
            float guard = _currentState is "guard_up" or "guard_hit" ? 1f :
                _currentState is "walk" or "charge" ? .5f : 0f;
            _shieldRaise = Mathf.MoveTowards(_shieldRaise, guard, Time.deltaTime * 8f);
            AlignHands();
        }
    }
}
