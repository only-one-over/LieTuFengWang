import * as T from 'three';
import { elevation } from './fields';
import type { Siege } from './siege';
import type { Atlas } from './atlas';
import type { Parts } from './models';

export function standards(siege:Siege, crowd:Atlas, parts:Parts, time:number) {
  crowd.add('portcullis',0,0,6.96*siege.lift,0,0);
  for(const site of [...siege.camps,siege.keep]){
    const locked=site===siege.keep && !siege.open;
    const enabled=site===siege.keep ? siege.open : !siege.breached;
    if(!enabled && site!==siege.keep && site!==siege.breached) continue;
    const color=locked?0x938b7e:site.progress>=1?0x39cab9:0xbe3623;
    const y=elevation(site.x,site.z);
    parts.origin(site.x,y,site.z);
    parts.part('barrel',0x3e2b21,0,2.8,0,.12,5.8,.12);
    parts.part('peak',0xffcf68,0,5.92,0,.28,.45,.28);
    for(let i=0;i<16;i++){
      const ripple=Math.sin(i*.6-time*4)*i*.018;
      parts.part('box',i===15?0xeeba5a:color,.09+i*.18,4.7+ripple*.6,ripple,.20,1.76,.13);
      parts.part('box',0xeeba5a,.09+i*.18,5.49+ripple*.6,ripple,.21,.08,.17);
    }
    if(!enabled) continue;
    for(let i=0;i<56;i++){
      const a=i*Math.PI/28;
      const x=site.x+site.radius*Math.sin(a), z=site.z+site.radius*Math.cos(a);
      parts.origin(x,elevation(x,z)+.09,z,-a);
      parts.part('box',i<site.progress*56?0x55ffcb:0xf6c564,0,0,0,site.radius*.092,.09,.18);
    }
  }
  for(const x of [-38,-11.8,11.8,38]){
    for(let i=0;i<12;i++){
      const t=(time*.5+i/12)%1;
      parts.origin(x+Math.sin(i*7+t*2)*t,8.5+t*4,Math.cos(i*4+t)*.7);
      const r=(1-t)*.13;
      parts.part('round',0xffbc4d,0,0,0,r,r*2,r);
    }
  }
}

export function objectiveHud(ctx:CanvasRenderingContext2D, camera:T.Camera,
  siege:Siege, w:number,h:number, overhead:boolean) {
  const sites=siege.breached?[siege.keep]:siege.camps;
  const stripY=overhead?92:h-122;
  ctx.save();
  ctx.textAlign='center';
  ctx.font='bold 16px "Microsoft YaHei", sans-serif';
  ctx.fillStyle='#171f1eef';
  ctx.fillRect(w/2-236,stripY,472,53);
  ctx.fillStyle='#ffda89';
  const hint=!siege.breached?'夺取任一外营　[ R ] 切换进军目标':
    siege.open?'穿过城门，控制府旗　·　人数占优时推进':'外营已取　·　城门升起';
  ctx.fillText(hint,w/2,stripY+21);
  const bars=sites.map(s=>s.name+' '+Math.floor(s.progress*100)+'%　我 '+s.friendly+' / 敌 '+s.guards);
  ctx.font='14px "Microsoft YaHei", sans-serif';
  ctx.fillStyle='#fff3d6';
  ctx.fillText(bars.join('　　 '),w/2,stripY+42);
  for(const site of sites) {
    const v=new T.Vector3(site.x,overhead?0:6.55,site.z).project(camera);
    if(v.z>1 || v.z< -1 || Math.abs(v.x)>1 || Math.abs(v.y)>1) continue;
    const x=(1+v.x)*w/2,y=(1-v.y)*h/2;
    ctx.fillStyle='#151b19da';
    ctx.fillRect(x-50,y-27,100,29);
    ctx.fillStyle=siege.objective===site?'#ffcf68':'#fef0d6';
    ctx.fillText((siege.objective===site?'◆ ':'')+site.name,x,y-9);
    ctx.fillStyle='#54ddc8';
    ctx.fillRect(x-50,y,100*site.progress,3);
  }
  ctx.restore();
}
