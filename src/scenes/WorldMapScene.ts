import { manifest } from './manifest';
import { Relief } from './relief';
import { fieldNames, openFields } from '../battle/fields';
import { inventoryPanel } from './management';
import { equipment } from '../rules/items';
import { plans, output, neighborhood, foodDaily, incomeDaily } from '../rules/building';
import Phaser from 'phaser';
import { CampaignState, CityData, Lord, EnemyParty, FACTION_COLORS, getTotalTroops, kinds, roster, goods } from '../rules/gameState';
import { advanceDay, dailyCost, capacity, nearestParty, units } from '../rules/campaign';

import { officer } from '../rules/officers';
import { banners, cityArmy, hostile, news } from '../rules/world';
import { checkpoint } from '../save';

import { hold, load, market, specialty, wares } from '../rules/trade';
import { Point, travel, dayMs, distance, eta, move, moveLords, lordSpeed } from '../rules/travel';

import { CampaignView } from './campaignView';
const bound=(v:number,a:number,b:number)=>Math.min(b,Math.max(a,v));

export default class WorldMapScene extends Phaser.Scene {
  private campaign!: CampaignState;
  private map?:CampaignView;
  private pace!:Phaser.GameObjects.Text;
  private lastDraw=0;
  private inspect!:Phaser.GameObjects.Text;
  private names=true;
  private arrival?:{city:CityData;plan:boolean;market?:boolean};
  private target: Point | null = null;
  private leaders!: Phaser.GameObjects.Graphics;
  private route!: Phaser.GameObjects.Graphics;
  private panel = document.createElement('dialog');
  private bandits=new Map<EnemyParty,Phaser.GameObjects.Text>();
  private standards = new Map<Lord, Phaser.GameObjects.Text>();
  private labels = new Map<CityData, Phaser.GameObjects.Text>();

  constructor() {
    super('world');
    this.panel.className = 'dispatch';
  }

  create(): void {
    const c = this.campaign = this.registry.get('campaign') as CampaignState;
    c.mode = 'world';
    c.paused = false;
    this.target = null;
    this.arrival=undefined;
    this.labels.clear();
    this.standards.clear();
    this.bandits.clear();
    this.lastDraw=0;
    try {
      this.map=new CampaignView(c);
    } catch(error) {
      console.error(error);
      // Keep the campaign accessible on machines without a second WebGL context.
      this.add.image(640,360,'atlas').setDisplaySize(1280,720);
      this.add.text(24,54,'三维地图不可用 · 简图模式',{backgroundColor:'#271f16'});
    }
    this.route=this.add.graphics();
    this.leaders=this.add.graphics();
    for(const city of c.cities) this.labels.set(city,this.label(0,0,''));
    for(const e of c.enemies) this.bandits.set(e,this.label(0,0,e.name+' · '+getTotalTroops(e)).setColor('#ffbb84'));
    for(const lord of c.officers) this.standards.set(lord,this.label(0,0,''));
    this.inspect=this.label(640,647,'').setVisible(false);
    this.pace=this.label(1044,30,'');
    this.refresh();
    this.drawRoute();
    document.body.append(this.panel);
    this.panel.oncancel=()=>{c.paused=false;};
    const events=new AbortController();
    const opts={signal:events.signal};
    const canvas=this.game.canvas;
    const change=()=>{this.inspect.setVisible(false);this.refresh(false);this.drawRoute();this.map?.render(0);};
    canvas.addEventListener('contextmenu',e=>e.preventDefault(),opts);
    canvas.addEventListener('wheel',e=>{
      if(c.paused || !this.map) return;
      e.preventDefault();
      const box=canvas.getBoundingClientRect();
      this.map.magnify((e.clientX-box.left)*1280/box.width,(e.clientY-box.top)*720/box.height,
        this.map.zoom*Math.exp(-e.deltaY*.0015));
      change();
    },{...opts,passive:false});
    canvas.addEventListener('mousemove',e=>{
      if(c.paused || !this.map || !(e.buttons&2)) return;
      const box=canvas.getBoundingClientRect();
      this.map.pan(e.movementX*1280/box.width,e.movementY*720/box.height);
      change();
    },opts);
    this.input.keyboard?.on('keydown-L',()=>{
      if(!c.paused) {this.names=!this.names;change();}
    });
    this.input.keyboard?.on('keydown-HOME',()=>{
      if(!c.paused) {this.map?.magnify(640,360,1);change();}
    });
    this.events.once('shutdown',()=>{
      events.abort();
      this.map?.dispose();
      this.map=undefined;
      this.panel.close();
      this.panel.remove();
    });
    canvas.addEventListener('mouseleave',()=>this.inspect.setVisible(false),opts);
    this.input.on('pointermove',(p:Phaser.Input.Pointer)=>{
      this.inspect.setVisible(false);
      if(c.paused || this.target || !this.names) return;
      const city=c.cities.find(t=>this.over(p,t,39,43) || this.onLabel(p,this.labels.get(t)!));
      if(!city) return;
      const k=specialty(city), m=market(city,k);
      const action=hostile(c,city)?'敌城 · 攻城':'点击进城';
      this.inspect.setText(city.name+'　守军 '+city.garrison+'　'+wares[k].name+' 买 '+m.price+' / 卖 '+m.bid+
        '　库存 '+m.stock+'　日产 '+output(city)+(city.project?'　'+plans[city.project.kind].name+' 剩 '+city.project.remaining+' 日':'')+'　约 '+eta(c,city).toFixed(1)+' 秒　'+action).setVisible(true);
    });
    this.input.on('pointerdown',(p:Phaser.Input.Pointer)=>{
      if(c.paused || p.button!==0) return;
      const point=this.map?.unproject(p)??{x:p.x,y:p.y};
      const hit=(label:Phaser.GameObjects.Text)=>this.onLabel(p,label);
      for(const [lord,flag] of this.standards) if(hit(flag)) return this.visit(lord);
      for(const [city,label] of this.labels) if(hit(label)) return this.quick(city);
      for(const [e,label] of this.bandits) if(hit(label)) return this.march(e);
      const on=(t:Point,r:number,height:number)=>this.over(p,t,r,height);
      const town=c.cities.find(city=>on(city,39,43));
      if(town) return this.quick(town);
      const lord=c.officers.find(u=>!u.recovery && on(u,16,33));
      if(lord) return this.visit(lord);
      this.march(c.enemies.find(e=>on(e,19,34))??{
        x:Phaser.Math.Clamp(point.x,20,1260),y:Phaser.Math.Clamp(point.y,78,650),
      });
    });
    this.input.keyboard?.on('keydown-F',()=>{if(!c.paused) this.orders();});
    this.input.keyboard?.on('keydown-K',()=>{if(!c.paused) this.pack();});
    this.input.keyboard?.on('keydown-R',()=>{if(!c.paused) this.logistics();});
    this.input.keyboard?.on('keydown-I',()=>{if(!c.paused) this.prices();});
    this.input.keyboard?.on('keydown-SPACE',()=>{if(!c.paused) this.march(null);});
    this.input.keyboard?.on('keydown-B', () => {
      if (!c.paused) this.march(nearestParty(c, c.player));
    });
    this.input.keyboard?.on('keydown-C', () => {
      if (!c.paused) this.profile();
    });
    this.input.keyboard?.on('keydown-T',()=>{if(!c.paused) this.council();});
    this.input.keyboard?.on('keydown-J',()=>{if(!c.paused) this.spar();});
    this.input.keyboard?.on('keydown-G',()=>{if(!c.paused) this.training();});
    this.input.keyboard?.on('keydown-M', () => {
      if (!c.paused) this.muster();
    });
    this.input.keyboard?.on('keydown-Q', () => {
      if (!c.paused) this.journal();
    });
    const forward=c.cities.find(t=>t.id===this.registry.get('orderRoute'));
    this.registry.set('orderRoute','');
    if(forward && !c.report) this.toMarket(forward);
    if (c.report) {
      const report = c.report;
      c.report = '';
      this.modal('前线战报', report);
      if (!c.enemies.length) this.restartButton();

    }
  }

  private label(x: number, y: number, title: string) {
    return this.add.text(x, y, title, {
      fontFamily: 'Microsoft YaHei, sans-serif', fontSize: '15px',
      color: '#f5e4bb', backgroundColor: '#1e251fea', padding: { x: 8, y: 4 },
    }).setOrigin(0.5);
  }

  private onLabel(p:Point,label:Phaser.GameObjects.Text) {
    return label.visible && label.getBounds().contains(p.x,p.y);
  }

  private over(p:Point,t:Point,r:number,height:number) {
    const xy=this.screen(t), scale=this.map?.zoom??1;
    return Math.abs(xy.x-p.x)<r*scale && p.y>xy.y-height*scale && p.y<xy.y+r*.66*scale;
  }

  private screen(point:Point) { return this.map?.project(point)??point; }

  private refresh(save=true) {
    const c=this.campaign, z=this.map?.zoom??1;
    const spots:Point[]=[];
    this.leaders.clear();
    const visible=(p:Point)=>p.x>-28 && p.x<1308 && p.y>20 && p.y<724;
    const towns=c.cities.map(t=>this.screen(t));
    const player=this.screen(c.player);
    for(const [city,label] of this.labels) {
      const p=this.screen(city);
      label.setVisible(this.names && visible(p));
      if(!label.visible) continue;
      const y=p.y+31*z;
      const at={x:bound(p.x,64,1216),y:y>655?p.y-54*z:y};
      label.setPosition(at.x,at.y).setText((city.id===c.shipment?.dest?'◆ 交货　':'')+banners[city.faction]+'  '+city.name+' · '+city.garrison)
        .setColor(({wei:'#b8dcff',shu:'#aeebaf',wu:'#ffbd99',bandit:'#efca84'})[city.faction]);
      spots.push(at);
    }
    const nameplate=(p:Point,label:Phaser.GameObjects.Text,color:number)=>{
      label.setVisible(false);
      if(!this.names || !visible(p)) return;
      const candidates:Point[]=[];
      for(const dx of [0,68,-68,123,-123]) {
        for(const dy of [21,-39*z,53,-73*z,85]) candidates.push({x:p.x+dx,y:p.y+dy});
      }
      const at=candidates.sort((a,b)=>distance(a,p)-distance(b,p)).find(t=>
        t.x>68 && t.x<1212 && t.y>62 && t.y<657 &&
        !(Math.abs(t.x-player.x)<82 && Math.abs(t.y-player.y+14*z)<46*z) &&
        !towns.some(q=>Math.abs(t.x-q.x)<60+36*z && t.y>q.y-53*z && t.y<q.y+29*z) &&
        !spots.some(q=>Math.abs(t.x-q.x)<122 && Math.abs(t.y-q.y)<28));
      if(!at) return;
      spots.push(at);
      if(distance(at,p)>27*z) this.leaders.lineStyle(1.25,color,.8).lineBetween(p.x,p.y,at.x,at.y);
      label.setPosition(at.x,at.y).setVisible(true);
    };
    for(const [e,label] of this.bandits) nameplate(this.screen(e),label,0xff9a52);
    for(const [lord,label] of this.standards) {
      if(lord.recovery) {label.setVisible(false);continue;}
      label.setText(banners[lord.faction]+' · '+lord.name+' '+getTotalTroops(lord))
        .setColor(({wei:'#9dcaff',shu:'#99efb1',wu:'#ff9e79',bandit:'#efca84'})[lord.faction]);
      nameplate(this.screen(lord),label,FACTION_COLORS[lord.faction]);
    }
    if(!this.map) {
      this.leaders.fillStyle(0xffd269).fillCircle(player.x,player.y,11);
      for(const [city] of this.labels) this.leaders.fillStyle(FACTION_COLORS[city.faction]).fillCircle(city.x,city.y,15);
      for(const e of c.enemies) this.leaders.fillStyle(0xad3b2e).fillCircle(e.x,e.y,10);
    }
    if(!save) return;
    this.registry.set('saved',checkpoint(c));
    this.registry.set('hud-dirty',Date.now());
  }

  private march(point:Point|null) {
    this.inspect.setVisible(false);
    if(point!==this.arrival?.city) this.arrival=undefined;
    this.target=point;
    this.route.clear();
    this.lastDraw=0;
    if(!point) this.refresh();
    this.drawRoute();
  }

  private drawRoute() {
    const c=this.campaign, p=c.player, t=this.target;
    const {speed,land}=travel(c);
    this.route.clear();
    let text=land+'　'+speed.toFixed(0)+' 里/秒';
    if(t) {
      const d=distance(p,t);
      const end=this.screen(t),zoom=this.map?.zoom??1;
      this.route.lineStyle(2,0xffdf95,.95).strokeCircle(end.x,end.y,23*zoom);
      for(let k=24;k<d-10;k+=12/zoom) {
        const q=this.screen({x:p.x+(t.x-p.x)*k/d,y:p.y+(t.y-p.y)*k/d});
        this.route.fillStyle(0x663416).fillCircle(q.x,q.y,3.3);
        this.route.fillStyle(0xffdf88).fillCircle(q.x,q.y,2.1);
      }
      text+='　余 '+Math.ceil(d)+' 里　约 '+eta(c,t).toFixed(1)+' 秒';
    }
    this.pace.setText(text);
  }

  update(time:number,delta:number) {
    const c=this.campaign;
    if(c.paused) return;
    if(!this.target) {
      this.map?.render(Math.min(delta/1000,.1));
      return;
    }
    const p=c.player;
    const following=c.officers.find(o=>o===this.target);
    if(following?.recovery) return this.march(null);
    const d=distance(p,this.target);
    const {speed}=travel(c);
    const ms=Math.min(delta,100,d/speed*1000);
    const arrived=d<=speed*Math.min(delta,100)/1000;
    if(d>0) {
      move(p,this.target,ms*speed/1000);
      this.map?.follow();
      moveLords(c,ms);
      c.elapsed+=ms;
      if(c.elapsed>=dayMs) {
        c.elapsed-=dayMs;
        advanceDay(c);
        this.refresh();
        if(following?.recovery) return this.march(null);
      }
      if(time-this.lastDraw>=80) {
        this.refresh(false);
        this.drawRoute();
        this.lastDraw=time;
      }
    }
    this.map?.render(Math.min(delta/1000,.1));
    const enemy=c.enemies.find(e=>distance(p,e)<30);
    if(enemy) this.encounter(enemy);
    else if(following && distance(p,following)<12) this.visit(following);
    else if(arrived && !following) {
      const intent=this.arrival;
      this.march(null);
      const city=c.cities.find(city=>distance(p,city)<32);
      if(city) {
        if(intent?.city===city) this.city(city,intent.plan,intent.market);
        else this.quick(city);
      }
    }
  }

  private toMarket(city:CityData) {
    this.panel.close();
    this.campaign.paused=false;
    if(distance(this.campaign.player,city)<32) return this.city(city,false,true);
    this.arrival={city,plan:false,market:true};
    this.march(city);
  }

  private orders() {
    this.march(null);
    const c=this.campaign;
    c.paused=true;
    manifest(this.panel,c,undefined,()=>this.refresh(),()=>{
      this.panel.close();
      c.paused=false;
    },t=>this.toMarket(t));
  }

  private logistics() {
    const c=this.campaign;
    const f=travel(c), cost=dailyCost(c);
    const factor=(v:number)=>((v-1)*100>=0?'+':'')+((v-1)*100).toFixed(0)+'%';
    this.modal('行军 · '+f.speed.toFixed(1)+' 里/秒',
      '基础 112 里/秒，依次乘以下列修正。\n'+f.land+' '+factor(f.road)+'　兵种 '+factor(f.cavalry)+'　编制 '+factor(f.size)+
      '\n士气 '+factor(f.morale)+'　负重 '+factor(f.cargo)+'　粮草 '+factor(f.supply)+(c.worn.token==='seal'?'　行商印 +10%':'')+
      '\n载重 '+load(c)+' / '+hold(c)+'　每日军资 '+cost.gold+'　耗粮 '+cost.food+
      '\n沿官道行军更快。缺粮、重载、队伍扩大会减速。');
    this.button('查看各城行情',()=>this.prices());
  }

  private prices() {
    const c=this.campaign;
    this.modal('行商簿 · 第 '+c.day+' 日',
      '载重 '+load(c)+' / '+hold(c)+'　累计买卖盈亏 '+c.profit+'\n'+
      goods.map(k=>wares[k].name+' '+c.cargo[k]).join('　')+
      '\n买价 / 卖价，青色为特产。点城名出发，抵达时价格可能变化。');
    const table=document.createElement('table');
    table.className='prices';
    const header=table.insertRow();
    for(const title of ['目的地',...goods.map(k=>wares[k].name),'预计']) header.insertCell().textContent=title;
    for(const city of [...c.cities].sort((a,b)=>distance(c.player,a)-distance(c.player,b))) {
      const row=table.insertRow(),go=document.createElement('button');
      go.textContent=city.name+(hostile(c,city)?' · 敌':'');
      go.onclick=()=>{this.panel.close();c.paused=false;this.march(city);};
      row.insertCell().append(go);
      for(const k of goods) {
        const m=market(city,k),cell=row.insertCell();
        cell.textContent=m.price+' / '+m.bid;
        if(k===specialty(city)) cell.className='local';
      }
      row.insertCell().textContent=eta(c,city).toFixed(1)+' 秒';
    }
    this.panel.append(table);
  }

  private modal(title: string, message: string, close = '返回地图') {
    this.map?.render(0);
    this.march(null);
    this.campaign.paused = true;
    const heading = document.createElement('h2');
    heading.textContent = title;
    const body = document.createElement('p');
    body.textContent = message;
    this.panel.className='dispatch';
    this.panel.replaceChildren(heading, body);
    this.button(close, () => {
      this.panel.close();
      this.campaign.paused = false;
    });
    if (!this.panel.open) this.panel.showModal();
  }

  private button(label: string, action: () => void) {
    const button = document.createElement('button');
    button.textContent = label;
    button.onclick = action;
    this.panel.append(button);
  }

  private pack() {
    this.march(null);
    this.campaign.paused=true;
    inventoryPanel(this.panel,this.campaign,false,()=>{this.refresh();this.drawRoute();},()=>{
      this.panel.close();
      this.campaign.paused=false;
    },this.map);
  }

  private profile() {
    const c = this.campaign;
    const p = c.player;
    const o = officer(p.name);
    this.modal(o.name + ' · ' + o.army, o.bio + '\n' + equipment[c.worn.armor].name+' · '+equipment[c.worn.armor].detail + '\n' + o.trait + '  /  ' + o.bonus +
      '\n士气 ' + p.morale + '　历练 ' + c.training + '　平匪 ' + c.victories + ' 胜\n' +
      kinds.map(k => units[k].name + ' ' + p.troops[k]).join('　'));
    const face = document.createElement('i');
    face.className = 'portrait';
    face.style.setProperty('--face', o.portrait + '%');
    this.panel.prepend(face);
    this.button('行囊换装 K',()=>this.pack());
    this.button('查看平匪令', () => this.journal());
  }

  private briefing() {
    const map=document.createElement('div');
    map.className='siege-map';
    map.setAttribute('aria-label','南侧我军，西营或东营择一占领，中门升起后夺取北侧府旗');
    map.innerHTML=`<svg viewBox="0 0 450 180" aria-hidden="true">
      <defs>
        <pattern id="bricks" width="20" height="16" patternUnits="userSpaceOnUse">
          <path d="M0 16V5H12V16" fill="#80765e"/>
        </pattern>
      </defs>
      <path d="M0 62H184V78H0M266 62H450V78H266" fill="url(#bricks)"/>
      <path d="M0 78H184M266 78H450" stroke="#b6a578" stroke-width="2"/>
      <path d="M178 79V53H272V79M172 53L194 44H256L278 53" fill="#6d3225" stroke="#c7a064"/>
      <path d="M205 150L95 113L163 90L225 82L287 90L355 113L245 150M225 44V33" stroke="#ead19b" fill="none" stroke-dasharray="5 5"/>
      <g font-size="14" font-weight="bold" text-anchor="middle">
        <g fill="#ffd591"><text x="225" y="27">②　夺取府旗</text><text x="225" y="70">中　门</text></g>
        <g fill="#ffe6bc"><text x="95" y="109">西营</text><text x="355" y="109">东营</text><text x="225" y="118">①　任选一营</text></g>
        <text x="225" y="165" fill="#83e2cf">我军</text>
      </g>
      <g stroke="#e5ac67" fill="#aa432e"><circle cx="95" cy="118" r="5"/><circle cx="355" cy="118" r="5"/></g>
    </svg>`;
    this.panel.querySelector('h2')?.after(map);
  }

  private spar() {
    this.modal('校场切磋 · 四向格挡',
      '步战一对一，不计入战役损失。教头依次从左、右、上、下出手。\n右键或空格格挡，默认辅助选向。G 切换手动，中键锁定。\n金色提示时起防可精准格挡，成功后直接点左键反击。\n轻点左键出手，连点交替挥击。按住划动可选向，松开出手。');
    this.button('与教头切磋',()=>{
      this.panel.close();
      this.scene.start('battle',{muster:true,formation:'line',enemy:{
        id:'spar',name:'校场教头',x:0,y:0,troops:roster(1),
      }});
    });
  }

  private training() {
    this.modal('夺关演武 · 虎牢关','率 32 名士兵对阵 28 名守军。演武不影响战役。\n先取西营或东营，城门升起后夺取府旗。\n圈内人数占优才能推进，主将计三人。R 切换目标，1 进军。');
    this.briefing();
    this.button('入关演武',()=>{
      this.panel.close();
      this.scene.start('battle',{muster:true,formation:'wedge',enemy:{
        id:'training',cityId:'training',name:'虎牢守军',x:0,y:0,
        troops:roster(12,4,6,{guard:3,cataphract:1,sharpshooter:2}),
      }});
    });
  }

  private muster() {
    this.modal('千人演武','两军各五百人，含我方主将。独立演武不会扣除战役兵员和军资。\nTab 选队，F1 军令，F2 变阵，V 俯瞰拖阵，F 上下马。');
    for(const field of openFields) this.button(fieldNames[field],()=>{
      this.panel.close();
      this.scene.start('battle',{muster:true,field,formation:'line',enemy:{
        id:'drill',name:'赤旗军',x:0,y:0,troops:roster(220,75,100,{guard:25,runner:10,cataphract:15,sharpshooter:10,tiger:10,scout:10,vanguard:10,sentinel:5,ranger:10}),
      }});
    });
  }

  private journal() {
    const c = this.campaign;
    const cost = dailyCost(c);
    this.modal('平匪令 · ' + c.victories + '/3',
      c.player.name + ' · 平定三路匪患。点击城池招兵、备粮或接取悬赏。\n轻骑行军额外耗粮，缺粮欠饷会降低士气和战力。\n行军每日消耗 ' +
      cost.gold + ' 军资、' + cost.food + ' 粮草。\n当前委托 · ' + (c.contract?.name ?? '无'));
    this.button('商旅货契 F',()=>this.orders());
    for (const e of c.enemies) {
      this.button('前往 ' + e.name + ' · ' + getTotalTroops(e) + ' 人', () => {
        this.panel.close();
        c.paused = false;
        this.march(e);
      });
    }
    if (!c.enemies.length) this.restartButton();
  }

  private restartButton() {
    this.button('重新起兵', () => {
      this.scene.stop('hud');
      this.scene.start('boot');
    });
  }

  private council() {
    const c=this.campaign;
    const tally=(['wei','shu','wu'] as const).map(f=>banners[f]+' '+c.cities.filter(t=>t.faction===f).length+' 城');
    this.modal('天下 · '+(c.pledge?banners[c.pledge]+'军':'独立'),
      tally.join('　')+'\n声望 '+c.renown+'　统兵上限 '+capacity(c)+'　载重 '+load(c)+'/'+hold(c)+'\n'+c.news.slice(0,4).join('\n'));
    for(const o of c.officers) {
      if(!o.recovery) this.button(banners[o.faction]+' · '+o.name+' '+getTotalTroops(o),()=>this.visit(o));
    }
    this.button('驻留一日',()=>{advanceDay(c,false);this.council();});
    this.button('各城行情',()=>this.prices());
    this.button('校场切磋',()=>this.spar());
    this.button('夺关演武',()=>this.training());
    this.button('千人演武',()=>this.muster());
    if(c.pledge) this.button('辞官归野',()=>{
      c.pledge=null;
      news(c,'主将率部归野，停止领饷');
      this.council();
    });
  }

  private visit(o: Lord) {
    const c=this.campaign;
    const goal=c.cities.find(city=>city.id===o.destination);
    this.modal(banners[o.faction]+' · '+o.name,
      '领兵 '+getTotalTroops(o)+' 人　行速 '+lordSpeed(c,o).toFixed(1)+' 里/秒　目标 '+(goal?.name??'休整')+'\n'+
      (c.pledge?'同袍可补充部队，敌对将领可邀战。':'可入城投军，参与诸侯之间的争夺。'));
    this.button('天下军情',()=>this.council());
    if(distance(c.player,o)>16) {
      this.button('追随行军',()=>{this.panel.close();c.paused=false;this.march(o);});
    } else if(c.pledge && c.pledge!==o.faction) {
      this.button('出阵',()=>this.encounter(o));
    } else if(c.pledge===o.faction && o.troops.infantry>=5 &&
      getTotalTroops(c.player)+5<=capacity(c) && c.player.gold>=80) {
      this.button('调拨步卒五人 · 80',()=>{
        o.troops.infantry-=5;
        c.player.gold-=80;
        c.player.troops.infantry+=5;
        this.visit(o);
      });
    }
  }

  private quick(city:CityData) {
    const c=this.campaign, enemy=hostile(c,city), near=distance(c.player,city)<32;
    const job=city.project, ward=neighborhood(city);
    this.modal(city.name+' · '+banners[city.faction]+'军',
      '守军 '+city.garrison+'　'+wares[specialty(city)].name+' 日产 '+output(city)+(city.festival?'　灯市 '+city.festival+' 日':'')+'　六坊 '+Object.keys(city.buildings??{}).length+' / 6'+
      '\n住户 '+ward.families+' / '+ward.beds+'　每日余粮 '+(foodDaily(city)-ward.families)+'　日收入 '+incomeDaily(city)+
      '\n存粮 '+(city.harvest??0)+'　军资 '+(city.revenue??0)+
      '\n'+(job?plans[job.kind].name+'施工中，剩 '+job.remaining+' 日':'工匠待命')+
      '\n'+(near?'已在城下':'预计 '+eta(c,city).toFixed(1)+' 秒抵达，途中可能遇敌'));
    const go=(plan:boolean)=>{
      this.panel.close();
      c.paused=false;
      if(near) return this.city(city,plan);
      this.arrival={city,plan};
      this.march(city);
    };
    this.button(enemy?'前往城关':near?'进入城内':'前往并入城',()=>go(false));
    if(!enemy) this.button(near?'城市营建':'前往并营建',()=>go(true));
    if(!enemy) this.button(c.shipment?.dest===city.id?'前往交货':'商旅会馆',()=>this.toMarket(city));
    this.button('查看行情',()=>this.prices());
  }

  private city(city: CityData,plan=false,market=false) {
    const c = this.campaign;
    this.refresh();
    if(hostile(c,city)){
      this.modal(city.name+' · '+banners[city.faction]+'军据守','守军 '+city.garrison+' 人。夺下任一外营开门，再控制内城府旗即可占领。');
      this.button('攻取城池',()=>this.encounter(cityArmy(city)));
      this.button('天下军情',()=>this.council());
      return;
    }
    this.scene.start('town',{city,plan,market});
  }

  private encounter(enemy: EnemyParty) {
    const p = this.campaign.player;
    const field=enemy.cityId?'siege':new Relief(this.campaign).encounter(p,enemy);
    const angle = Math.atan2(p.y - enemy.y, p.x - enemy.x);
    p.x = enemy.x + 40 * Math.cos(angle);
    p.y = enemy.y + 40 * Math.sin(angle);
    this.map?.render(0);
    this.modal(fieldNames[field]+' · '+enemy.name,
      (field==='bridge'?'河水阻断两岸，须经木桥通行。\n':'')+
      kinds.filter(k=>enemy.troops[k]).map(k => units[k].name + ' ' + enemy.troops[k]).join('   ') +
      '\n我方 ' + getTotalTroops(p) + ' 人及骑乘主将。撤军保留战损，败退另损两成军资。' +
      (enemy.cityId ? '\n先占任一外营，再夺府旗。主将计三人，圈内人数占优推进。\n按 R 换营，按 1 进军，按 2 跟随。' :
        '\nWASD 移动，Q/E 转向，中键锁定，左键挥击，右键格挡。\n选择阵型进入第三人称战场。'), '避战');
    if(enemy.cityId) this.briefing();
    for (const [label, formation] of [['横阵 · 坚守', 'line'], ['锋矢 · 冲锋', 'wedge'], ['方阵 · 跟随', 'box']]) {
      this.button(label, () => {
        this.panel.close();
        this.scene.start('battle', { enemy, formation, field });
      });
    }
  }
}
