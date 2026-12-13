import type { CampaignState, CityData } from './gameState';

export const plans={
  farm:{name:'水田',cost:85,days:1,detail:'每日积存 6 份粮草，可在此领取'},
  mill:{name:'水车工坊',cost:125,days:2,detail:'特产日产 +3，补货目标 +5'},
  granary:{name:'常平仓',cost:105,days:1,detail:'市场货仓每类 +20，粮仓上限 +40'},
  guild:{name:'商会',cost:155,days:2,detail:'每日积存 10 军资，可在此领取'},
  academy:{name:'讲武堂',cost:140,days:2,detail:'在本城操练每次额外获得 3 历练'},
  tower:{name:'望楼',cost:110,days:2,detail:'每日守军补充 +2，守军上限 +15'},
} as const;
export type Building=keyof typeof plans;
export const sites=Object.keys(plans) as Building[];
export function level(city:CityData,k:Building) { return city.buildings?.[k]??0; }
export const warehouse=(city:CityData)=>90+20*level(city,'granary');
export const granary=(city:CityData)=>40+40*level(city,'granary');
export function adjacent(city:CityData,a:Building,b:Building) {
  const one=plots[city.plots?.[a]??-1],two=plots[city.plots?.[b]??-1];
  return !!(one && two && level(city,a) && level(city,b) &&
    Math.abs(one.x-two.x)+Math.abs(one.z-two.z)===6);
}
export const localPlans={
  home:{name:'民居',cost:46,detail:'容纳 4 户，每户每日用粮 1，缴税 2。每天最多迁入 2 户。'},
  grove:{name:'果园',cost:38,detail:'每日产粮 3，紧靠水车工坊时额外产粮 2。'},
  stall:{name:'市摊',cost:55,detail:'紧靠民居时可开市。每 2 户支持一座市摊，每日收入 6。'},
} as const;
export type Local=keyof typeof localPlans;
export const locals=Object.keys(localPlans) as Local[];
export type Structure=Building|Local;
export const designs={...plans,...localPlans};
export const isLocal=(k:Structure):k is Local=>Object.hasOwn(localPlans,k);
export const neighbors=(a:number,b:number)=>Math.abs(plots[a].x-plots[b].x)+Math.abs(plots[a].z-plots[b].z)===6;

export function neighborhood(city:CityData) {
  let beds=0,fruit=0,markets=0;
  for(let i=0;i<plots.length;i++) {
    const k=city.blocks?.[i];
    if(k==='home') beds+=4;
    if(k==='grove') {
      const mill=city.plots?.mill;
      fruit+=mill!==undefined && level(city,'mill') && neighbors(i,mill)?5:3;
    }
    if(k==='stall' && plots.some((_,j)=>city.blocks?.[j]==='home' && neighbors(i,j))) markets++;
  }
  const families=city.families??0;
  const open=Math.min(markets,Math.floor(families/2));
  return {beds,families,fruit,markets,open,tax:families*2+open*6};
}

export const foodDaily=(city:CityData)=>neighborhood(city).fruit+6*level(city,'farm')+(adjacent(city,'farm','mill')?3:0);
export const incomeDaily=(city:CityData)=>(city.festival?20:0)+neighborhood(city).tax+10*level(city,'guild')+(adjacent(city,'guild','granary')?5:0);
export const output=(city:CityData)=>4+3*level(city,'mill');
export const trainingGain=(city:CityData)=>6+3*level(city,'academy')+(adjacent(city,'academy','tower')?2:0);
export const available=(c:CampaignState,city:CityData)=>!c.pledge || c.pledge===city.faction;

export function estimate(c:CampaignState,city:CityData,k:Building) {
  const rank=level(city,k)+1;
  const timber=Math.min(c.bag.timber,rank*2);
  return {rank,timber,cost:plans[k].cost*rank-timber*20,days:plans[k].days+rank-1};
}

export const plots=Array.from({length:24},(_,i)=>({x:(i%6-2.5)*6,z:-35+Math.floor(i/6)*6}));
export const tenant=(city:CityData,id:number)=>city.blocks?.[id]??sites.find(k=>city.plots?.[k]===id);
export function placeLocal(c:CampaignState,city:CityData,k:Local,id:number) {
  if(!available(c,city)||!plots[id]||tenant(city,id)) return '请选择本城空地。';
  const plan=localPlans[k];
  if(c.player.gold<plan.cost) return '军资不足。';
  c.player.gold-=plan.cost;
  (city.blocks??={})[id]=k;
  return plan.name+'已落成，可继续选择其他地块。';
}
export function removeLocal(c:CampaignState,city:CityData,id:number) {
  const k=city.blocks?.[id];
  if(!k || !city.blocks || !available(c,city)) return '无法拆除。';
  const {beds,families}=neighborhood(city);
  if(k==='home' && beds-4<families) return '仍有住户，请先在其他位置增建民居。';
  delete city.blocks[id];
  const refund=Math.floor(localPlans[k].cost/2);
  c.player.gold+=refund;
  return '拆除'+localPlans[k].name+'，收回 '+refund+' 军资。';
}
export function relocate(city:CityData,k:Building,id:number) {
  if(!level(city,k)||city.project?.kind===k||tenant(city,id)||!plots[id]) return '该地块不可迁入。';
  (city.plots??={})[k]=id;
  return plans[k].name+'已迁入新址。';
}

export function build(c:CampaignState,city:CityData,k:Building,id:number) {
  const q=estimate(c,city,k);
  if(!available(c,city)) return '此城已关闭。';
  if(city.project) return '本城工匠正在施工。';
  if(q.rank>3) return '建筑已达最高等级。';
  if(c.player.gold<q.cost) return '军资不足。';
  if(!plots[id] || (tenant(city,id) && tenant(city,id)!==k)) return '请选择空地。';
  if(level(city,k) && city.plots?.[k]!==id) return '请在原址升级。';
  (city.plots??={})[k]=id;
  c.player.gold-=q.cost;
  c.bag.timber-=q.timber;
  city.project={kind:k,days:q.days,remaining:q.days};
  return plans[k].name+'开工，消耗军资 '+q.cost+'、营木 '+q.timber+'。';
}

export function develop(city:CityData) {
  const job=city.project;
  let completed='';
  if(job && --job.remaining<=0) {
    const rank=level(city,job.kind)+1;
    (city.buildings??={})[job.kind]=rank;
    completed=city.name+' · '+plans[job.kind].name+'建成，达到 '+rank+' 级';
    delete city.project;
  }
  const watch=level(city,'tower');
  city.garrison=Math.min(150+watch*15,city.garrison+2+2*watch);
  const {beds,families}=neighborhood(city);
  const supply=(city.harvest??0)+foodDaily(city);
  city.families=Math.min(beds,families+2,supply);
  city.harvest=Math.min(granary(city),supply-city.families);
  if(city.families<families) completed+=(completed?'。':'')+city.name+'缺粮，迁出 '+(families-city.families)+' 户';
  city.revenue=Math.min(300,(city.revenue??0)+incomeDaily(city));
  if(city.festival) city.festival--;
  return completed;
}

export function claim(c:CampaignState,city:CityData,resource:'gold'|'food') {
  if(!available(c,city)) return '此城已关闭。';
  if(resource==='gold') {
    const gold=city.revenue??0;
    c.player.gold+=gold;
    city.revenue=0;
    return '领取军资 '+gold+'。';
  }
  const reserve=Math.max(0,(city.families??0)-foodDaily(city));
  const food=Math.max(0,(city.harvest??0)-reserve);
  c.player.food+=food;
  city.harvest=(city.harvest??0)-food;
  return '取粮 '+food+'，为现有住户留足明日口粮。';
}

export function storeFood(c:CampaignState,city:CityData) {
  if(!available(c,city)) return '此城已关闭。';
  const count=Math.min(10,c.player.food,granary(city)-(city.harvest??0));
  if(count<=0) return '军中无余粮或本城已满仓。';
  c.player.food-=count;
  city.harvest=(city.harvest??0)+count;
  return '已拨 '+count+' 份粮草入城。';
}

export function festival(c:CampaignState,city:CityData) {
  const ward=neighborhood(city);
  if(!available(c,city)||city.festival||!c.invitations||ward.families<4||!ward.open) return '尚未达到开市条件。';
  c.invitations--;
  city.festival=3;
  c.player.morale=Math.min(100,c.player.morale+10);
  return '华灯初上，入城赏灯。三日内每日收入增加 20 军资。';
}

export function restoreTown(city:CityData,old:CityData) {
  for(const k of sites) {
    const n=old.buildings?.[k]??0;
    if(Number.isInteger(n) && n>0 && n<=3) (city.buildings??={})[k]=n;
  }
  const job=old.project;
  if(job && sites.includes(job.kind) && level(city,job.kind)<3 && Number.isInteger(job.days) &&
     Number.isInteger(job.remaining) && job.remaining>0 && job.remaining<=job.days) city.project=job;
  for(const k of sites) {
    if(!level(city,k) && city.project?.kind!==k) continue;
    const id=old.plots?.[k];
    (city.plots??={})[k]=id!==undefined && plots[id] && !tenant(city,id)?id:
      plots.findIndex((_,i)=>!tenant(city,i));
  }
  const amount=(v:number|undefined,max:number)=>Number.isSafeInteger(v)?Math.max(0,Math.min(max,v!)):0;
  for(let i=0;i<plots.length;i++) {
    const k=old.blocks?.[i];
    if(k && locals.includes(k) && !tenant(city,i)) (city.blocks??={})[i]=k;
  }
  city.festival=amount(old.festival,3);
  city.nextOrder=amount(old.nextOrder,Number.MAX_SAFE_INTEGER);
  city.families=amount(old.families,neighborhood(city).beds);
  city.harvest=amount(old.harvest,granary(city));
  city.revenue=amount(old.revenue,300);
}
