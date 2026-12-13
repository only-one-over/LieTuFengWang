import { CampaignState, getTotalTroops, Roster } from './gameState';
import { hold, load } from './trade';

export const dayMs=2500;
export const roads=[[0,6],[0,7],[0,3],[6,1],[1,4],[1,9],[4,9],[9,8],[8,3],[8,10],[10,2],[2,5],[5,11],[11,3],[3,7],[8,2],[3,2]];
export type Point={x:number;y:number};
export const distance=(a:Point,b:Point)=>Math.hypot(a.x-b.x,a.y-b.y);

export function move(p:Point,to:Point,step:number) {
  const d=distance(p,to);
  if(d<=step) {p.x=to.x;p.y=to.y;return;}
  p.x+=(to.x-p.x)*step/d;
  p.y+=(to.y-p.y)*step/d;
}

function terrain(c:CampaignState,p:Point):[string,number] {
  for(const [i,j] of roads) {
    const a=c.cities[i],b=c.cities[j],x=b.x-a.x,y=b.y-a.y;
    const t=Math.max(0,Math.min(1,((p.x-a.x)*x+(p.y-a.y)*y)/(x*x+y*y)));
    if(Math.hypot(p.x-a.x-x*t,p.y-a.y-y*t)<11) return ['官道',1.24];
  }
  if(p.x<460 || (p.y<175 && p.x<620)) return ['山地',.75];
  if(p.y>470) return ['丘陵',.86];
  return ['平野',1];
}

function composition(t: Roster) {
  const n=Math.max(1,getTotalTroops({troops:t}));
  const cavalry=1+(t.cavalry*.56+t.scout*.75+(t.cataphract+t.tiger)*.29+(t.runner+t.vanguard)*.14-(t.guard+t.sentinel)*.12)/n;
  return {cavalry,size:1/(1+Math.sqrt(n)*.032)};
}

export function travel(c:CampaignState,p:Point=c.player) {
  const [land,road]=terrain(c,p);
  const {cavalry,size}=composition(c.player.troops);
  const cargo=Math.max(.5,1-.32*load(c)/hold(c));
  const morale=.72+.0035*c.player.morale;
  const supply=c.player.food>0?1:.72;
  const speed=112*cavalry*size*morale*cargo*supply*road*(c.worn.token==='seal'?1.1:1);
  return {speed,land,road,cavalry,size,morale,cargo,supply};
}

// Integrate along the selected line. Changes to supplies or moving destinations update the estimate.
export function eta(c:CampaignState,to:Point) {
  const p={x:c.player.x,y:c.player.y};
  const d=distance(p,to);
  let seconds=0;
  for(let i=0;i<d;i+=8) {
    const length=Math.min(d-i,8);
    seconds+=length/travel(c,p).speed;
    move(p,to,length);
  }
  return seconds;
}

export function lordSpeed(c:CampaignState,lord:Point & {troops:Roster}) {
  const {cavalry,size}=composition(lord.troops);
  return 21*cavalry*size*terrain(c,lord)[1];
}

export function moveLords(c:CampaignState,ms:number) {
  for(const lord of c.officers) {
    if(lord.recovery) continue;
    const to=c.cities.find(city=>city.id===lord.destination);
    if(to) move(lord,to,lordSpeed(c,lord)*ms/1000);
  }
}
