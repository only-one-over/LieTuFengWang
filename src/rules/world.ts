import { develop } from './building';
import { CampaignState, CityData, EnemyParty, FactionId, getTotalTroops, Lord, Roster, roster } from './gameState';

import { replenish } from './trade';

export const banners={wei:'魏',shu:'蜀',wu:'吴',bandit:'寇'};
const dist=(a:{x:number;y:number},b:{x:number;y:number})=>Math.hypot(a.x-b.x,a.y-b.y);
export function news(c:CampaignState, message:string) {
  c.news.unshift('第'+c.day+'日　'+message);
  c.news.length=Math.min(8,c.news.length);
}

export function militia(n:number):Roster {
  const cavalry=Math.floor(n/6),archer=Math.floor(n/3);
  const grade=Math.floor(n/22);
  return roster(n-archer-cavalry-3*grade,cavalry-grade,archer-grade,
    {guard:grade,sentinel:grade,runner:grade,cataphract:grade,sharpshooter:grade});
}

export function hostile(c:CampaignState,city:CityData) {
  return !!c.pledge && c.pledge!==city.faction;
}

export function cityArmy(city:CityData):EnemyParty {
  return {id:'siege-'+city.id,cityId:city.id,name:city.name+'守军',x:city.x,y:city.y,troops:militia(city.garrison)};
}

export function retreatCity(c:CampaignState) {
  const friendly=c.cities.filter(city=>!hostile(c,city));
  return (friendly.length?friendly:c.cities).reduce((a,b)=>dist(a,c.player)<dist(b,c.player)?a:b);
}

function beaten(c:CampaignState,lord:Lord) {
  lord.recovery=4;
  lord.troops=militia(0);
  lord.destination='';
  news(c,lord.name+'败走，回营整编');
}

export function capture(c:CampaignState,city:CityData,faction:FactionId) {
  city.faction=faction;
  city.garrison=32;
  news(c,banners[faction]+'军占领'+city.name);
  if(c.cities.every(t=>t.faction===faction)) news(c,banners[faction]+'军一统十二城！');
}

export function resolveFront(c:CampaignState,army:EnemyParty,win:boolean) {
  const city=c.cities.find(t=>t.id===army.cityId);
  if(city) {
    if(win && c.pledge) capture(c,city,c.pledge);
    else city.garrison=Math.max(1,getTotalTroops(army));
  }
  const lord=c.officers.find(o=>o.id===army.lordId);
  if(lord && win) beaten(c,lord);
}

export function simulate(c:CampaignState) {
  for (const city of c.cities) {
    const completed=develop(city);
    if(completed) news(c,completed);
    replenish(city);
    if(city.faction===c.pledge) c.player.gold+=10;
  }
  for(const lord of c.officers) {
    const homes=c.cities.filter(t=>t.faction===lord.faction).sort((a,b)=>dist(a,lord)-dist(b,lord));
    if(lord.recovery>0) {
      if(!homes.length || --lord.recovery>0) continue;
      lord.x=homes[0].x+38;
      lord.y=homes[0].y;
      lord.troops=militia(58);
    }
    const n=getTotalTroops(lord);
    const front=c.cities.filter(t=>t.faction!==lord.faction);
    const score=(t:CityData)=>dist(t,lord)+t.garrison*1.8;
    const previous=front.find(t=>t.id===lord.destination);
    const target=(n<45?homes[0]:previous)??front.sort((a,b)=>score(a)-score(b))[0]??homes[0];
    if(!target) continue;
    lord.destination=target.id;
    const opponent=c.officers.find(o=>!o.recovery&&o.faction!==lord.faction&&dist(lord,o)<34);
    if(opponent) {
      const m=getTotalTroops(opponent);
      const winner=n>=m?lord:opponent;
      winner.troops=militia(Math.max(10,Math.max(n,m)-Math.floor(.6*Math.min(n,m))));
      beaten(c,winner===lord?opponent:lord);
      continue;
    }
    if(dist(lord,target)>1) continue;
    if(target.faction===lord.faction) {
      const gain=Math.max(0,Math.min(24,100-n,target.garrison-25));
      lord.troops=militia(n+gain);
      target.garrison-=gain;
    } else if(n>target.garrison) {
      lord.troops=militia(Math.max(12,n-Math.floor(target.garrison*.6)-18));
      capture(c,target,lord.faction);
    } else {
      target.garrison=Math.max(1,target.garrison-Math.floor(n*.8));
      beaten(c,lord);
    }
  }
  if(c.pledge && !c.cities.some(t=>t.faction===c.pledge)) {
    c.pledge=null;
    news(c,'故主失去全部城池，部曲恢复独立。');
  }
}
