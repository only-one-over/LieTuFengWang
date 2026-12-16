import type { Fighter, Point } from './combat';
import { edge } from './fields';

const inside=(v:number)=>Math.max(-edge+6,Math.min(edge-6,v));
type Phase='gather'|'approach'|'pass'|'regroup';

// One shared route per side. Individual riders keep steering through local waypoints.
export class CavalryFormationController {
  private stage:Phase='gather';
  private elapsed=0;
  private target?:Fighter;
  private center:Point={x:0,z:0};
  private side=1;
  private yaw=0;
  private width=0;
  private flank=false;
  private enter(stage:Phase) {this.stage=stage;this.elapsed=0;}

  update(side:Fighter[],opponents:Fighter[],dt:number) {
    const riders=side.filter(u=>u.mounted && u.kind!=='hero' && u.command==='charge' && !u.routing);
    if(!riders.length || !opponents.length) {
      this.enter('gather');
      this.target=undefined;
      return;
    }
    this.elapsed+=dt;
    let x=0,z=0;
    for(const u of riders) {x+=u.x;z+=u.z;}
    x/=riders.length; z/=riders.length;
    if(!this.target?.active && this.stage!=='regroup') {
      let best=Infinity;
      for(const t of opponents) {
        const score=Math.hypot(t.x-x,t.z-z)+(t.routing?30:t.ranged?-14:t.mounted?9:0);
        if(score<best){this.target=t;best=score;}
      }
      const t=this.target!;
      this.yaw=Math.atan2(t.x-x,z-t.z);
      this.width=Math.min(13,Math.ceil(Math.sqrt(riders.length*2)));
      this.center={x,z};
      this.flank=Math.hypot(t.x-x,t.z-z)>36 && riders.length>=4;
    }
    const sin=Math.sin(this.yaw),cos=Math.cos(this.yaw);
    const target=this.target!;
    const gap=Math.hypot(target.x-x,target.z-z);
    if(this.stage==='gather' && (this.elapsed>1.5 || gap<20)) this.enter('approach');
    if(this.stage==='approach' && (gap<21||this.elapsed>10)) this.enter('pass');
    if(this.stage==='pass' && this.elapsed>4.5) {
      this.enter('regroup');
      this.side*=-1;
      this.center={x:inside(target.x+sin*19+cos*this.side*13),z:inside(target.z-cos*19+sin*this.side*13)};
    }
    if(this.stage==='regroup' && this.elapsed>3.75) {
      this.enter('gather');
      this.target=undefined;
      for(const u of riders) {u.mount.slot=undefined;u.mount.launch=true;}
      return;
    }
    const group=this.stage==='gather'||this.stage==='regroup';
    const base=group?this.center:target;
    const flank=this.stage==='approach' && this.flank?this.side*Math.min(18,Math.max(0,gap-22)*.55):0;
    riders.forEach((u,i)=>{
      const m=u.mount;
      const row=Math.floor(i/this.width);
      const columns=Math.min(this.width,riders.length-row*this.width);
      const lateral=((i%this.width)-(columns-1)/2)*2.15+flank;
      const back=group?row*2.36:Math.min(5,row);
      m.launch=!group;
      m.slot=this.stage==='pass'?undefined:{
        x:inside(base.x+cos*lateral-sin*back),z:inside(base.z+sin*lateral+cos*back)
      };
    });
  }
}
