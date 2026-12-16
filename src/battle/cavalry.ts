import { HorsePose } from './gaits';
import type { Fighter, Point } from './combat';
import { edge, waypoint, type Field, type Obstacle } from './fields';

export type Maneuver='加速'|'冲锋'|'穿越'|'回转'|'重整';
const limit=(v:number,n:number)=>Math.max(-n,Math.min(n,v));
const gap=(a:Point,b:Point)=>Math.hypot(a.x-b.x,a.z-b.z);

export const horseTuning={accel:6.8,brake:14,top:17,turn:2.65,sideLimit:13.2,aim:1.31};
export const angleDelta=(a:number)=>Math.atan2(Math.sin(a),Math.cos(a));

export class Mount extends HorsePose {
  // The spatial index and the rider share the mount's world coordinates.
  constructor(readonly position:Point){super();}
  yaw=0;
  targetSpeed=0;
  acceleration=0;
  turnRate=0;
  bank=0;
  lean=0;
  stability=100;
  blocked=0;
  driven=false;
  avoidX=0;
  avoidZ=0;
  slot?:Point;
  launch=true;
  get radius(){return Math.abs(this.speed)/this.maxTurn;}
  get maxTurn(){return Math.min(horseTuning.turn,horseTuning.sideLimit/Math.max(1,Math.abs(this.speed)));}
  speed=0;
  energy=100;
  tired=false;
  maneuver:Maneuver='加速';
  private time=0;
  private end:Point={x:0,z:0};
  private line={x:0,z:0};
  private attacked=false;

  reset(stop=false) {
    this.maneuver='加速';
    this.time=0;
    this.attacked=false;
    if(stop) this.speed=this.turnRate=this.targetSpeed=0;
  }

  tick(dt:number) {
    this.driven=false;
    this.blocked=Math.max(0,this.blocked-dt);
    this.stability=Math.min(100,this.stability+dt*9);
    this.energy=Math.max(0,Math.min(100,this.energy+dt*((this.speed>10?-11:7)-Math.max(0,this.slope*this.speed)*4)));
    this.tired=this.energy<(this.tired?38:5);
  }

  move(u:Fighter,target:number,steering:number,dt:number) {
    this.driven=true;
    const k=horseTuning;
    const uphill=Math.min(.49,Math.max(-.08,this.slope*Math.sign(target)));
    this.targetSpeed=this.blocked>0?0:limit(target*(1-uphill*1.36),this.tired?7.6:k.top);
    const braking=this.targetSpeed*this.speed<0 || Math.abs(this.targetSpeed)<Math.abs(this.speed);
    const last=this.speed;
    this.speed+=limit(this.targetSpeed-last,(braking?k.brake:k.accel)*dt);
    this.acceleration=(this.speed-last)/dt;
    const smooth=1-Math.exp(-8*dt);
    this.turnRate=limit(this.turnRate+(limit(steering,1)*this.maxTurn-this.turnRate)*smooth,this.maxTurn);
    const yaw=this.turnRate*dt;
    this.yaw+=yaw;
    if(u.kind==='hero') u.yaw+=yaw;
    else u.yaw=this.yaw;
    this.bank+=(limit(-this.speed*this.turnRate*.023,.26)-this.bank)*smooth;
    this.lean+=(limit(-this.acceleration*.017,.22)-this.lean)*smooth;
    const step=this.speed*dt;
    this.position.x+=Math.sin(this.yaw)*step;
    this.position.z-=Math.cos(this.yaw)*step;
    u.moving=Math.abs(this.speed)>.12;
  }

  drive(u:Fighter,dx:number,dz:number,pace:number,dt:number) {
    const d=Math.hypot(dx,dz);
    const influence=Math.min(1,d*.22);
    const heading=Math.atan2(dx+this.avoidX*influence,-dz-this.avoidZ*influence);
    const delta=angleDelta(heading-this.yaw);
    const desired=d<.32?0:Math.min(pace,Math.sqrt(21*d))*Math.max(0,Math.cos(delta));
    this.move(u,desired,d>.25?delta*2:0,dt);
  }

  run(u:Fighter,front:Fighter,pace:number,field:Field,blocks:Obstacle[],dt:number) {
    const t=u.target?.active?u.target:undefined;
    const goal=t??front;
    const d=gap(u,goal);
    if(u.motion.stage==='stagger' || (field==='bridge' && (Math.abs(u.z)<24 || u.z*goal.z<=0))) {
      this.reset();
      return false;
    }
    if(this.blocked>0) {this.move(u,0,0,dt);return true;}
    this.time+=dt;
    if(this.maneuver==='重整') {
      u.brain.intent='重整';
      this.move(u,0,0,dt);
      if(this.time>.45 && !this.tired) this.reset();
      return true;
    }
    if(this.maneuver==='加速') {
      if(this.slot && (!this.launch || d>14)) {
        const next=waypoint(field,blocks,u,this.slot);
        u.brain.intent=this.launch?'加速':'重整';
        this.drive(u,next.x-u.x,next.z-u.z,pace*(this.launch?1.65:1),dt);
        return true;
      }
      if(d<4 && this.speed<5) return false;
      const spread=t?0:limit(u.offset.x*.65,Math.min(20,d*.32));
      const aim=spread?{x:goal.x+spread,z:goal.z}:goal;
      const next=waypoint(field,blocks,u,aim);
      const dx=next.x-u.x,dz=next.z-u.z;
      const aligned=dx*Math.sin(this.yaw)-dz*Math.cos(this.yaw)>.92*Math.hypot(dx,dz);
      if(next===aim && aligned && d<12 && this.speed>6 && !this.tired) {
        this.line={x:(goal.x-u.x)/Math.max(.1,d),z:(goal.z-u.z)/Math.max(.1,d)};
        this.end={x:limit(goal.x+this.line.x*17,edge-3),z:limit(goal.z+this.line.z*17,edge-3)};
        this.maneuver='冲锋';
        this.time=0;
      } else {
        if(d<3 && (!aligned || this.tired)) { this.reset(); return false; }
        u.brain.intent='加速';
        this.drive(u,dx,dz,pace*1.65,dt);
        return true;
      }
    }
    if(this.maneuver==='冲锋' || this.maneuver==='穿越') {
      const next=waypoint(field,blocks,u,this.end);
      const left=(this.end.x-u.x)*this.line.x+(this.end.z-u.z)*this.line.z;
      if(left<16) this.maneuver='穿越';
      if(t && !this.attacked && u.motion.stage==='idle' && u.cooldown<=0 && u.stamina>=8 &&
          d<2.1+this.speed*.22 && (t.x-u.x)*this.line.x+(t.z-u.z)*this.line.z>0) {
        u.motion.prepare(u.brain.id%2?'left':'right',.84);
        u.cooldown=1;
        this.attacked=true;
      }
      if(left>2 && this.time<3.3 && next===this.end) {
        u.brain.intent=this.maneuver;
        this.drive(u,next.x-u.x,next.z-u.z,pace*1.75,dt);
        return true;
      }
      const side=u.brain.id%2?1:-1;
      this.end={x:limit(u.x-this.line.z*side*9,edge-4),z:limit(u.z+this.line.x*side*9,edge-4)};
      this.maneuver='回转';
      this.time=0;
    }
    const next=waypoint(field,blocks,u,this.end);
    u.brain.intent=this.maneuver;
    this.drive(u,next.x-u.x,next.z-u.z,pace*.88,dt);
    if(gap(u,this.end)<2 || this.time>2.5) {
      this.maneuver='重整';
      this.time=0;
    }
    return true;
  }
}
