import type { ImpactResult } from './defense';
import {actionFrame, type Clip} from './clips';
import {weapons,type Weapon} from './weapons';
export type Direction = 'left' | 'right' | 'up' | 'down';
export const directions: Direction[] = ['right','left','up','down'];
export const arrows = { left:'← 左', right:'→ 右', up:'↑ 上', down:'↓ 下' };
export const opposite: Record<Direction,Direction> = { left:'right',right:'left',up:'up',down:'down' };
export type Cue = 'swing' | 'miss' | 'hit' | 'deflect' | 'parry' | 'block' | 'glance' | 'break' | 'hurt' | 'exposed' | 'wrong' | 'shot' | 'tired' | 'counter';
export type Impact = { result?:ImpactResult; cue:Cue; amount:number; x:number; z:number; height:number; power:number; ambient:boolean; side:number };

type Stage = 'idle' | 'windup' | 'active' | 'recover' | 'stagger';
export const swingPhase=(t:number)=>t*t*(3-2*t);

export class Motion {
  private lastPose=-1;
  private fade=0;
  previous=0;
  get blend() { return swingPhase(this.fade/.085); }
  profile:Weapon='sword';
  reaction:Clip='hit_up';
  recoil=0;
  impulse=0;
  twist=0;
  balance=0;
  knockdown=false;
  pause=0;
  charge=0;
  lastStrike?:Direction;
  priorStrike?:Direction;
  memory=0;

  recordStrike() {
    this.priorStrike=this.lastStrike;
    this.lastStrike=this.dir;
    this.memory=3.5;
  }
  private lastKey='';
  get weapon(){return weapons[this.profile];}
  get rate(){return this.weapon.speed*(this.dir==='up'?.89:1);}
  get force(){return this.weapon.weight*(1+this.charge*.4)*(this.riposte?1.15:1)*(this.dir==='up'?1.12:1);}
  pose(cycle:number,locomotion:Clip) {
    const pose=actionFrame(this,cycle);
    const key=this.stage==='stagger'?this.reaction:this.stage!=='idle'?this.dir:
      this.recoil>0?'rebound':this.guarding?'guard_'+this.dir:locomotion;
    if(this.lastPose>=0 && this.lastKey!==key) {
      this.previous=Math.floor(this.lastPose);
      this.fade=.085;
    }
    this.lastKey=key;
    this.lastPose=pose;
    return pose;
  }
  stage: Stage = 'idle';
  dir: Direction = 'right';
  elapsed = 0;
  duration = 1;
  guarding = false;
  guardAge = 0;
  guardLock = 0;
  counter = 0;
  riposte = false;
  contact = false;
  sequence = 0;
  get progress() { return Math.min(1,this.elapsed/this.duration); }

  enter(stage: Stage, duration=1) {
    if(stage==='stagger') this.counter=0;
    else this.knockdown=false;
    if(stage!=='idle') this.recoil=0;
    this.stage=stage;
    this.duration=duration;
    this.elapsed=0;
    this.guarding=false;
    this.guardAge=0;
  }

  prepare(dir:Direction, tempo=1) {
    this.charge=0;
    this.riposte=this.counter>0;
    this.counter=0;
    this.contact=false;
    this.dir=dir;
    this.sequence++;
    this.enter('windup',(this.riposte ? .13 : this.weapon.windup*tempo)/this.rate);
  }

  guard(dir:Direction) {
    if (!this.guarding) {
      this.guardAge=this.guardLock>0 ? 1 : 0;
      this.guardLock=.38;
    } else if(this.dir!==dir) {
      this.guardAge=1; // Switching a held guard cannot renew the parry window.
    }
    this.dir=dir;
    this.guarding=true;
  }

  tick(dt:number) {
    this.elapsed+=dt;
    this.impulse*=Math.exp(-11*dt);
    if(this.memory>0 && (this.memory-=dt)<=0) this.lastStrike=this.priorStrike=undefined;
    this.recoil=Math.max(0,this.recoil-dt);
    this.fade=Math.max(0,this.fade-dt);
    if(this.guarding) this.guardAge+=dt;
    this.guardLock=Math.max(0,this.guardLock-dt);
    this.counter=Math.max(0,this.counter-dt);
    if((this.stage==='recover'||this.stage==='stagger') && this.progress>=1) this.enter('idle');
  }

}

// Cover the arc traversed since the previous simulation frame, including long frames.
export function crosses(dir:Direction, from:number, to:number, angle:number) {
  from=swingPhase(from);
  to=swingPhase(to);
  if(dir==='up'||dir==='down') return from<=.64 && to>=.36 && Math.abs(angle)<(dir==='up'?.54:.42);
  const side=dir==='right'?angle:-angle;
  return side >= .96-1.92*to-.24 && side <= .96-1.92*from+.24;
}
