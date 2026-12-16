import type { Fighter } from './combat';
import { protections } from '../rules/items';

export function chargeContact(r:Fighter,t:Fighter,neighbors:number) {
  const m=r.mount;
  const dx=t.x-r.x,dz=t.z-r.z,d=Math.hypot(dx,dz)||1;
  const alignment=(dx*Math.sin(m.yaw)-dz*Math.cos(m.yaw))/d;
  const closing=((r.vx-t.vx)*dx+(r.vz-t.vz)*dz)/d;
  if(alignment<.56 || closing<4.5 || m.blocked>0) return;
  const front=(dz*Math.cos(t.yaw)-dx*Math.sin(t.yaw))/d>.44;
  const wall=front && (t.heavy||t.kind==='infantry') && neighbors>=2;
  const brace=front && (t.kind==='sentinel'||t.kind==='vanguard') && !t.moving && t.command==='hold';
  const resistance=protections[t.armor].mass*(.58+.42*t.posture/t.maxPosture)*
    (t.mounted?1.8:1)*(wall?1.65:1)*(brace?2:1)*(front?1:.72);
  const momentum=Math.min(20,closing)*alignment*(r.heavy?1.24:1)*(.68+.32*m.energy/100);
  const shock=resistance*(7+momentum)*(.9+Math.min(4,neighbors)*.1);
  m.speed*=Math.max(.08,1-resistance*.34);
  m.energy=Math.max(0,m.energy-shock*.29);
  m.stability=Math.max(0,m.stability-shock);
  r.posture=Math.max(0,r.posture-shock*.48);
  r.settle=1.1;
  const stopped=m.speed<5 || wall || brace || r.posture<=0;
  if(stopped) {
    m.reset();
    m.blocked=.63;
    m.maneuver='重整';
    m.jolt(true);
    r.motion.reaction='break';
    r.motion.enter('stagger',.62);
  } else m.jolt(false);
  const unseat=m.stability<=0 || (stopped && r.posture<=0);
  const damage=Math.max(1,Math.round(momentum*.76/resistance));
  return {damage,unseat,stopped};
}
