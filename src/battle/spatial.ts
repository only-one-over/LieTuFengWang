import type { Fighter } from './combat';
import { edge } from './fields';

const cellSize=4;
const width=Math.ceil(edge*2/cellSize)+1;
const cell=(v:number)=>Math.max(0,Math.min(width-1,Math.floor((v+edge)/cellSize)));

// Snapshot positions once after movement. Separation may change the actors mid-query.
export class BattleGrid {
  private heads=new Int32Array(width*width);
  private links=new Int32Array(0);
  private x=new Float32Array(0);
  private z=new Float32Array(0);
  private side=new Uint8Array(0);
  rebuild(live:Fighter[]) {
    if(this.links.length<live.length) {
      this.links=new Int32Array(live.length);
      this.x=new Float32Array(live.length);
      this.z=new Float32Array(live.length);
      this.side=new Uint8Array(live.length);
    }
    this.heads.fill(-1);
    for(let i=live.length-1;i>=0;i--) {
      const u=live[i];
      const slot=cell(u.z)*width+cell(u.x);
      this.links[i]=this.heads[slot];
      this.heads[slot]=i;
      this.x[i]=u.x;
      this.z[i]=u.z;
      this.side[i]=Number(u.ally);
    }
  }
  within(x:number,z:number,r:number,out:number[]=[],exclude=-1,after=-1) {
    const left=cell(x-r),right=cell(x+r),bottom=cell(z+r);
    out.length=0;
    for(let row=cell(z-r);row<=bottom;row++) {
      const end=row*width+right;
      for(let k=row*width+left;k<=end;k++) {
        for(let j=this.heads[k];j!==-1;j=this.links[j]) {
          if(j<=after || this.side[j]===exclude) continue;
          const dx=x-this.x[j],dz=z-this.z[j];
          if(dx*dx+dz*dz<=r*r) out.push(j);
        }
      }
    }
    return out;
  }
}
