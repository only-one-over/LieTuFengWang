import type { Field } from '../battle/fields';
import Phaser from 'phaser';
import { createInitialCampaign, roster, CampaignState, EnemyParty } from '../rules/gameState';
import { Result, settle } from '../rules/campaign';
import { Combat, Formation, survivors } from '../battle/combat';
import { Direction } from '../battle/exchange';
import { signal, toggleSound } from '../battle/signals';
import { BattleView } from '../battle/view';

export default class BattleScene extends Phaser.Scene {
  private combat!: Combat;
  private view!: BattleView;
  private keys = new Set<string>();
  private attack = false;
  private endDelay = 0;
  private ending?: Result;
  private muster = false;
  private finished = false;
  private paused = false;

  constructor() {
    super('battle');
  }

  create({ enemy, formation, muster, field }: { field?:Field; enemy: EnemyParty; formation: Formation; muster?: boolean }) {
    const terrain=enemy.cityId?'siege':enemy.id==='spar'?'court':field??'plain';
    const real = this.registry.get('campaign') as CampaignState;
    this.muster=!!muster;
    const c=this.muster ? createInitialCampaign() : real;
    if (this.muster) {
      c.player.name=real.player.name;
      c.worn={...real.worn};
      c.player.troops=enemy.id==='spar' ? roster() : enemy.cityId
        ? roster(12,4,6,{guard:4,runner:2,cataphract:2,sharpshooter:2})
        : roster(209,60,110,{guard:30,runner:10,cataphract:10,sharpshooter:20,tiger:10,scout:10,vanguard:10,sentinel:10,ranger:10});
    }
    this.ending=undefined;
    this.endDelay=0;
    this.finished = false;
    this.paused = false;
    this.attack = false;
    this.keys.clear();
    try {
      this.view = new BattleView(terrain, c.player.name);
    } catch (error) {
      this.finished = true;
      console.error(error);
      real.report = '无法开启三维战场。请使用支持 WebGL 2 的浏览器并启用硬件加速。此次未扣除兵力。';
      this.scene.start('world');
      return;
    }
    c.mode = 'battle';
    c.paused = false;
    this.combat = new Combat(c, enemy, formation,terrain);
    this.combat.reduced=this.view.duel.reduced;
    this.scene.setVisible(false, 'hud');
    const events = new AbortController();
    const opts = { signal: events.signal };
    if(this.combat.sparring) {
      this.view.zoom=4.6;
      this.view.pitch=.21;
    }
    const arrows:Record<string,Direction>={ArrowLeft:'left',ArrowRight:'right',ArrowUp:'up',ArrowDown:'down'};
    let dx=0,dy=0,chosen=false;
    const release = () => {
      this.view.cancelDrag();
      this.view.looking=false;
      this.view.menu=undefined;
      this.combat.releaseInput();
      dx=dy=0;chosen=false;
      this.keys.clear();
      this.attack = false;
    };
    window.addEventListener('keydown', event => {
      if (event.repeat || this.finished || this.ending) return;
      if(event.code==='KeyU') {this.view.duel.hidden=!this.view.duel.hidden;return;}
      if(!this.paused && !this.view.overhead && event.code==='AltLeft') {
        event.preventDefault();
        this.view.looking=true;
        return;
      }
      if (event.code === 'KeyN') { toggleSound(); return; }
      if (event.code === 'KeyO') { this.view.cycleQuality(); return; }
      if (event.code === 'Escape') {
        if(this.view.menu) {release();return;}
        return this.finish('撤军');
      }
      if(!this.combat.sparring && !this.paused && (event.code==='F1'||event.code==='F2')) {
        event.preventDefault();
        const open=this.view.menu!==event.code;
        release();
        if(open) this.view.menu=event.code;
        return;
      }
      if (event.code === 'KeyP') {
        release();
        this.paused = !this.paused;
        return;
      }
      if(event.code==='KeyH') {
        this.view.duel.reduced=!this.view.duel.reduced;
        this.combat.reduced=this.view.duel.reduced;
        return;
      }
      if(event.code==='KeyV' && !this.paused && !this.combat.sparring) {
        release();
        this.view.overhead=!this.view.overhead;
        this.combat.speed=0;
        return;
      }
      if (this.paused) return;
      if(this.view.menu) {
        const n=Number(event.code.replace('Digit',''));
        const c=this.combat;
        if(!Number.isInteger(n)||n<1||n>(this.view.menu==='F1'?5:4)) return;
        this.view.clearRally();
        if(this.view.menu==='F2') c.reform((['line','wedge','box','loose'] as const)[n-1]);
        else if(n===4) {this.view.overhead=true;c.speed=0;}
        else if(n===5) {
          const h=c.hero;
          c.rally({x:h.x-4*Math.sin(h.yaw),z:h.z+4*Math.cos(h.yaw)},h.yaw);
        } else c.order((['charge','follow','hold'] as const)[n-1]);
        signal('command');
        this.view.menu=undefined;
        return;
      }
      if (this.view.overhead && ['KeyW','KeyA','KeyS','KeyD','KeyQ','KeyE'].includes(event.code)) return;
      if(!this.view.overhead) {
        if(event.code==='KeyG') this.combat.assist=!this.combat.assist;
        if(event.code==='KeyL') this.combat.toggleLock();
        if(event.code==='KeyX') this.combat.toggleLock(true);
      }
      if(event.code==='Space' || arrows[event.code]) {
        event.preventDefault();
        if(this.view.overhead) return;
        dx=dy=0;chosen=false;
        if(arrows[event.code]) this.combat.selectDirection(arrows[event.code]);
      }
      if(event.code==='Space') this.combat.pressGuard();
      this.keys.add(event.code);
      if(this.combat.sparring) return;
      const siege=this.combat.siege;
      if(event.code==='KeyR' && siege && !siege.breached) siege.focus=1-siege.focus;
      if(event.code==='KeyF') this.combat.toggleHorse();
      const groups=['all','infantry','cavalry','archer'] as const;
      const groupKey=['Digit0','Digit4','Digit5','Digit6'].indexOf(event.code);
      if(groupKey>=0 || event.code==='Tab') {
        this.view.cancelDrag();
        this.view.clearRally();
        event.preventDefault();
        this.combat.group=groups[groupKey>=0?groupKey:(groups.indexOf(this.combat.group)+1)%groups.length];
      }
      if (['Digit1','Digit2','Digit3'].includes(event.code)) {
        this.view.cancelDrag();
        signal('command');
        this.view.clearRally();
      }
      if (event.code === 'Digit1') this.combat.order('charge');
      if (event.code === 'Digit2') this.combat.order('follow');
      if (event.code === 'Digit3') this.combat.order('hold');
    },opts);
    window.addEventListener('keyup',event=>{
      this.keys.delete(event.code);
      if(event.code==='AltLeft') this.view.looking=false;
    },opts);
    window.addEventListener('blur', () => { release(); this.paused = true; },opts);
    window.addEventListener('contextmenu', event => event.preventDefault(),opts);
    window.addEventListener('mousedown', event => {
      if(this.paused || this.ending || this.finished) return;
      if(this.view.menu || (this.view.overhead && event.button===2)) {
        if(event.button===2) release();
        return;
      }
      if(event.button===1 && !this.view.overhead) {
        event.preventDefault();
        this.combat.toggleLock();
        return;
      }
      if(event.button===2 && !this.view.overhead) {
        this.keys.add('MouseRight');
        this.combat.pressGuard();
        return;
      }
      if(event.button!==0) return;
      if (this.view.overhead) this.view.begin(event.clientX,event.clientY);
      else {
        dx=dy=0;chosen=false;
        this.attack=true;
        this.combat.pressAttack();
      }
    },opts);
    window.addEventListener('mouseup', event => {
      if(event.button===0 && this.view.overhead && !this.paused && !this.ending && !this.finished)
        this.view.place(this.combat,event.clientX,event.clientY);
      if(event.button===2) this.keys.delete('MouseRight');
      if (event.button === 0) this.attack = false;
    },opts);
    window.addEventListener('mousemove', event => {
      if(this.paused || this.ending || this.view.menu) return;
      if(this.view.overhead) return this.view.dragTo(event.clientX,event.clientY);
      if(this.view.looking) {
        this.view.orbit+=event.movementX*.006;
        this.view.pitch=Phaser.Math.Clamp(this.view.pitch+event.movementY*.004,.08,.95);
        return;
      }
      if(this.combat.hero.mounted && !this.attack && !this.keys.has('Space') && !event.buttons) {
        this.combat.turn(event.movementX*.005);
        this.view.pitch=Phaser.Math.Clamp(this.view.pitch+event.movementY*.003,.08,.95);
        return;
      }
      if(!(event.buttons & 2) || this.attack) {
        if(!this.attack && !this.keys.has('Space')) return;
        dx+=event.movementX;
        dy+=event.movementY;
        if(Math.max(Math.abs(dx),Math.abs(dy))>=(chosen?34:13)) {
          this.combat.selectDirection(Math.abs(dx)>Math.abs(dy)?(dx>0?'right':'left'):(dy>0?'down':'up'));
          dx=dy=0;chosen=true;
        }
        return;
      }
      this.combat.turn(event.movementX * .005);
      this.view.pitch = Phaser.Math.Clamp(this.view.pitch + event.movementY * .004, .08, .95);
    },opts);
    window.addEventListener('wheel', event => {
      if(this.view.overhead || this.paused) return;
      this.view.zoom = Phaser.Math.Clamp(this.view.zoom + event.deltaY * .006,4,12);
    },opts);
    this.events.once('shutdown', () => {
      events.abort();
      this.view.dispose();
      this.scene.setVisible(true, 'hud');
    });
  }

  update(_time: number, delta: number) {
    if (this.finished || !this.view) return;
    const dt = Math.min(delta/1000,.066);
    const c = this.combat;
    if(this.ending) {
      c.ageFalls(dt);
      this.endDelay-=dt;
      if(this.endDelay<=0) return this.finish(this.ending);
      this.view.render(c,dt,false);
      return;
    }
    if (!this.paused) {
      const opened = c.siege?.open;
      const step=dt*(this.view.menu?.3:1);

      if(step>0) {
        c.turn((Number(this.keys.has('KeyE'))-Number(this.keys.has('KeyQ')))*2.3*step);
        c.step(step,this.keys,this.attack);
        this.view.footfalls.accept(c,this.view.duel.reduced||this.view.overhead);
        for(const e of c.effects) this.view.duel.accept(e);
        c.effects.length=0;
      }
      if (!opened && c.siege?.open) signal('breach');
      if(!c.hero.hp || c.victory) {
        this.ending=c.hero.hp?'胜利':'败退';
        this.endDelay=.95;
      }
    }
    this.view.render(c,this.paused ? 0 : dt,this.paused);
  }

  private finish(result: Result) {
    if (this.finished) return;
    this.finished = true;
    const c = this.combat;
    signal(result==='胜利'?'victory':'retreat');
    if (this.muster) {
      const real=this.registry.get('campaign') as CampaignState;
      real.report=c.sparring
        ? '校场切磋 · '+result+'\n格挡 '+c.blocks+' 次，其中精准格挡 '+c.parries+' 次，反击命中 '+c.counters+' 次。\n按 J 可再次切磋，按 C 可更换装备。'
        : (c.siege?'夺关演武':'千人演武')+' · '+result+'\n我军阵亡 '+c.fallen+' 人，敌军阵亡 '+c.slain+' 人。演武不计战役损失。';
    } else settle(c.state,c.enemy,result,survivors(c.allies),survivors(c.enemies));
    if(c.siege){
      const s=c.siege;
      const report=this.registry.get('campaign') as CampaignState;
      report.report+='\n'+(s.breached?s.breached.name+'已取 · 府旗 '+Math.floor(s.keep.progress*100)+'%':'城门未开');
    }
    this.scene.start('world');
  }
}
