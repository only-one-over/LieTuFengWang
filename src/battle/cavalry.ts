import type { Fighter, Point } from './combat';
import { edge, waypoint, type Field, type Obstacle } from './fields';

export type Maneuver='加速'|'冲锋'|'穿越'|'回转'|'重整';
const limit=(v:number,n:number)=>Math.max(-n,Math.min(n,v));
const gap=(a:Point,b:Point)=>Math.hypot(a.x-b.x,a.z-b.z);

export class Mount {
  speed=0;
  energy=100;
  tired=false;
  phase:Maneuver='加速';
  private time=0;
  private end:Point={x:0,z:0};
  private line={x:0,z:0};
  private attacked=false;

  reset(stop=true) {
    this.phase='加速';
    this.time=0;
    this.attacked=false;
    if(stop) this.speed=0;
  }

  tick(dt:number) {
    this.energy=Math.max(0,Math.min(100,this.energy+dt*(Math.abs(this.speed)>10?-12:9)));
    this.tired=this.energy<(this.tired?38:5);
  }

  drive(u:Fighter,dx:number,dz:number,pace:number,dt:number) {
    const d=Math.hypot(dx,dz);
    const angle=Math.atan2(dx,-dz)-u.yaw;
    const delta=Math.atan2(Math.sin(angle),Math.cos(angle));
    const turn=3.8/(1+.18*this.speed);
    if(d>.24) u.yaw+=limit(delta,turn*dt);
    const desired=d<.28?0:Math.min(pace,this.tired?8:18,Math.sqrt(24*d))*Math.max(0,Math.cos(delta));
    this.speed+=limit(desired-this.speed,dt*(desired<this.speed?16:7));
    const step=this.speed*dt;
    u.x+=Math.sin(u.yaw)*step;
    u.z-=Math.cos(u.yaw)*step;
    u.moving=this.speed>.18;
    u.phase+=step*1.5;
  }

  run(u:Fighter,front:Fighter,pace:number,field:Field,blocks:Obstacle[],dt:number) {
    const t=u.target?.active?u.target:undefined;
    const goal=t??front;
    const d=gap(u,goal);
    if(u.motion.stage==='stagger' || (field==='bridge' && (Math.abs(u.z)<24 || u.z*goal.z<=0))) {
      this.reset(u.motion.stage==='stagger');
      return false;
    }
    this.time+=dt;
    if(this.phase==='重整') {
      u.brain.intent='重整';
      this.speed=0;
      if(this.time>.45 && !this.tired) this.reset();
      return true;
    }
    if(this.phase==='加速') {
      if(d<4 && this.speed<5) return false;
      const spread=t?0:limit(u.offset.x*.65,Math.min(20,d*.32));
      const aim=spread?{x:goal.x+spread,z:goal.z}:goal;
      const next=waypoint(field,blocks,u,aim);
      const dx=next.x-u.x,dz=next.z-u.z;
      const aligned=dx*Math.sin(u.yaw)-dz*Math.cos(u.yaw)>.92*Math.hypot(dx,dz);
      if(next===aim && aligned && d<12 && this.speed>6 && !this.tired) {
        this.line={x:(goal.x-u.x)/Math.max(.1,d),z:(goal.z-u.z)/Math.max(.1,d)};
        this.end={x:limit(goal.x+this.line.x*17,edge-3),z:limit(goal.z+this.line.z*17,edge-3)};
        this.phase='冲锋';
        this.time=0;
      } else {
        if(d<3 && (!aligned || this.tired)) { this.reset(); return false; }
        u.brain.intent='加速';
        this.drive(u,dx,dz,pace*1.65,dt);
        return true;
      }
    }
    if(this.phase==='冲锋' || this.phase==='穿越') {
      const next=waypoint(field,blocks,u,this.end);
      const left=(this.end.x-u.x)*this.line.x+(this.end.z-u.z)*this.line.z;
      if(left<16) this.phase='穿越';
      if(t && !this.attacked && u.motion.stage==='idle' && u.cooldown<=0 && u.stamina>=8 &&
          d<2.1+this.speed*.22 && (t.x-u.x)*this.line.x+(t.z-u.z)*this.line.z>0) {
        u.motion.prepare(u.brain.id%2?'left':'right',.16);
        u.cooldown=1;
        this.attacked=true;
      }
      if(left>2 && this.time<3.3 && next===this.end) {
        u.brain.intent=this.phase;
        this.drive(u,next.x-u.x,next.z-u.z,pace*1.75,dt);
        return true;
      }
      const side=u.brain.id%2?1:-1;
      this.end={x:limit(u.x-this.line.z*side*9,edge-4),z:limit(u.z+this.line.x*side*9,edge-4)};
      this.phase='回转';
      this.time=0;
    }
    const next=waypoint(field,blocks,u,this.end);
    u.brain.intent=this.phase;
    this.drive(u,next.x-u.x,next.z-u.z,pace*.88,dt);
    if(gap(u,this.end)<2 || this.time>2.5) {
      this.phase='重整';
      this.time=0;
    }
    return true;
  }
}
