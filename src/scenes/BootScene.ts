import Phaser from 'phaser';
import atlas from '../art/atlas.png?inline';
import heroes from '../art/heroes.png?inline';
import { officer } from '../rules/officers';
import { resume } from '../save';
import { CampaignState, createInitialCampaign, roster } from '../rules/gameState';

export default class BootScene extends Phaser.Scene {
  constructor() {
    super('boot');
  }

  preload() {
    if (!this.textures.exists('atlas')) {
      this.load.image('atlas', atlas);
    }
    document.documentElement.style.setProperty('--portraits', 'url("' + heroes + '")');
    document.documentElement.style.setProperty('--atlas', 'url("' + atlas + '")');
  }

  create(): void {
    const saved = resume();
    const menu = document.createElement('dialog');
    menu.className = 'dispatch title';
    menu.innerHTML = '<small>沙 盒 战 役　／　群 雄 并 起</small><h1>三国行纪</h1><p>选一支义军，经营坊市，或投军夺城。按 F 查看商路，送货赚取营木。点城池营建街区，安置百姓。</p>';
    const list = document.createElement('div');
    list.className = 'selection';
    const choice = (label: string, state: CampaignState) => {
      const button = document.createElement('button');
      const o = officer(state.player.name);
      const continuing = state === saved;
      if (continuing) button.textContent = o.name + '　' + label;
      else {
        button.className = 'officer';
        button.style.setProperty('--face', o.portrait + '%');
        button.innerHTML = `<i class="portrait"></i><strong>${o.name}</strong><em>${o.army} · ${o.trait}</em><span>${o.bonus}</span><small>${label}</small>`;
      }
      button.onclick = () => {
        menu.close();
        menu.remove();
        this.registry.set('campaign', state);
        this.scene.start('world');
        if (!this.scene.isActive('hud')) this.scene.launch('hud');
      };
      (continuing ? menu : list).append(button);
    };
    if (saved) {
      choice(`继续 · ${saved.player.name}　 第 ${saved.day} 日　 平匪 ${saved.victories}/3　履约 ${saved.deliveries} 次`, saved);
      const warning = document.createElement('p');
      warning.textContent = '选择下方部队重新起兵，将覆盖本机进度。';
      menu.append(warning);
    }
    for (const [name, infantry, cavalry, archer] of [
      ['中原义勇', 10, 3, 3], ['北地游骑', 5, 8, 3], ['荆楚弓营', 6, 2, 8],
    ] as const) {
      const state = createInitialCampaign();
      state.player.name = name;
      state.player.troops = roster(infantry,cavalry,archer);
      choice(`步 ${infantry}　骑 ${cavalry}　弓 ${archer}`, state);
    }
    menu.append(list);
    menu.oncancel = event => event.preventDefault();
    document.body.append(menu);
    menu.showModal();
  }

}
