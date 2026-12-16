import { protections, type Armor } from '../rules/items';
import type { Fighter, Point } from './combat';
import { opposite } from './exchange';

export type Material=Armor|'iron'|'shield'|'steel';
type Damage='slash'|'pierce'|'blunt'|'ranged';
type Vector=Point & {y:number};
export interface ImpactResult {
  damage:number; absorbed:number; intensity:number; cost:number; loss:number;
  point:Vector; direction:Point; normal:Point; type:Damage;
  attack:Material|'wood'; surface:Material; penetrated:boolean; glance:boolean; bounce:boolean;
  blocked:boolean; parried:boolean; broken:boolean; down:boolean; body:boolean;
}
const penetration={sword:.14,heavy:.24,cavalry:.22,bow:.18};
const column={slash:0,pierce:1,blunt:2,ranged:3};
export function resolveImpact(u:Fighter,amount:number,source:Point,a:Fighter|undefined,
  tutor:boolean,body=false,contact?:Vector):ImpactResult {
  const m=u.motion, swing=a?.motion;
  const dx=source.x-u.x,dz=source.z-u.z,d=Math.hypot(dx,dz)||1;
  const nx=dx/d,nz=dz/d;
  const facing=nx*Math.sin(u.yaw)-nz*Math.cos(u.yaw);
  const relative=Math.max(0,(u.vx-(a?.vx??0))*nx+(u.vz-(a?.vz??0))*nz);
  const type:Damage=body?'blunt':!a?'ranged':swing?.dir==='down'?'pierce':swing?.dir==='up'?'blunt':'slash';
  const shield=u.heavy?'iron':u.kind==='infantry'&&!tutor?'shield':undefined;
  const match=!!swing && !body && opposite[swing.dir]===m.dir;
  const guarding=m.guarding && facing>(shield?.1:.36) && !!(shield || match);
  const parried=guarding && match && u.stamina>=3 && m.guardAge<=(u.kind==='hero'?.20:.13) && (u.kind==='hero'||!tutor);
  const armor=protections[u.armor];
  const surface:Material=guarding?shield??'steel':u.armor;
  const intensity=Math.min(2.45,(body?1.15:swing?.force??.73)*(1+Math.min(16,relative)*.037));
  const crush=guarding && !parried && !body && (swing?.charge??0)>=.85;
  const demand=!guarding?0:parried?3:crush?38:Math.round((match?13:body?22:18)*intensity);
  const shock=body?37:15;
  const loss=Math.min(u.posture,shock*intensity*(parried?.08:guarding&&!crush?shield?.45:.72:1)/armor.mass);
  const broken=!parried && (crush || demand>u.stamina || loss>=u.posture);
  const blocked=guarding && !broken;
  const glance=blocked && !!shield && !match && !!a && !body;
  const raw=amount*(blocked?glance?.3:0:guarding?.55:1);
  const pierce=body?0:penetration[swing?.profile??'bow']+(swing?.charge??0)*.16;
  const resist=armor.resist[column[type]]*(facing<-.2?.72:1)*(1-pierce)/Math.max(1,intensity*.83);
  const absorbed=Math.round(raw*resist);
  const bounce=!broken && !body && !!a && (parried || (blocked&&!glance) || (resist>.39 && intensity<1));
  const damage=Math.min(u.hp,Math.max(0,Math.round(raw)-absorbed));
  return {damage,absorbed,intensity,cost:Math.min(u.stamina,demand),loss,type,
    point:contact??{x:u.x+nx*u.radius,z:u.z+nz*u.radius,y:u.mounted?1.92:1.26},
    direction:{x:-nx,z:-nz},normal:{x:nx,z:nz},attack:body?'hide':a?'steel':'wood',surface,
    penetrated:damage>0 && pierce>=resist,blocked,glance,bounce,parried,broken,
    down:damage>=u.hp || (broken && intensity>1.52),body};
}
