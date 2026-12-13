import Phaser from 'phaser';
import BootScene from './scenes/BootScene';
import WorldMapScene from './scenes/WorldMapScene';
import BattleScene from './scenes/BattleScene';
import TownScene from './scenes/TownScene';
import HudScene from './scenes/HudScene';

const config: Phaser.Types.Core.GameConfig = {
  type: Phaser.AUTO,
  parent: 'game',
  width: 1280,
  height: 720,
  transparent: true,
  scale: {
    mode: Phaser.Scale.FIT,
    autoCenter: Phaser.Scale.CENTER_BOTH,
  },
  physics: {
    default: 'arcade',
    arcade: {
      gravity: { x: 0, y: 0 },
      debug: false,
    },
  },
  scene: [BootScene, WorldMapScene, TownScene, BattleScene, HudScene],
};

const game = new Phaser.Game(config);
Object.assign(window, { game });
