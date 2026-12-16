import { manifest } from './manifest';
import { construction, inventoryPanel } from './management';
import { plots, tenant, designs, trainingGain, warehouse } from '../rules/building';
import Phaser from 'phaser';
import { CampaignState, CityData, branches, getTotalTroops, goods, kinds } from '../rules/gameState';
import { bounty, capacity, dailyCost, nearestParty, paths, promote, recruit, supply, train, units } from '../rules/campaign';
import { banners, hostile, news } from '../rules/world';
import { hold, load, market, quote, specialty, trade, wares } from '../rules/trade';
import { travel } from '../rules/travel';
import { checkpoint } from '../save';
import { Fighter, distance, clamp } from '../battle/combat';
import { stops, Stop, TownView } from './townView';

function button(text:string,action:()=>void) {
  const b=document.createElement('button');
  b.textContent=text;
  b.onclick=action;
  return b;
}

export default class TownScene extends Phaser.Scene {
  private c!:CampaignState;
  private city!:CityData;
  private root=document.createElement('section');
  private status=document.createElement('small');
  private hint=document.createElement('span');
  private panel=document.createElement('dialog');
  private view?:TownView;
  private hero!:Fighter;
  private keys=new Set<string>();
  private labels:HTMLButtonElement[]=[];
  private destination?:Stop;
  private current=0;
  private bulk=false;
  private endPlan?:()=>void;

  constructor() { super('town'); }

  create({city,plan,market}:{city:CityData;plan?:boolean;market?:boolean}) {
    this.c=this.registry.get('campaign') as CampaignState;
    this.city=city;
    this.c.paused=true;
    this.scene.setVisible(false,'hud');
    this.hero=new Fighter('hero',true,0,-12,120,{x:0,z:0});
    this.hero.onHorse=false;
    this.hero.heavy=this.c.worn.armor==='scale';
    this.keys.clear();
    this.destination=undefined;
    this.bulk=false;
    const root=this.root;
    root.className='town';
    root.replaceChildren();
    this.panel.className='dispatch services';
    this.labels=stops.map((s,i)=>{
      const b=button(s.name+' · '+s.service,()=>this.walk(i));
      b.className='sign';
      return b;
    });
    const bar=document.createElement('header');
    const title=document.createElement('b');
    title.textContent=banners[city.faction]+'　/　'+city.name;
    bar.append(title,this.status,button('会馆 F',()=>this.orders()),button('营建 B',()=>this.manage(true)),button('行囊 K',()=>this.manage(false)),button('出城　Esc',()=>this.leave()));
    const nav=document.createElement('nav');
    for(const [i,site] of stops.entries()) nav.append(button((i+1)+'　'+site.name,()=>this.walk(i)));
    nav.append(this.hint);
    root.append(...this.labels,bar,nav,this.panel);
    document.body.append(root);
    try {
      this.view=new TownView(root,city,this.c.player.name);
    } catch(error) {
      console.error(error);
      this.hint.textContent='三维画面不可用，可直接选择地点';
      for(const b of this.labels) b.hidden=true;
    }
    this.save();
    if(plan) this.manage(true);
    else if(market || this.c.shipment?.dest===city.id) this.orders();
    const events=new AbortController(), options={signal:events.signal};
    window.addEventListener('keydown',e=>{
      if(this.panel.open || e.repeat) return;
      if(this.endPlan) {
        if(e.code==='Escape'||e.code==='KeyB') this.enter();
        return;
      }
      if(e.code==='KeyF') return this.orders();
      if(e.code==='KeyB'||e.code==='KeyK') return this.manage(e.code==='KeyB');
      if(e.code==='Escape') return this.leave();
      if(/^Digit[1-4]$/.test(e.code)) return this.walk(Number(e.key)-1);
      if(e.code==='Space') {
        e.preventDefault();
        const near=stops.findIndex(s=>distance(this.hero,s)<1.9);
        if(near>=0) this.open(near);
        else if(this.nearLot()) this.manage(true);
        return;
      }
      if(['KeyW','KeyS','KeyA','KeyD'].includes(e.code)) {
        this.keys.add(e.code);
        this.destination=undefined;
      }
    },options);
    window.addEventListener('keyup',e=>this.keys.delete(e.code),options);
    window.addEventListener('blur',()=>this.keys.clear(),options);
    this.events.once('shutdown',()=>{
      this.endPlan?.();
      this.endPlan=undefined;
      events.abort();
      this.panel.close();
      this.view?.dispose();
      this.view=undefined;
      root.remove();
      this.scene.setVisible(true,'hud');
    });
  }

  private save() {
    const c=this.c;
    this.hero.heavy=c.worn.armor==='scale';
    this.view?.refreshCity(this.city);
    const saved=checkpoint(c);
    this.registry.set('saved',saved);
    this.status.textContent='第 '+c.day+' 日　军资 '+c.player.gold+'　粮草 '+c.player.food+
      '　士气 '+c.player.morale+'　兵力 '+getTotalTroops(c.player)+(this.city.festival?'　灯市 '+this.city.festival+' 日':'　特产 '+wares[specialty(this.city)].name)+(saved?'':'　未存档');
  }

  private nearLot() {
    let best=4.1, id=-1;
    plots.forEach((p,i)=>{
      const d=distance(p,this.hero);
      if(d<best && tenant(this.city,i)) {best=d;id=i;}
    });
    const kind=tenant(this.city,id);
    return kind?{kind,id}:undefined;
  }

  private enter() {
    this.endPlan?.();
    this.endPlan=undefined;
    this.hero.x=0;
    this.hero.z=-12;
    this.hero.yaw=0;
  }

  private leave() {
    this.c.paused=false;
    this.save();
    this.scene.start('world');
  }

  private walk(i:number) {
    this.keys.clear();
    if(!this.view) return this.open(i);
    if(this.hero.z<-13) {
      this.hero.x=0;
      this.hero.z=-12;
    }
    this.destination=stops[i];
  }

  update(_time:number,delta:number) {
    if(!this.view || this.endPlan) return;
    const h=this.hero,t=this.destination;
    const dt=Math.min(.07,delta/1000);
    let dx=Number(this.keys.has('KeyD'))-Number(this.keys.has('KeyA'));
    let dz=Number(this.keys.has('KeyS'))-Number(this.keys.has('KeyW'));
    if(t) {dx=t.x-h.x; dz=t.z-h.z;}
    const d=Math.hypot(dx,dz);
    h.moving=false;
    if(!this.panel.open && d>0) {
      const step=t?Math.min(d,dt*9):dt*6;
      h.yaw=Math.atan2(dx,-dz);
      const free=(x:number,z:number)=>!plots.some((p,i)=>tenant(this.city,i)&&Math.abs(x-p.x)<2.32&&Math.abs(z-p.z)<2.1);
      const x=clamp(h.x+dx*step/d,h.z<=-13?18:5.25);
      const z=Math.max(-38,Math.min(10,h.z+dz*step/d));
      if(free(x,h.z)) h.x=x;
      if((z<=-13||Math.abs(h.x)<=5.25)&&free(h.x,z)) h.z=z;
      h.moving=true;
      h.phase+=step*2.5;
    }
    if(t && distance(h,t)<.35) this.open(stops.indexOf(t));
    const near=stops.find(s=>distance(h,s)<1.9);
    const site=this.nearLot();
    this.hint.textContent=site?'空格查看'+designs[site.kind].name:t?'前往'+t.name+'　WASD 取消':near?'空格进入'+near.name:'WASD 行走　点击招牌或按数字前往';
    if(!this.panel.open || t) this.view.render(h,dt,this.labels,this.c.worn);
  }

  private orders() {
    this.keys.clear();
    this.destination=undefined;
    this.hero.moving=false;
    manifest(this.panel,this.c,this.city,()=>this.save(),()=>this.panel.close(),target=>{
      this.registry.set('orderRoute',target.id);
      this.leave();
    });
  }

  private manage(cityPlan:boolean) {
    this.keys.clear();
    this.destination=undefined;
    const c=this.c,city=this.city;
    const save=()=>{
      if(hostile(c,city)) {
        c.report=city.name+'易主，队伍已撤出城。';
        return this.leave();
      }
      this.save();
    };
    const close=()=>this.panel.close();
    if(cityPlan) {
      this.panel.close();
      this.endPlan=construction(this.root,c,city,save,this.view,()=>this.enter(),()=>this.leave(),this.nearLot());
    } else inventoryPanel(this.panel,c,true,save,close,this.view);
  }

  private open(i:number,notice='') {
    this.panel.className='dispatch services';
    this.current=i;
    this.destination=undefined;
    this.keys.clear();
    this.hero.moving=false;
    const c=this.c, p=c.player, city=this.city;
    if(hostile(c,city)) {
      c.report=city.name+'易主，队伍已撤出城。'+notice;
      return this.leave();
    }
    this.save();
    const h=document.createElement('h2'),summary=document.createElement('p');
    h.textContent=city.name+'　·　'+stops[i].name;
    summary.textContent='第 '+c.day+' 日　军资 '+p.gold+'　粮草 '+p.food+'　士气 '+p.morale+
      '　部众 '+getTotalTroops(p)+' / '+capacity(c);
    const feedback=document.createElement('aside');
    feedback.textContent=notice || ['价格随库存变化，批量按逐件成交总价结算。','全军共享历练，可通过实战或训练获得。','休整会推进战役一天，另计当日粮饷。','独立时可投军。投军后只能进入友方城池。'][i];
    const scroll=this.panel.open?this.panel.scrollTop:0;
    this.panel.replaceChildren(h,summary,feedback);
    if(i===0) this.marketplace();
    if(i===1) this.barracks();
    if(i===2) {
      const cost=dailyCost(c,false);
      this.note('客舍今日粮饷　军资 '+cost.gold+'　粮草 '+cost.food+'\n休整可恢复士气。粮饷不足时士气仍会下降。');
      this.action('购粮 20 · 30',()=>supply(c,false));
      this.action('休整一日 · 15',()=>supply(c,true));
    }
    if(i===3) {
      this.panel.append(button('城市营建 B',()=>this.manage(true)));
      this.note('守军 '+city.garrison+'　声望 '+c.renown+'　'+(c.pledge?banners[c.pledge]+'军':'独立')+
        '\n投军后编制增加 40，每座本方城池每日发饷 10。\n悬赏目标　'+(c.contract?.name??'未领取'));
      if(!c.pledge) this.action('投效'+banners[city.faction]+'军',()=>{
        c.pledge=city.faction;
        news(c,'投效'+banners[city.faction]+'军，受命收复十二城。');
        return '已投军。地图按 T 查看天下军情。';
      });
      const enemy=nearestParty(c,city);
      if(!c.contract && enemy) this.action('悬赏 '+enemy.name+' · 奖 '+bounty,()=>{
        c.contract=enemy;
        return '已领命，出城按 Q 查看目标。';
      });
    }
    const back=button('返回街市　Esc',()=>this.panel.close());
    back.className='back';
    this.panel.append(back);
    if(!this.panel.open) this.panel.showModal();
    this.panel.scrollTop=scroll;
  }

  private note(text:string) {
    const p=document.createElement('p');
    p.textContent=text;
    this.panel.append(p);
  }

  private action(label:string,run:()=>string,parent:HTMLElement=this.panel) {
    const b=button(label,()=>this.open(this.current,run()));
    parent.append(b);
    return b;
  }

  private table(columns:string[]) {
    const table=document.createElement('table');
    const row=table.insertRow();
    for(const col of columns) row.insertCell().textContent=col;
    this.panel.append(table);
    return table;
  }

  private marketplace() {
    const c=this.c,city=this.city;
    this.panel.append(button('商旅货契 F',()=>this.orders()),button('装备与战利品 K',()=>this.manage(false)));
    this.note('载重 '+load(c)+' / '+hold(c)+'　行速 '+travel(c).speed.toFixed(1)+' 里/秒　交易盈亏 '+c.profit+
      '\n每两名骑兵增加一点载重。行情按今日可进入的城池估算。');
    this.panel.append(button(this.bulk?'批量模式 · 切换单件':'单件模式 · 切换批量',()=>{
      this.bulk=!this.bulk;
      this.open(0);
    }));
    const table=this.table(['货物 / 重','库存','持有 / 均价','买入','卖出','外城卖价']);
    for(const k of goods) {
      const row=table.insertRow();
      const title=row.insertCell();
      title.textContent=wares[k].name+' / '+wares[k].weight;
      if(k===specialty(city)) title.className='local';
      row.insertCell().textContent=String(market(city,k).stock);
      row.insertCell().textContent=c.cargo[k]+' / '+(c.cargo[k]?(c.basis[k]/c.cargo[k]).toFixed(1):'—');
      for(const buy of [true,false]) {
        const count=this.bulk?5:1;
        const q=quote(c,city,k,buy,count);
        const m=market(city,k);
        const text=(buy?'买':'卖')+(q.quantity||1)+' · '+(q.total||(buy?m.price:m.bid));
        const b=this.action(text,()=>trade(c,city,k,buy,count),row.insertCell());
        b.disabled=!q.quantity;
      }
      const best=c.cities.filter(t=>t!==city&&!hostile(c,t)&&market(t,k).stock<warehouse(t))
        .sort((a,b)=>market(b,k).bid-market(a,k).bid)[0];
      row.insertCell().textContent=best?best.name+' '+market(best,k).bid:'—';
    }
  }

  private barracks() {
    const c=this.c, city=this.city;
    const cost=dailyCost(c,false);
    this.note('历练 '+c.training+'　守军 '+city.garrison+'（留守 60）　驻留日饷 '+cost.gold+'　日粮 '+cost.food+
      '\n'+kinds.map(k=>units[k].name+' '+c.player.troops[k]).join('　'));
    for(const k of branches) this.action('募'+units[k].name+' · '+units[k].cost,()=>recruit(c,city,k));
    this.action('募十名步卒',()=>{
      let n=0;
      while(n<10) {
        const before=c.player.troops.infantry;
        const result=recruit(c,city,'infantry');
        if(before===c.player.troops.infantry) return '新募 '+n+' 人。'+result;
        n++;
      }
      return '新募步卒十人。';
    });
    this.action('操练一日 · 30 另计粮饷 · 历练 +'+trainingGain(city),()=>train(c,city));
    const table=this.table(['晋升路线','现有','特长','日饷','历练','费用']);
    for(const path of paths) {
      const row=table.insertRow(),u=units[path.to];
      row.insertCell().textContent=units[path.from].name+' → '+u.name;
      row.insertCell().textContent=String(c.player.troops[path.from]);
      row.insertCell().textContent=path.trait;
      row.insertCell().textContent=String(u.wage);
      row.insertCell().textContent=String(path.points);
      const promoteButton=this.action('晋升 · '+u.cost,()=>promote(c,path),row.insertCell());
      promoteButton.disabled=!c.player.troops[path.from] || c.training<path.points || c.player.gold<u.cost;
    }
  }
}
