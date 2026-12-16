import type { Maneuver } from './cavalry';
import { edge } from './fields';
import type { Fighter, Point } from './combat';
import type { Siege } from './siege';
import { directions, opposite, type Direction } from './exchange';

export type Intent = Maneuver|'列阵'|'归队'|'接敌'|'格挡'|'侧进'|'脱离'|'拉距'|'远攻'|'争旗'|'溃逃';
export class Brain {
  id=0;
  intent:Intent='列阵';
  pressure=0;
  returning=false;
  evade=0;
  rest=0;
  exit?:Point;
  defend=0;
  sidestep=0;
  read?:Fighter;
  sequence=-1;
  tick(dt:number) {
    this.evade=Math.max(0,this.evade-dt);
    this.rest=Math.max(0,this.rest-dt);
    this.sidestep=Math.max(0,this.sidestep-dt);
    this.defend=Math.max(0,this.defend-dt);
  }
}

// Reservations are rebuilt each perception cycle. Adjacent threats always outweigh distant openings.
export function choose(u:Fighter, nearby:number[], live:Fighter[], siege?:Siege) {
  let best:Fighter|undefined;
  let score=Infinity;
  const ranged=u.ranged;
  for(const i of nearby) {
    const t=live[i];
    if(t.ally===u.ally || !t.active) continue;
    const dx=t.x-u.x, dz=t.z-u.z;
    const d=Math.sqrt(dx*dx+dz*dz);
    const crowded=Math.min(6,t.brain.pressure)*(ranged?1.9:1.35);
    const urgent=d<2.7 ? -5 : 0;
    const priority=(u.mounted && t.ranged ? -2.2 : 0)+(t.routing?9:0);
    const value=d+crowded+priority+urgent-(u.target===t?1.65:0);
    if(value>=score || (siege && !siege.clear(u,t))) continue;
    best=t;
    score=value;
  }
  return best;
}

// Commit to one read per windup. The player can change direction after the tell.
export function duelGuard(u:Fighter,h:Fighter,d:number,tutor:boolean) {
  const b=u.brain,m=h.motion;
  if(u.motion.guarding && b.read===h) {
    if(b.defend>0) return true;
    if(b.sequence===m.sequence && u.motion.guardAge<1.04 && d<3 &&
       (m.stage==='windup' || m.stage==='active')) return true;
  }
  if(d>3 || m.stage!=='windup' || m.riposte || u.stamina<14 || b.sequence===m.sequence && b.read===h) return false;
  const facing=(h.x-u.x)*Math.sin(u.yaw)-(h.z-u.z)*Math.cos(u.yaw);
  if(facing<.4*d) return false;
  const repeated=m.lastStrike && m.lastStrike===m.priorStrike;
  const delay=repeated?.055:tutor?.115:.14+(b.id%4)*.016;
  if(m.elapsed<delay) return false;
  b.read=h;
  b.sequence=m.sequence;
  const read=repeated?m.lastStrike:m.dir;
  const roll=(u.motion.sequence*17+m.sequence*43+b.id*23)%100;
  if(!read || (!repeated && roll>=(tutor?58:u.heavy?61:38) && m.dir!==m.lastStrike)) return false;
  u.motion.guard(opposite[read]);
  b.defend=.48;
  u.cooldown=Math.max(u.cooldown,.57);
  return true;
}

export function duelAttack(u:Fighter,h:Fighter,tutor:boolean) {
  const m=u.motion, target=h.motion;
  const opening=target.stage==='recover' && !target.contact || target.stage==='stagger';
  const pressure=target.guarding && target.guardAge>.32;
  const seed=m.sequence*7+u.brain.id+h.motion.sequence*3;
  let dir:Direction=directions[seed%4];
  if(pressure && dir===opposite[target.dir]) dir=directions[(seed+1)%4];
  const seconds=pressure?.76:opening?.28:tutor?[.42,.56,.67,.49][seed%4]:.32+.04*(seed%4);
  m.prepare(dir,seconds*m.weapon.speed/m.weapon.windup);
  if(pressure && !m.riposte) m.charge=1;
  u.cooldown=m.duration+m.weapon.active+m.weapon.recovery+(tutor?.43:.35);
}

export function react(u:Fighter,t:Fighter,d:number) {
  const b=u.brain, m=t.motion;
  if(b.defend>0 && u.motion.guarding && b.read===t) return true;
  if(u.stamina<9) return false;
  if(t.ranged || u.ranged || d>3.3 || m.stage!=='windup' || m.riposte) return false;
  if(b.read===t && b.sequence===m.sequence) return false;
  const delay=Math.min(m.duration*.72,.105+(b.id%5)*.022);
  if(m.elapsed<delay) return false;
  b.read=t;
  b.sequence=m.sequence;
  const facing=(u.x-t.x)*Math.sin(t.yaw)-(u.z-t.z)*Math.cos(t.yaw);
  const roll=(b.id*37+m.sequence*41+t.brain.id*17)%100;
  const chance=u.kind==='sentinel'?85:u.kind==='guard'?78:u.kind==='infantry'?50:u.heavy?44:26;
  if(facing<d*.58 || roll>=chance) return false;
  u.motion.guard(opposite[m.dir]);
  b.defend=Math.max(.29,m.duration-m.elapsed+.16);
  u.cooldown=Math.max(u.cooldown,.46);
  return true;
}

export function escapePoint(u:Fighter,t:Fighter) {
  const length=Math.max(.01,Math.hypot(u.x-t.x,u.z-t.z));
  const x=(u.x-t.x)/length, z=(u.z-t.z)/length;
  const side=u.brain.id%2?1:-1;
  const bound=(v:number)=>Math.max(3-edge,Math.min(edge-3,v));
  return {x:bound(u.x+6*x+side*3*z),z:bound(u.z+6*z-side*3*x)};
}

export function faceToward(u:Fighter,goal:Point,dt:number) {
  const angle=Math.atan2(goal.x-u.x,u.z-goal.z)-u.yaw;
  const limit=dt*(u.mounted?5.8:10);
  const delta=Math.atan2(Math.sin(angle),Math.cos(angle));
  if(u.mounted) u.mount.move(u,0,delta*2,dt);
  else u.yaw+=Math.max(-limit,Math.min(limit,delta));
  return Math.abs(delta)<=limit+.24;
}

export function steer(u:Fighter,goal:Point,speed:number,dt:number,watch?:Fighter) {
  let dx=goal.x-u.x, dz=goal.z-u.z;
  let gap=Math.hypot(dx,dz);
  if(u.brain.sidestep>0 && gap>1.25) {
    // Keep the same passing side until clear, instead of flipping on each contact.
    const side=u.brain.id%2?1.65:-1.65;
    [dx,dz]=[dx-dz*side,dz+dx*side];
    gap=Math.hypot(dx,dz);
  }
  if(u.mounted) return u.mount.drive(u,dx,dz,speed,dt);
  if(gap<.28) return;
  const step=Math.min(gap,dt*speed);
  faceToward(u,watch??goal,dt);
  u.x+=dx*step/gap;
  u.z+=dz*step/gap;
  u.moving=true;

}
