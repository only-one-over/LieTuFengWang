import type { Fighter, Point } from './combat';

export const edge=160;
export const fieldNames={
  plain:'长风原',bridge:'渡河木桥',grove:'松林古道',ridge:'苍山隘口',village:'田庄村落',siege:'城关',court:'校场',
};
export type Field=keyof typeof fieldNames;
export const openFields=['plain','bridge','grove','ridge','village'] as const;
export const bank=10, lane=8;
export const elevation=(x:number,z:number)=>
  .65*Math.sin(x*.085)*Math.cos(z*.07)+.35*Math.sin(z*.115+x*.04);
export function ground(field:Field,x:number,z:number) {
  const base=elevation(x,z);
  if(field==='bridge') {
    const d=Math.abs(z)-bank;
    return d<0?-Math.min(2.4,-d*1.2):base*Math.min(1,d/8);
  }
  if(field==='ridge') return base+Math.max(0,Math.abs(x)-12)**1.15*.07*(.87+.25*Math.sin(z*.104))+
    1.9*Math.cos(z*.061)*Math.cos(x*.042);
  if(field==='grove') return base+1.15*Math.sin(x*.1)*Math.cos(z*.063);
  if(field==='village') return base*.32;
  return base;
}

export function floorAt(field:Field,x:number,z:number) {
  if(field==='bridge' && Math.abs(z)<=bank && Math.abs(x)<=lane) return .08;
  return ground(field,x,z);
}

export type Obstacle=Point & {kind:'pine'|'rock'|'house';radius:number;size:number};
export function landmarks(field:Field) {
  const list:Obstacle[]=[];
  for(const s of [-1,1]) {
    for(let i=-3;i<=3;i++) {
      const x=s*(105+17*Math.cos(i*3)),z=i*41;
      if(field==='village') list.push({kind:'house',x,z,radius:4.1,size:1.08});
      if(field==='ridge'||field==='plain') list.push({kind:'rock',x,z,radius:2.6,size:3.4});
      if(field==='grove') for(let j=0;j<3;j++)
        list.push({kind:'pine',x:x+s*j*12,z:z+6*Math.sin(j+i),radius:1.05,size:1.8});
    }
    if(field==='village') {
      for(const z of [-56,-24,0,24,56]) for(const x of [Math.abs(z)===24?39:23,63])
        list.push({kind:'house',x:x*s,z,radius:4.1,size:1.08});
    }
    if(field==='ridge') for(let i=-4;i<=4;i++)
      list.push({kind:'rock',x:(36-18*Math.cos(i*1.5))*s,z:i*17,radius:3.4,size:4.5});
    if(field==='grove') for(let i=-4;i<=4;i++) for(let j=0;j<3;j++) {
      const x=19+j*21+5*Math.cos(i*4+j);
      if(x<34 && i!==0 && Math.abs(i)<4) continue;
      list.push({kind:'pine',x:x*s,z:i*17+4*Math.sin(j*4+i),radius:1.05,size:1.65+.45*Math.cos(j-i)});
    }
  }
  return list;
}

// Project to the closest edge of the river or the bridge rails after crowd separation.
export function constrain(field:Field,blocks:Obstacle[],p:Point,r:number) {
  if(field==='bridge') {
    const dx=Math.abs(p.x)-(lane-r), dz=bank+r-Math.abs(p.z);
    if(dx>0 && dz>0) {
      if(dx<dz) p.x=Math.sign(p.x)*(lane-r);
      else p.z=(p.z<0?-1:1)*(bank+r);
    }
  }
  for(const b of blocks) {
    const dx=p.x-b.x, dz=p.z-b.z, limit=b.radius+r;
    if(dx*dx+dz*dz>=limit*limit) continue;
    const d=Math.hypot(dx,dz);
    p.x=b.x+(d?dx/d:1)*limit;
    p.z=b.z+(d?dz/d:0)*limit;
  }
}

export function waypoint(field:Field,blocks:Obstacle[],u:Fighter,goal:Point):Point {
  if(field==='bridge') {
    const side=u.z<0?-1:1, x=Math.max(-5.7,Math.min(5.7,u.offset.x*.51));
    const approach=bank+u.radius+.1;
    if(Math.abs(u.z)>=approach && side*goal.z>=approach) return goal;
    if(Math.abs(u.x)>lane-u.radius-.2 && Math.abs(u.z)>=bank)
      return {x,z:side*(bank+2)};
    if(Math.abs(goal.x)>lane-u.radius-.2 && Math.abs(goal.z)>=bank)
      return {x,z:Math.sign(goal.z)*(bank+2)};
    return goal;
  }
  if(!blocks.length) return goal;
  const dx=goal.x-u.x,dz=goal.z-u.z, d=Math.hypot(dx,dz);
  if(d<.3) return goal;
  let nearest=Math.min(11,d), result=goal;
  for(const b of blocks) {
    const x=b.x-u.x,z=b.z-u.z;
    const forward=(dx*x+dz*z)/d, side=(dx*z-dz*x)/d;
    const gap=b.radius+u.radius+.38;
    if(forward<=0 || forward>nearest || Math.abs(side)>gap) continue;
    nearest=forward;
    const detour=(side>0?-1:1)*(gap+.75);
    result={x:b.x-dz/d*detour,z:b.z+dx/d*detour};
  }
  return result;
}
