import { floorAt } from './fields';
import * as T from 'three';
import { Combat, distance } from './combat';
import { arrows, Cue, Impact, opposite } from './exchange';
import { signal } from './signals';

const labels:Record<Cue,string>={
  swing:'', miss:'落空', hit:'命中', counter:'反击命中', deflect:'对手格挡',
  parry:'精准格挡', block:'格挡成功', glance:'盾挡 · 擦伤', break:'破防',
  hurt:'受击', exposed:'侧后受击', wrong:'防向错误', shot:'远射受击', tired:'体力不足',
};
const gold='#ffda87', jade='#82f2d8', red='#ff9072', ivory='#fff4db', ink='#131c20e8';

export class DuelHud {
  reduced=window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  private bursts:(Impact & {age:number;color:string})[]=[];
  private pulse=0;
  private blackout=0;
  private axis=0;
  sideShake=0;
  hidden=false;

  accept(event:Impact) {
    const k=event.cue;
    if(k==='swing') { signal('swish',event.power); return; }
    const success=k==='parry' || k==='counter';
    const block=k==='block' || k==='deflect' || k==='glance';
    const quiet=k==='miss' || k==='tired';
    const color=success?gold:block?jade:k==='hit'||quiet?ivory:red;
    if(event.ambient && this.bursts.length>=3) return;
    this.bursts.push({...event,age:0,color});
    if(this.bursts.length>5) this.bursts.shift();
    if(quiet) return;
    const surface=event.result?.surface;
    signal(surface==='steel'?'clang':surface??'impact',event.power,event.ambient);
    if(k==='parry'||k==='break') signal(k==='parry'?'parry':'fracture',event.power,event.ambient);
    if(event.ambient || this.reduced || this.blackout>0) return;
    if(event.power>1.18 && !block && k!=='break') signal('fracture',event.power*.51);
    this.axis=event.side;
    this.pulse=Math.max(this.pulse,Math.min(1.26,event.power*(block?.61:.84)));
    this.blackout=.075;
  }

  update(dt:number,time:number) {
    this.blackout=Math.max(0,this.blackout-dt);
    this.pulse=Math.max(0,this.pulse-dt*4.3);
    for(const e of this.bursts) e.age+=dt;
    this.bursts=this.bursts.filter(e=>e.age<.76);
    this.sideShake=this.reduced?0:this.axis*this.pulse**2*.078*Math.cos(time*91);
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
    if(!this.hidden) {
    const incoming=c.threat(true)??c.threat();
    if(c.lock?.active && !c.sparring) {
      const t=c.lock,p=new T.Vector3(t.x,floorAt(c.field,t.x,t.z)+(t.mounted?3.82:2.97),t.z).project(camera);
      if(p.z<1 && p.z> -1) {
        const x=(1+p.x)*mid,y=(1-p.y)*b*.5;
        ctx.strokeStyle=gold;
        ctx.lineWidth=2;
        ctx.beginPath();ctx.moveTo(x-9,y);ctx.lineTo(x,y+7);ctx.lineTo(x+9,y);ctx.stroke();
        ctx.fillStyle=ink;ctx.fillRect(x-30,y-10,60,5);
        ctx.fillStyle=jade;ctx.fillRect(x-30,y-10,.6*t.stamina,5);
        ctx.fillStyle='#6b4838';ctx.fillRect(x-30,y-4,60,3);
        ctx.fillStyle=gold;ctx.fillRect(x-30,y-4,60*t.posture/t.maxPosture,3);
      }
    }
    const y=b-(c.siege?157:68);
    const foe=c.sparring?c.enemies[0]:c.lock;
    let last:typeof this.bursts[number]|undefined;
    for(const e of this.bursts) if(!e.ambient && e.age<.53) last=e;
    let hint='',color=ivory,progress=0;
    if(!h.hp || c.victory) {
      hint=h.hp?'胜利':'败退';
      color=h.hp?gold:red;
    } else if(m.counter>0) {
      hint='精准格挡　左键反击';
      color=gold;
      progress=m.counter/.62;
    } else if(m.stage==='stagger') {
      hint=m.reaction==='break'?'破防 · 失衡':'失衡';
      color=red;
      progress=1-m.progress;
    } else if(incoming) {
      const a=incoming.motion, dir=opposite[a.dir];
      const d=distance(h,incoming);
      const front=((incoming.x-h.x)*Math.sin(h.yaw)-(incoming.z-h.z)*Math.cos(h.yaw))>d*(h.heavy?.1:.36);
      const ready=front && m.guarding && m.dir===dir;
      const heavy=a.charge>=.85;
      const timely=ready && m.guardAge<=.2;
      const soon=a.stage==='active'||a.duration-a.elapsed<.11;
      color=timely?jade:soon?gold:red;
      hint=!front?'侧后方来袭':heavy?'重击 · 精准防守  '+arrows[dir]:
        ready?'已防  '+arrows[dir]:'防守  '+arrows[dir];
      progress=a.stage==='active'?1:a.progress;
    } else if(m.stage==='windup') {
      hint=(m.charge>=.85?'可破防':m.progress===1?'蓄力':'准备')+'  '+arrows[m.dir];
      if(foe?.motion.guarding && foe.motion.dir===opposite[m.dir] && m.charge<.85)
        hint='对手已防 · 变向或蓄力';
      progress=m.charge;
      color=gold;
    } else if(foe?.active && (foe.motion.stage==='stagger' || (foe.motion.stage==='recover' && !foe.motion.contact))) {
      hint=foe.motion.stage==='stagger'?(foe.motion.reaction==='break'?'破防 · 趁势追击':'对手失衡'):'对手落空';
      color=jade;
      progress=1-foe.motion.progress;
    } else if(last) {
      const soak=last.result?.absorbed;
      hint=labels[last.cue]+(last.amount?'   −'+last.amount:'')+(soak?'   甲抵 '+soak:'');
      color=last.color;
    } else if(h.stamina<14) {
      hint='体力不足 · 松开防守';
      color=red;
    } else if(m.guarding) {
      hint='防守  '+arrows[m.dir];
      color=jade;
    }
    if(hint) {
      tag(hint,mid,y,color,17,244);
      if(progress>0) {
        ctx.fillStyle=color;
        ctx.fillRect(mid-122,y+10,244*progress,3);
      }
    }
    }
    for(const [i,e] of this.bursts.entries()) {
      const p=new T.Vector3(e.x,e.height+floorAt(c.field,e.x,e.z),e.z).project(camera);
      const visible=p.z<1 && p.z> -1 && Math.abs(p.x)<.88 && Math.abs(p.y)<.85;
      if(e.ambient && !visible) continue;
      const x=visible?(1+p.x)*mid:mid, cy=visible?(1-p.y)*b/2:b*.54;
      ctx.globalAlpha=Math.min(1,(.76-e.age)*4);
      if(!this.reduced && visible && e.age<.21 && e.cue!=='miss' && e.cue!=='tired') {
        const r=(e.age*210+6)*e.power*(e.ambient?.55:1);
        const surface=e.result?.surface;
        const soft=surface==='cloth'||surface==='hide'||surface==='shield';
        if(soft) {
          ctx.fillStyle=surface==='cloth'?'#edcf9e':surface==='shield'?'#cc873d':'#915635';
          ctx.globalAlpha=1-e.age/.21;
          for(let j=0;j<8;j++) {
            const size=surface==='cloth'?6+e.age*23:3;
            const px=x+Math.cos(j*5)*r*.68,py=cy+Math.sin(j*5)*r*.6+420*e.age**2;
            if(surface==='cloth') {
              ctx.globalAlpha*=.77;
              ctx.beginPath();ctx.arc(px,py,size,0,Math.PI*2);ctx.fill();
            } else ctx.fillRect(px,py,size,surface==='shield'?8:4);
          }
          continue;
        }
        ctx.strokeStyle=surface==='iron'?'#d7f6ff':surface==='armor'?'#fff4b3':'#ffbb50';
        ctx.lineWidth=2.6*(1-e.age/.21);
        ctx.beginPath();
        for(let n=0;n<Math.round(10*e.power);n++) {
          const a=n*2.399+i*3, dx=Math.cos(a)-.39*e.side, dy=Math.sin(a)+e.age*2;
          const end=r+9+n%4*3;
          ctx.moveTo(x+r*dx,cy+r*dy);
          ctx.lineTo(x+end*dx,cy+end*dy);
        }
        ctx.stroke();
      }
    }
    ctx.restore();
  }
}
