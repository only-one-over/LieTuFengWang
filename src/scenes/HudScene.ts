import { wares } from '../rules/trade';
import Phaser from 'phaser';
import { CampaignState, getTotalTroops } from '../rules/gameState';
import { dailyCost } from '../rules/campaign';

export default class HudScene extends Phaser.Scene {
  private infoText!: Phaser.GameObjects.Text;
  private helpText!: Phaser.GameObjects.Text;

  constructor() {
    super('hud');
  }

  create(): void {
    this.infoText = this.add.text(16, 14, '', {
      fontSize: '16px',
      color: '#fef3c7',
      backgroundColor: '#1c1917cc',
      padding: { x: 10, y: 6 },
    });

    this.helpText = this.add.text(16, 676, '', {
      fontSize: '14px',
      color: '#e7e5e4',
      backgroundColor: '#1c1917cc',
      padding: { x: 10, y: 5 },
    });

    const refresh = () => this.renderHud();
    this.registry.events.on('changedata-hud-dirty', refresh);
    this.events.once('shutdown', () => {
      this.registry.events.off('changedata-hud-dirty', refresh);
    });

    this.renderHud();
  }

  private renderHud(): void {
    const campaign = this.registry.get('campaign') as CampaignState | undefined;
    if (!campaign) return;

    if (campaign.mode === 'world') {
      const p = campaign.player;
      const cost = dailyCost(campaign);
      const order=campaign.shipment;
      const title=order?'◆ '+campaign.cities.find(t=>t.id===order.dest)?.name+' '+wares[order.good].name+' '+campaign.cargo[order.good]+'/'+order.count+'  '+(campaign.day<=order.due?'限 '+order.due+' 日':'已逾期'):'悬赏 · '+(campaign.contract?.name??'未接');
      const warning = p.food < cost.food || p.gold < cost.gold ? '  ⚠ 粮饷不足' : '';
      this.infoText.setText(
        `第 ${campaign.day} 日    军资 ${p.gold}    粮草 ${p.food}    士气 ${p.morale}    兵力 ${getTotalTroops(p)}    平匪 ${campaign.victories}/3    ${title}${warning}`,
      );
      const save = this.registry.get('saved') ? '已存档' : '浏览器存储不可用';
      this.helpText.setText('点击行军　空格停　滚轮缩放　Home 全图　L 标注　[F] 商路　[I] 行情　[R] 行速　[C] 主将　[K] 行囊　[Q] 平匪　[B] 追敌　[J] 单挑　[G] 夺关　[M] 演武　[T] 天下    ' + save);
    }
  }
}
