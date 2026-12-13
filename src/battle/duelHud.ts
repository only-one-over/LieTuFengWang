import { floorAt } from './fields';
import * as T from 'three';
import { Combat, distance } from './combat';
import { arrows, Cue, Impact, opposite } from './exchange';
import { signal } from './signals';

const labels:Record<Cue,string>={
  swing:'', miss:'落空', hit:'命中', counter:'反击命中', deflect:'对手格挡',
  parry:'精准格挡', block:'格挡成功', glance:'盾挡 · 擦伤', break:'体力耗尽 · 破防',
  hurt:'受击', exposed:'侧后受击', wrong:'防向错误', shot:'远射受击', tired:'体力不足',
};
const gold='#ffda87', jade='#82f2d8', red='#ff9072', ivory='#fff4db', ink='#131c20e8';
const stages={idle:'就绪',windup:'准备',active:'出手',recover:'收招',stagger:'失衡'};

export class DuelHud {
  reduced=window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  private bursts:(Impact & {age:number;color:string})[]=[];
  private pulse=0;
  private blackout=0;

  accept(event:Impact) {
    const k=event.cue;
    if(k==='swing') { signal('swish'); return 0; }
    const success=k==='parry' || k==='counter';
    const block=k==='block' || k==='deflect' || k==='glance';
    const quiet=k==='miss' || k==='tired';
    const color=success?gold:block?jade:k==='hit'||quiet?ivory:red;
    this.bursts.push({...event,age:0,color});
    if(this.bursts.length>5) this.bursts.shift();
    if(quiet) return 0;
    signal(k==='parry'?'parry':k==='break'?'fracture':block?'clang':'impact');
    const power=success || k==='break'?1:block?.46:.69;
    this.pulse=Math.max(this.pulse,power);
    if(this.reduced || this.blackout>0) return 0;
    this.blackout=.16;
    return success || k==='break'?.055:block?.014:.028;
  }

  update(dt:number,time:number) {
    this.blackout=Math.max(0,this.blackout-dt);
    this.pulse=Math.max(0,this.pulse-dt*4.3);
    for(const e of this.bursts) e.age+=dt;
    this.bursts=this.bursts.filter(e=>e.age<.76);
    return this.reduced?0:this.pulse**2*.075*Math.sin(time*112);
  }

  draw(ctx:CanvasRenderingContext2D,c:Combat,camera:T.Camera,w:number,b:number) {
    const h=c.hero, m=h.motion, mid=w/2;
    ctx.save();
    ctx.textAlign='center';
    const tag=(text:string,x:number,y:number,color:string,size=16,width=0)=>{
      ctx.font='bold '+size+'px "Microsoft YaHei",sans-serif';
      width=width||ctx.measureText(text).width+26;
      ctx.fillStyle=ink;
      ctx.fillRect(x-width/2,y-21,width,31);
      ctx.fillStyle=color;
      ctx.fillText(text,x,y);
    };
    const incoming=c.threat(true)??c.threat();
    if(c.lock?.active) {
      const t=c.lock,p=new T.Vector3(t.x,floorAt(c.field,t.x,t.z)+(t.mounted?3.82:2.97),t.z).project(camera);
      if(p.z<1 && p.z> -1) {
        const x=(1+p.x)*mid,y=(1-p.y)*b*.5;
        ctx.strokeStyle=gold;
        ctx.lineWidth=2;
        ctx.beginPath();ctx.moveTo(x-9,y);ctx.lineTo(x,y+7);ctx.lineTo(x+9,y);ctx.stroke();
        ctx.fillStyle=ink;ctx.fillRect(x-30,y-10,60,5);
        ctx.fillStyle=jade;ctx.fillRect(x-30,y-10,.6*t.stamina,5);
      }
    }
    if(incoming) {
      const a=incoming.motion, dir=opposite[a.dir];
      const d=distance(h,incoming);
      const front=((incoming.x-h.x)*Math.sin(h.yaw)-(incoming.z-h.z)*Math.cos(h.yaw))>d*(h.heavy?.1:.36);
      const ready=front && m.guarding && m.dir===dir;
      const remain=a.stage==='active'?0:a.duration-a.elapsed;
      const color=ready?jade:remain<=.1?gold:red;
      const hint=!front?'侧后方来袭 · 转身':ready?'已对向  '+arrows[dir]:c.assist?'按右键格挡  '+arrows[dir]:'来袭   防 '+arrows[dir]+'   空格';
      tag(hint,mid,150,color,18,224);
      ctx.fillStyle='#443735';
      ctx.fillRect(mid-112,160,224,5);
      ctx.fillStyle=gold;
      if(a.stage==='windup') ctx.fillRect(mid+112-22.4/a.duration,160,22.4/a.duration,5);
      ctx.fillStyle=color;
      ctx.fillRect(mid-112,160,224*(a.stage==='active'?1:a.progress),5);
    }
    const active=m.guarding || m.stage!=='idle';
    const pose=m.guarding?'防守':m.stage==='windup' && m.progress===1?'松开出手':stages[m.stage];
    const action=m.counter>0?'左键反击':c.pending?'下一击已排队':pose+'   '+arrows[active?m.dir:c.direction];
    const y=b-(c.siege?151:83);
    ctx.font='14px "Microsoft YaHei",sans-serif';
    ctx.fillStyle=ivory;
    ctx.fillText((c.assist?'G 辅助':'G 手动')+(c.lock?'　X 切换 · 中键解除':'　中键锁定'),mid,y-29);
    tag(action,mid,y,m.counter>0?gold:m.guarding?jade:ivory,16,206);
    if(m.counter>0 || m.stage!=='idle') {
      ctx.fillStyle=m.stage==='stagger'?red:gold;
      ctx.fillRect(mid-103,y+10,206*(m.counter>0?m.counter/.62:m.progress),3);
    }
    for(const [i,e] of this.bursts.entries()) {
      const p=new T.Vector3(e.x,e.height+floorAt(c.field,e.x,e.z),e.z).project(camera);
      const visible=p.z<1 && p.z> -1 && Math.abs(p.x)<.88 && Math.abs(p.y)<.85;
      const x=visible?(1+p.x)*mid:mid, cy=visible?(1-p.y)*b/2:b*.54;
      ctx.globalAlpha=Math.min(1,(.76-e.age)*4);
      if(!this.reduced && visible && e.age<.21 && e.cue!=='miss' && e.cue!=='tired') {
        const r=e.age*245+6;
        ctx.strokeStyle=e.color;
        ctx.lineWidth=2.6*(1-e.age/.21);
        ctx.beginPath();
        for(let n=0;n<11;n++) {
          const a=n*2.399+i*3, dx=Math.cos(a), dy=Math.sin(a);
          const end=r+9+n%4*3;
          ctx.moveTo(x+r*dx,cy+r*dy);
          ctx.lineTo(x+end*dx,cy+end*dy);
        }
        ctx.stroke();
      }
      tag(labels[e.cue]+(e.amount?'  −'+e.amount:''),x,cy-34-(this.reduced?0:e.age*55)-i*33,e.color,16);
    }
    ctx.restore();
  }
}
