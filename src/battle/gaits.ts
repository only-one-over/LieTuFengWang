import catalog from '../generated/catalog.json';
import { floorAt, type Field } from './fields';
import type { Fighter } from './combat';

export const gaits=catalog.gaits;
export type Gait=keyof typeof gaits;
const bands=[.18,3,6,10];
const gaitOrder:Gait[]=['idle','walk','trot','canter','charge'];
const stride={walk:1.86,trot:2.76,canter:3.98,charge:5.62,reverse:1.62};
export type Surface='planks'|'grass'|'earth'|'stone'|'water';
export type Hoof={x:number;z:number;surface:Surface;power:number;hero:boolean};
function surface(field:Field,x:number,z:number):Surface {
  if(field==='bridge') {
    if(Math.abs(z)<=10 && Math.abs(x)<=8) return 'planks';
    if(Math.abs(z)<11.45) return 'water';
  }
  if(field==='ridge'||field==='siege') return 'stone';
  return field==='court'||Math.abs(x-Math.sin(z*.089)*3)<3?'earth':'grass';
}
function sample(key:Gait,phase:number) {
  const c=gaits[key];
  return c.startFrame+(c.loop?(phase%1)*c.frameCount:Math.min(1,phase)*(c.frameCount-1));
}
export function horseNext(key:Gait,frame:number) {
  const c=gaits[key],next=Math.floor(frame)+1;
  return next<c.start+c.count?next:c.loop?c.start:next-1;
}
export class HorsePose {
  gait:Gait='idle';
  previous:Gait='idle';
  phase=0;
  frame=gaits.idle.start;
  next=this.frame+1;
  blend=0;
  oldFrame=this.frame;
  oldNext=this.next;
  seat=.78;
  seatX=0;
  seatZ=0;
  seatPitch=0;
  seatRoll=0;
  pitch=0;
  slope=0;
  roll=0;
  height=0;
  initialized=false;
  hoof=[0,0,0,0];
  private transient=0;
  private beat=0;
  private rank=0;
  private terrainTime=0;

  jolt(hard:boolean) {
    if(this.gait==='stumble' && !hard) return;
    this.change(hard?'stumble':'flinch');
    this.transient=gaits[this.gait].duration;
  }
  private change(key:Gait) {
    if(key===this.gait) return;
    this.previous=this.gait;
    this.oldFrame=this.frame;
    this.oldNext=this.next;
    this.blend=1;
    this.gait=key;
  }
  updatePose(u:Fighter,field:Field,dt:number,near:boolean,events:Hoof[]) {
    const m=u.mount,speed=Math.abs(m.speed);
    this.terrainTime-=dt;
    const damp=1-Math.exp(-12*dt);
    if(near || this.terrainTime<=0) {
      this.terrainTime=.16;
      const sx=Math.sin(m.yaw)*.88,sz=-Math.cos(m.yaw)*.88;
      const fore=floorAt(field,u.x+sx,u.z+sz),rear=floorAt(field,u.x-sx,u.z-sz);
      this.slope=Math.atan2(fore-rear,1.76);
      if(near) {
        const target=(floorAt(field,u.x,u.z)*2+fore+rear)/4;
        this.height=this.initialized?this.height+(target-this.height)*damp:target;
        this.initialized=true;
      }
    }
    this.transient=Math.max(0,this.transient-dt);
    if(m.acceleration< -10 && speed>3 && !this.transient && this.gait!=='brake') {
      this.change('brake');
      this.transient=gaits.brake.duration;
    }
    while(this.rank<4 && speed>bands[this.rank]+.13) this.rank++;
    while(this.rank>0 && speed<bands[this.rank-1]-.12) this.rank--;
    if(!this.transient) this.change(m.speed<-.17?'reverse':gaitOrder[this.rank]);
    const c=gaits[this.gait];
    const before=this.phase;
    if(this.gait in stride) {
      const distance=Math.sqrt((u.x-u.prevX)**2+(u.z-u.prevZ)**2);
      this.phase+=Math.min(distance,speed*dt+.018)/stride[this.gait as keyof typeof stride];
    }
    this.beat+=dt;
    this.frame=sample(this.gait,!c.loop?1-this.transient/c.duration:this.gait==='idle'?this.beat/c.duration:this.phase);
    this.next=horseNext(this.gait,this.frame);
    this.blend=Math.max(0,this.blend-dt/c.blendProfile);
    if(!near) {
      this.initialized=false;
      this.seat=catalog.saddleSocket[Math.floor(this.frame)][1]-.84;
      return;
    }
    const sin=Math.sin(m.yaw),cos=Math.cos(m.yaw);
    const ground=(x:number,z:number)=>floorAt(field,u.x+cos*x-sin*z,u.z+sin*x+cos*z);
    this.pitch+=(this.slope-this.pitch)*damp;
    const cross=Math.atan2(ground(.37,0)-ground(-.37,0),.74);
    this.roll+=(cross-this.roll)*damp;
    const sockets=catalog.saddleSocket;
    const at=(f:number,next:number,j:number)=>sockets[Math.floor(f)][j]+(sockets[next][j]-sockets[Math.floor(f)][j])*(f%1);
    const socket=(j:number)=>at(this.frame,this.next,j)*(1-this.blend)+at(this.oldFrame,this.oldNext,j)*this.blend;
    this.seat=socket(1)-.84;
    this.seatX=socket(0);
    this.seatZ=socket(2);
    this.seatPitch=socket(3);
    this.seatRoll=socket(5);
    for(let i=0;i<4;i++) {
      const x=i<2?-.246:.246,z=i%2?.697:-.697;
      const offset=c.footContactEvents[i];
      const expected=this.height+this.roll*x-this.pitch*z;
      this.hoof[i]+=(Math.max(-.15,Math.min(.15,ground(x,z)-expected))-this.hoof[i])*damp;
      if(offset===undefined || Math.floor(before-offset)===Math.floor(this.phase-offset)) continue;
      const wx=u.x+cos*x-sin*z,wz=u.z+sin*x+cos*z;
      if(events.length<32 || u.kind==='hero') events.push({x:wx,z:wz,surface:surface(field,wx,wz),
        power:Math.min(1.4,.38+speed/15),hero:u.kind==='hero'});
    }
    if(this.phase>1024) this.phase%=1;
  }
}
