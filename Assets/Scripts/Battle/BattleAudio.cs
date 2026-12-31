using RiverMarch.Audio;
using RiverMarch.Campaign;
using RiverMarch.Combat;
using RiverMarch.Mobile;
using UnityEngine;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Thin backward-compatible battle facade over the persistent cross-scene GameAudioManager.
    /// Keeps all existing BattleVerticalSlice / HeroCombatController / CombatPlayModeTests calls
    /// intact while adding world-position attenuation, hoofbeats, and scene cue helpers.
    /// </summary>
    public sealed class BattleAudio : MonoBehaviour
    {
        private GameAudioManager _mgr;
        private GameAudioManager Mgr => _mgr != null ? _mgr : (_mgr = GameAudioManager.Ensure());

        public bool IsMuted => Mgr.IsMuted;
        public GameAudioManager Manager => Mgr;

        private void Awake()
        {
            _mgr = GameAudioManager.Ensure();
        }

        private void OnDestroy()
        {
            if (_mgr != null)
            {
                _mgr.SetCombatActive(false);
                _mgr.SetOverviewDuck(false);
                _mgr.UpdateWindRush(0f);
            }
        }

        public void SetCombatActive(bool active) => Mgr.SetCombatActive(active);
        public void SetOverviewDuck(bool active) => Mgr.SetOverviewDuck(active);
        public void SetBattleCue(BgmCue bgm, AmbienceCue ambience) => Mgr.SetSceneAudio(bgm, ambience, 0.9f);
        public bool ToggleMute() => Mgr.ToggleMute();

        public void PlaySwing(bool heavy) => Mgr.PlaySwing(heavy);
        internal void PlaySwing(StrikeKind kind, bool heavy) => Mgr.PlaySwing(kind, heavy);
        internal void PlayContact(in CombatContact hit, Vector3? backgroundPos = null) => Mgr.PlayContact(hit, backgroundPos);
        public void PlayHit(bool heavy, bool kill) => Mgr.PlayHit(heavy, kill);
        public void PlayChargeReady(bool bow = false) => Mgr.PlayChargeReady(bow);
        internal void PlayIncomingSwing(StrikeKind kind, Vector3 source, Vector3 player) => Mgr.PlayIncomingSwing(kind, source, player);
        public void PlayBackgroundClash() => Mgr.PlayBackgroundClash();
        public void PlayBackgroundClashAt(Vector3 worldPos) => Mgr.PlayBackgroundClash(worldPos);
        public void PlayParry(bool perfect) => Mgr.PlayParry(perfect);
        public void PlayArrowTwang(bool crossbow = false) => Mgr.PlayArrowTwang(null, crossbow);
        public void PlayArrowTwangAt(Vector3 worldPos, bool crossbow = false) => Mgr.PlayArrowTwang(worldPos, crossbow);
        public void PlayArrowHit() => Mgr.PlayArrowHit();
        public void PlayArrowHitAt(Vector3 worldPos, string surface = null) => Mgr.PlayArrowHit(worldPos, surface);
        internal void PlayArrowPass(Vector3 position, Vector3 player) => Mgr.PlayArrowPass(position, player);
        internal void PlayCatapult(Vector3 worldPos, bool impact) => Mgr.PlayCatapult(worldPos, impact);
        public void PlayDash() => Mgr.PlayDash();
        public void PlayFootstep(bool inWater) => Mgr.PlaySurfaceStep(inWater ? "water" : "earth");
        public void PlaySurfaceStep(string surface) => Mgr.PlaySurfaceStep(surface);
        public void PlayHoofbeat(bool gallop, string surface) => Mgr.PlayHoofbeat(gallop, surface);
        public void PlayHorseMount() => Mgr.PlayHorseMount();
        public void PlayHorseFall() => Mgr.PlayHorseFall();
        public void PlayWarDrum(float accent = 1f) => Mgr.PlayWarDrum(accent);
        public void PlayHorn() => Mgr.PlayHorn();
        public void PlayHeroSwitch() => Mgr.PlayHeroSwitch();
        public void PlayBossTelegraph() => Mgr.PlayBossTelegraph();
        public void PlayBossSlam() => Mgr.PlayBossSlam();
        public void PlayVictory() => Mgr.PlayVictory();
        public void PlayDefeat() => Mgr.PlayDefeat();
        public void PlayBreach() => Mgr.PlayBreach();
        public void PlayFracture() => Mgr.PlayFracture();
        public void PlayRetreat() => Mgr.PlayRetreat();
        public void PlayCommandSignal() => Mgr.PlayCommandSignal();
        public void PlayMaterialHit(ArmorTier armor, bool blocked, bool shield) => Mgr.PlayMaterialHit(armor, blocked, shield);
        public void PlayMaterialHitAt(ArmorTier armor, bool blocked, bool shield, Vector3 worldPos) => Mgr.PlayMaterialHit(armor, blocked, shield, worldPos);
        public void UpdateWindRush(float speed) => Mgr.UpdateWindRush(speed);
        public void PlayOrder(ArmyOrder order) => Mgr.PlayOrder(order);
        public void PlayUi(UiSoundKind kind) => Mgr.PlayUi(kind);
    }
}
