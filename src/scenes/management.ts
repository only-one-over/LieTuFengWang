import type { TownView } from './townView';
import { CampaignState, CityData } from '../rules/gameState';
import { gearList, equipment, lootList, slots, spoils, useLoot } from '../rules/items';
import { advanceDay, dailyCost } from '../rules/campaign';
import { hold, load, specialty, wares } from '../rules/trade';
import { available, build, claim, estimate, granary, level, output, plans, sites, warehouse, plots, tenant, relocate, adjacent, foodDaily, incomeDaily, trainingGain,
  isLocal, designs, locals, storeFood, festival, placeLocal, removeLocal, neighborhood, neighbors } from '../rules/building';
import type { Structure } from '../rules/building';

function element<K extends keyof HTMLElementTagNameMap>(tag:K,text:string) {
  const node=document.createElement(tag);
  node.textContent=text;
  return node;
}

function action(label:string,run:()=>void,disabled=false) {
  const button=element('button',label);
  button.onclick=run;
  button.disabled=disabled;
  return button;
}

function heading(panel:HTMLDialogElement,title:string,close:()=>void) {
  const back=action('返回　Esc',close);
  back.className='back';
  panel.replaceChildren(back,element('h2',title));
}

export function inventoryPanel(panel:HTMLDialogElement,c:CampaignState,town:boolean,save:()=>void,close:()=>void,view?:Pick<TownView,'portrait'>) {
  const p=c.player;
  panel.className='dispatch services pack';
  let loot=false,ride=false,angle=Math.PI-.52;
  function draw(notice='') {
    const top=panel.querySelector('table')?panel.scrollTop:0;
    heading(panel,town?'西市 · 行囊与货栈':'行囊',close);
    panel.append(element('p','军资 '+p.gold+'　粮草 '+p.food+'　士气 '+p.morale+'　历练 '+c.training+'　载重 '+load(c)+' / '+hold(c)),
      action('主将装备',()=>{loot=false;draw();},!loot),action('战利品',()=>{loot=true;draw();},loot),
      element('aside',notice||(town?'可买入装备或出售闲置物品，价格以军资计。':'可随时换装或使用补给，进城后可买卖。')));
    const table=document.createElement('table');
    const row=(...texts:string[])=>{
      const tr=table.insertRow();
      for(const t of texts) tr.insertCell().textContent=t;
      return tr;
    };
    const commit=(message:string)=>{save();draw(message);};
    row(loot?'战利品':'装备','数量','效果','操作');
    if(loot) {
      for(const k of lootList) {
        const item=spoils[k], n=c.bag[k];
        const buttons=row(item.name,String(n),item.detail).insertCell();
        if(k==='ration'||k==='manual'||k==='herbs') buttons.append(action('使用',()=>commit(useLoot(c,k)),!n));
        if(town) buttons.append(action('售 '+item.price,()=>{
          c.bag[k]--;
          p.gold+=item.price;
          commit('已售出'+item.name+'，军资 +'+item.price);
        },!n));
      }
    } else for(const k of gearList) {
      const item=equipment[k], n=c.bag[k], wearing=c.worn[item.slot]===k;
      if(!town && !n) continue;
      const tr=row(slots[item.slot]+' · '+item.name,String(n),item.detail);
      if(wearing) tr.cells[0].className='local';
      const buttons=tr.insertCell();
      buttons.append(action(wearing?'已装备':'换装',()=>{
        ride=item.slot==='saddle';
        c.worn[item.slot]=k;
        commit('已装备'+item.name+(load(c)>hold(c)?'，货物超载，行军减速。':'。'));
      },wearing||!n));
      if(town && item.price) {
        const bid=Math.floor(item.price*.6);
        buttons.append(action('购 '+item.price,()=>{
          p.gold-=item.price;
          c.bag[k]++;
          commit('购入'+item.name+'，可点击换装。');
        },p.gold<item.price),action('售 '+bid,()=>{
          p.gold+=bid;
          c.bag[k]--;
          commit('已售出'+item.name+'，军资 +'+bid);
        },n<=Number(wearing)));
      }
    }
    if(view && !loot) {
      const display=element('div','');
      display.className='fitting';
      const figure=element('div','');
      figure.append(view.portrait(c.worn,ride,angle),
        action('转向',()=>{angle+=Math.PI/2;draw();}),
        action(ride?'步行':'骑乘',()=>{ride=!ride;draw();}));
      display.append(figure,table);
      panel.append(display);
    } else panel.append(table);
    if(!panel.open) panel.showModal();
    panel.scrollTop=top;
  }
  draw();
}

export function construction(root:HTMLElement,c:CampaignState,city:CityData,save:()=>void,
  view:TownView|undefined,enter:()=>void,leave:()=>void,focus?:{kind:Structure;id:number}) {
  const layer=element('section',''),area=element('div',''),rail=element('aside','');
  layer.className='planner';
  area.className='lots';
  rail.className='blueprint';
  root.classList.add('planning');
  root.append(layer);
  layer.append(area,rail);
  const previews=new Map<string,HTMLCanvasElement>();
  let selected:Structure=focus?.kind??city.project?.kind??sites.find(k=>!level(city,k))??'home';
  const location=()=>isLocal(selected)?undefined:city.plots?.[selected];
  const rankOf=(k:Structure)=>isLocal(k)?1:level(city,k);
  let id=focus?.id??location(),moving=false,zoom=1,confirmRemoval=false;
  function select(k:Structure) {
    selected=k;
    id=location();
    confirmRemoval=moving=false;
    draw();
  }
  const cells=plots.map((_,i)=>{
    const cell=action('',()=>{
      confirmRemoval=false;
      const owner=tenant(city,i);
      if(owner) { selected=owner; moving=false; }
      else if(!isLocal(selected) && level(city,selected) && !moving) return draw('请先选择迁建，或选择未建的建筑。');
      else if(city.project?.kind===selected) return draw('施工期间无法更换地块。');
      id=i;
      draw();
    });
    area.append(cell);
    return cell;
  });
  const project=()=>{
    const preview=id!==undefined && !tenant(city,id)?{id,k:selected,rank:rankOf(selected)||1}:undefined;
    view?.survey(cells,area.getBoundingClientRect(),zoom,preview);
  };
  if(!view) area.classList.add('flat');
  const events=new AbortController();
  window.addEventListener('resize',project,{signal:events.signal});
  area.onwheel=e=>{
    e.preventDefault();
    zoom=Math.min(1.12,Math.max(.75,zoom-e.deltaY*.001));
    project();
  };
  function close() {
    events.abort();
    root.classList.remove('planning');
    layer.remove();
  }
  function commit(message:string) {
    save();
    if(available(c,city)) draw(message);
  }
  function draw(message='') {
    const job=city.project,rank=rankOf(selected),plan=designs[selected],ward=neighborhood(city);
    const daily=foodDaily(city),net=daily-ward.families;
    const cost=dailyCost(c,false),p=c.player;
    const food=city.harvest??0,gold=city.revenue??0;
    const head=element('div','');
    head.className='census';
    head.append(element('b',city.name+'　营建司'),element('span','第 '+c.day+' 日　军资 '+p.gold+'　粮 '+p.food+'　木 '+c.bag.timber+'　入住 '+ward.families+'/'+ward.beds+' 户'),
      element('span',wares[specialty(city)].name+' 日产 '+output(city)+'　仓容 '+warehouse(city)+'　守军 '+city.garrison));
    layer.querySelector('.census')?.remove();
    layer.append(head);
    const foot=element('div','');
    foot.className='decree';
    foot.append(element('strong',job?plans[job.kind].name+' · 还需 '+job.remaining+' 日':'工匠待命'),
      action('驻留一天 · 饷 '+cost.gold+' 粮 '+cost.food,()=>{
        const warning=advanceDay(c,false);
        commit((job&&!city.project?plans[job.kind].name+'建成。':'已过一日。')+warning);
      }),action('取粮 '+food+'/'+granary(city),()=>commit(claim(c,city,'food')),!food),
      action('拨粮入城',()=>commit(storeFood(c,city)),!p.food||food===granary(city)),
      action('领钱 '+gold+'/300',()=>commit(claim(c,city,'gold')),!gold));
    layer.querySelector('.decree')?.remove();
    layer.append(foot);
    const choices=element('div','');
    choices.className='catalogue';
    const local=isLocal(selected);
    const tabs=element('div','');
    tabs.className='townTabs';
    tabs.append(action('城建 · 六坊',()=>select(city.project?.kind??'farm'),!local),
      action('民生 · 街巷',()=>select('home'),local));
    for(const k of (local?locals:sites)) {
      const n=isLocal(k)?Object.values(city.blocks??{}).filter(v=>v===k).length:level(city,k);
      const key=k+rankOf(k);
      const choice=action(designs[k].name+' · '+(isLocal(k)?n+'座':n?n+'级':'未建'),()=>select(k));
      if(view) {
        if(!previews.has(key)) previews.set(key,view.preview(k,isLocal(k)?1:Math.min(3,n+1)));
        choice.prepend(previews.get(key)!);
      }
      if(k===selected) choice.className='chosen';
      choices.append(choice);
    }
    const vacant=id!==undefined&&!tenant(city,id);
    const summary=element('div','');
    summary.className='ward';
    summary.append(element('span','日产粮 '+daily+'　用粮 '+ward.families+'　税收与商利 '+incomeDaily(city)),
      element('span','市摊开业 '+ward.open+' / '+ward.markets+' 座临宅　操练 +'+trainingGain(city)));
    if(net<0) summary.append(element('em','余粮可支撑 '+Math.floor(food/-net)+' 天，缺粮会迁出。'));
    rail.replaceChildren(tabs,choices,summary,element('h3',plan.name+(local?'　可重复建造':'　'+'◆'.repeat(rank)+'◇'.repeat(3-rank))),
      element('p',(local?'':'每级 · ')+plan.detail));
    if(isLocal(selected)) {
      const k=selected;
      if(id!==undefined && !vacant) {
        const lot=id;
        rail.append(element('small',message||'可在空地增建，拆除返还一半军资。'),
          action(confirmRemoval?'确认拆除 · 收回 '+Math.floor(plan.cost/2):'拆除此处',()=>{
            if(!confirmRemoval) {confirmRemoval=true;draw('再次点击确认，或选择其他地块取消。');return;}
            confirmRemoval=false;
            const result=removeLocal(c,city,lot);
            if(!tenant(city,lot)) id=undefined;
            commit(result);
          }));
      } else {
        rail.append(element('small',message||(vacant?'选中 '+(id!+1)+' 号地 · 即刻落成':'点击空地预览，民生建筑不占工期。')),
          action('落成 · '+plan.cost+' 军资',()=>{
            if(id===undefined) return;
            const result=placeLocal(c,city,k,id);
            id=undefined;
            commit(result);
          },!vacant||p.gold<plan.cost));
      }
    } else {
      const k=selected,q=estimate(c,city,k);
      const pair=({farm:'mill',mill:'farm',guild:'granary',granary:'guild',academy:'tower',tower:'academy'} as const)[k];
      const bonus=k==='farm'||pair==='farm'?'日产粮 +3':k==='guild'||pair==='guild'?'日收入 +5':'操练历练 +2';
      const site=city.plots?.[pair];
      const planned=vacant && site!==undefined && neighbors(id!,site);
      rail.append(element('small',(planned?'选址相邻 · ':adjacent(city,k,pair)?'已生效 · ':'相邻加成 · ')+plans[pair].name+'　'+bonus),
        element('small',message||(moving?'选择空地预览迁建':vacant?'已选 '+(id!+1)+' 号地块':rank?'已定位原址，可升级或迁建。':'选择图中的 ＋ 预览落位。')));
      if(moving) {
        rail.append(action('确认迁建 · 免费',()=>{
          if(id===undefined) return;
          moving=false;
          commit(relocate(city,k,id));
        },!vacant),action('取消迁建',()=>select(k)));
      } else {
        if(rank<3) rail.append(action((rank?'升级':'开工')+' · '+q.cost+' 军资 + '+q.timber+' 木 / '+q.days+' 日',()=>{
          if(id!==undefined) commit(build(c,city,k,id));
        },!!job||id===undefined||p.gold<q.cost));
        if(rank) rail.append(action('迁建',()=>{moving=true;id=undefined;draw();},job?.kind===k));
      }
    }
    if(local) {
      const lamps=element('section','');
      lamps.className='lamps';
      lamps.append(element('strong',city.festival?'上元灯市 · 余 '+city.festival+' 日':'上元灯市　灯帖 '+c.invitations),
        element('div',city.festival?'街巷挂灯，每日额外收入 20。':'交货得灯帖，入住 4 户且有市摊开业即可举办。'));
      if(!city.festival) lamps.append(action('用 1 灯帖 · 士气 +10，增收三日',()=>commit(festival(c,city)),!c.invitations||ward.families<4||!ward.open));
      rail.append(lamps);
    }
    rail.append(action('进入城内　Esc',enter),action('返回大地图',leave));
    cells.forEach((cell,i)=>{
      const k=tenant(city,i);
      cell.textContent=k?designs[k].name+(isLocal(k)?'':job?.kind===k?' · 建':' '+level(city,k)):i===id?'✓':'＋';
      cell.className=(i===id?'chosen ':id!==undefined&&neighbors(i,id)?'neighbor ':'')+(k?'occupied':'');
      cell.title='第 '+(i+1)+' 地块';
    });
    project();
  }
  draw();
  return close;
}
