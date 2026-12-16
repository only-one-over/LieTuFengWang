import { floorAt } from './fields';
import type { Combat } from './combat';
import type { Parts } from './models';
import { signal } from './signals';

const tint={earth:0xc6a575,grass:0xa4ad58,water:0x9cdbef,planks:0xc9955a,stone:0xbab6a3};

export class Footfalls {
  private pool=Array.from({length:96},()=>({age:1,x:0,y:0,z:0,vx:0,vz:0,power:0,color:0}));
  private cursor=0;
  private delay=0;
  accept(c:Combat,reduced:boolean) {
    for(const e of c.hooves) {
      if(!e.hero && (e.x-c.hero.x)**2+(e.z-c.hero.z)**2>110) continue;
      if(e.hero || this.delay<=0) {
        signal(e.surface,e.power,!e.hero);
        this.delay=.11;
      }
      if(reduced) continue;
      for(let i=0;i<(e.hero?5:2);i++) {
        const a=this.cursor*2.399;
        const p=this.pool[this.cursor++%this.pool.length];
        p.age=0;p.x=e.x;p.z=e.z;p.y=floorAt(c.field,e.x,e.z)+.05;
        p.vx=Math.sin(a)*.67;p.vz=Math.cos(a)*.67;
        p.power=e.power*(e.surface==='water'?1.6:.93);
        p.color=tint[e.surface];
      }
    }
  }
  draw(parts:Parts,dt:number,visible:boolean) {
    this.delay-=dt;
    for(const p of this.pool) {
      if(p.age>=.34) continue;
      p.age+=dt;
      if(!visible) continue;
      const t=p.age,r=Math.max(0,.34-t)*.29*p.power;
      parts.origin(p.x+p.vx*t,p.y+t*(p.power-2.5*t),p.z+p.vz*t);
      parts.part('box',p.color,0,0,0,r,r*.76,r,t*4);
    }
  }
}
