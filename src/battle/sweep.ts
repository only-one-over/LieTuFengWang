import type { Fighter } from './combat';
import { contactFrame, pathFor } from './clips';
import { floorAt, type Field } from './fields';

// Sweep the two connected segments relative to a moving upright target.
// Oversample across VAT rows, relative movement and yaw during long ticks.
export function sweep(u:Fighter,t:Fighter,field:Field,from:number,to:number,start:number,end:number) {
  const path=pathFor(u);
  const first=contactFrame(u.motion.dir,from),last=contactFrame(u.motion.dir,to);
  const dy=floorAt(field,u.x,u.z)-floorAt(field,t.x,t.z)+(u.mounted?u.mount.seat:0);
  const height=t.mounted?2.86:2.08;
  const radius=t.radius+.16;
  const rotation=Math.atan2(Math.sin(u.yaw-u.prevYaw),Math.cos(u.yaw-u.prevYaw));
  const drift=Math.hypot(u.x-u.prevX-t.x+t.prevX,u.z-u.prevZ-t.z+t.prevZ);
  const steps=Math.max(1,Math.ceil(((last-first)*1.55+(end-start)*(drift+Math.abs(rotation)*2.6))/.29));
  for(let i=0;i<=steps;i++) {
    const q=i/steps, f=first+(last-first)*q, a=Math.floor(f)*9, w=f-Math.floor(f);
    const past=1-start-(end-start)*q, angle=u.yaw-rotation*past;
    const dx=t.x-u.x+past*(t.prevX-t.x-u.prevX+u.x);
    const dz=t.z-u.z+past*(t.prevZ-t.z-u.prevZ+u.z);
    const cos=Math.cos(angle),sin=Math.sin(angle);
    const x=cos*dx+sin*dz,z=cos*dz-sin*dx;
    let px=0,py=0,pz=0;
    for(let offset=0;offset<9;offset+=3) {
      const k=a+offset;
      const bx=path[k]*(1-w)+path[k+9]*w;
      const by=path[k+1]*(1-w)+path[k+10]*w+dy;
      const bz=path[k+2]*(1-w)+path[k+11]*w;
      if(offset) {
        const sx=bx-px,sz=bz-pz;
        const h=Math.max(0,Math.min(1,((x-px)*sx+(z-pz)*sz)/(sx*sx+sz*sz+.000001)));
        const y=py+(by-py)*h;
        if(y>=.04 && y<=height && (px+h*sx-x)**2+(pz+h*sz-z)**2<=radius*radius) {
          const lx=px+h*sx-x,lz=pz+h*sz-z;
          return {x:t.x+cos*lx-sin*lz,y,z:t.z+sin*lx+cos*lz};
        }
      }
      px=bx;py=by;pz=bz;
    }
  }
  return false;
}
