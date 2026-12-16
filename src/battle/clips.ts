import catalog from '../generated/catalog.json';
import type { Direction, Motion } from './exchange';
import type { Fighter } from './combat';

export const clips=catalog.clips;
export type Clip=keyof typeof clips;
export function sample(key:Clip,phase:number) {
  const c=clips[key];
  return c.start+(c.loop?(phase-Math.floor(phase))*c.count:Math.min(1,Math.max(0,phase))*(c.count-1));
}
export function successor(key:Clip,f:number) {
  const c=clips[key], next=Math.floor(f)+1;
  return next<c.start+c.count?next:c.loop?c.start:next-1;
}
export function contactFrame(dir:Direction,p:number) {
  const [a,b]=clips[dir].contact;
  return sample(dir,a+(b-a)*p);
}
export function actionFrame(m:Motion,cycle:number) {
  const p=m.progress,dir=m.dir;
  if(m.knockdown) return sample('fall',Math.min(1,m.progress*2.7,(1-m.progress)*2.7));
  if(m.recoil>0 && m.stage==='idle') return sample('rebound',1-m.recoil/clips.rebound.duration);
  if(m.guarding) return sample(`guard_${dir}`,m.guardAge/clips[`guard_${dir}`].duration);
  const [a,b]=clips[dir].contact;
  switch(m.stage) {
    case 'idle': return cycle;
    case 'stagger': return sample(m.reaction,p);
    case 'windup': return sample(dir,a*p);
    case 'active': return contactFrame(dir,p);
    case 'recover': return sample(dir,b+(1-b)*p);
  }
}
export function bodyModel(u:Fighter) {
  if(u.kind==='hero'||u.mounted||u.heavy||u.kind==='runner'||u.kind==='vanguard')
    return u.mounted?'bodyRide':'bodyFoot';
  return 'infantry';
}
export function pathFor(u:Fighter) {return catalog.models[bodyModel(u)].lods[0].weaponSockets;}
