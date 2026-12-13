export type Direction = 'left' | 'right' | 'up' | 'down';
export const directions: Direction[] = ['right','left','up','down'];
export const arrows = { left:'← 左', right:'→ 右', up:'↑ 上', down:'↓ 下' };
export const opposite: Record<Direction,Direction> = { left:'right',right:'left',up:'up',down:'down' };
export type Cue = 'swing' | 'miss' | 'hit' | 'deflect' | 'parry' | 'block' | 'glance' | 'break' | 'hurt' | 'exposed' | 'wrong' | 'shot' | 'tired' | 'counter';
export type Impact = { cue:Cue; amount:number; x:number; z:number; height:number };

type Stage = 'idle' | 'windup' | 'active' | 'recover' | 'stagger';
const strikes = { right:8, left:32, up:40, down:48 };
const guards = { right:16, left:56, up:64, down:72 };

export const swingPhase=(t:number)=>t*t*(3-2*t);

export class Motion {
  private lastPose=-1;
  private fade=0;
  previous=0;
  get blend() { return swingPhase(this.fade/.085); }
  pose(cycle:number) {
    const pose=this.frame(cycle);
    if(this.lastPose>=0 && Math.floor(pose/8)!==Math.floor(this.lastPose/8)) {
      this.previous=this.lastPose;
      this.fade=.085;
    }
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
    this.stage=stage;
    this.duration=duration;
    this.elapsed=0;
    this.guarding=false;
    this.guardAge=0;
  }

  prepare(dir:Direction, duration:number) {
    this.riposte=this.counter>0;
    this.counter=0;
    this.contact=false;
    this.dir=dir;
    this.sequence++;
    this.enter('windup',this.riposte ? .13 : duration);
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
    this.fade=Math.max(0,this.fade-dt);
    if(this.guarding) this.guardAge+=dt;
    this.guardLock=Math.max(0,this.guardLock-dt);
    this.counter=Math.max(0,this.counter-dt);
    if((this.stage==='recover'||this.stage==='stagger') && this.progress>=1) this.enter('idle');
  }

  // The eight baked poses share the same contact interval at samples 2..5.
  frame(cycle:number) {
    if(this.guarding) return guards[this.dir]+Math.min(3,this.guardAge*38);
    const p=this.progress;
    switch(this.stage) {
      case 'idle': return cycle;
      case 'stagger': return 80+7*p;
      case 'windup': return strikes[this.dir]+2*p*(2-p);
      case 'active': return strikes[this.dir]+2+3*swingPhase(p);
      case 'recover': return strikes[this.dir]+5+2*swingPhase(p);
    }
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
