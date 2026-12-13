import { placement, shapes } from './formation';
import type { Point } from './combat';
import { edge, Field, fieldNames, floorAt, constrain } from './fields';
import * as T from 'three';
import { Combat, nearest, distance } from './combat';
import { DuelHud } from './duelHud';
import { Atlas } from './atlas';
import { Parts } from './models';
import { valley } from './valley';
import { standards, objectiveHud } from './standards';
import { muted, signal } from './signals';
import { units } from '../rules/campaign';
import { officer } from '../rules/officers';

const orders = { hold:'坚守', charge:'冲锋', follow:'跟随' };
export class BattleView {
  private renderer = new T.WebGLRenderer({ antialias:true, powerPreference:'high-performance' });
  private scene = new T.Scene();
  private environment: ReturnType<typeof valley>;
  private mapCamera = new T.OrthographicCamera(-60,60,60,-60,.1,400);
  overhead = false;
  menu?:'F1'|'F2';
  private drag?:{start:Point;end:Point};
  private warning='';
  duel = new DuelHud();
  private rallyPoint?: {x:number;z:number};
  private crowd = new Atlas(this.scene,1100);
  private camera = new T.PerspectiveCamera(57,1,.08,400);
  private parts = new Parts(this.scene,2600);
  private overlay = document.createElement('canvas');
  private ctx = this.overlay.getContext('2d')!;
  private width = 0;
  private height = 0;
  private time = 0;
  zoom = 6.7;
  pitch = .31;

  constructor(field:Field) {
    this.environment = valley(this.scene,field);
    this.mapCamera.position.set(0,46,0);
    this.mapCamera.up.set(0,0,-1);
    this.mapCamera.lookAt(0,0,0);
    this.renderer.setPixelRatio(Math.min(window.devicePixelRatio,1.5));
    for (const canvas of [this.renderer.domElement,this.overlay]) {
      canvas.style.cssText='position:fixed;inset:0;width:100%;height:100%;z-index:10;cursor:crosshair';
      document.body.append(canvas);
    }
  }

  clearRally() { this.rallyPoint=undefined; }

  cancelDrag() { this.drag=undefined; this.warning=''; }

  private project(x:number,y:number) {
    return {x:(x/this.width*2-1)*this.mapCamera.right,z:(y/this.height*2-1)*this.mapCamera.top};
  }

  begin(x:number,y:number) {
    const start=this.project(x,y);
    this.warning='';
    this.drag={start,end:start};
  }

  dragTo(x:number,y:number) {
    if(this.drag) this.drag.end=this.project(x,y);
  }

  private valid(c:Combat,p:Point) {
    if(Math.max(Math.abs(p.x),Math.abs(p.z))>edge-1 || (c.siege && !c.siege.open && p.z<4)) return false;
    const test={...p};
    constrain(c.field,c.obstacles,test,.4);
    return distance(test,p)<.001;
  }

  place(c:Combat,x:number,y:number) {
    if(!this.drag) return;
    const {point,yaw,width}=placement(this.drag.start,this.project(x,y));
    this.cancelDrag();
    if(!c.selected().length) {this.warning='所选部队无人可调';return;}
    if(!this.valid(c,point)) {this.warning='此处无法列阵，请选择可通行的地面';return;}
    this.rallyPoint=point;
    c.rally(point,yaw,width);
    signal('command');
  }

  render(c: Combat,dt: number, paused: boolean) {
    if (this.width!==innerWidth || this.height!==innerHeight) {
      this.width=innerWidth;
      this.height=innerHeight;
      this.camera.aspect=this.width/this.height;
      this.camera.updateProjectionMatrix();
      const aspect=this.width/this.height;
      this.mapCamera.top=(edge+20)/Math.min(aspect,1);
      this.mapCamera.bottom=-this.mapCamera.top;
      this.mapCamera.right=this.mapCamera.top*aspect;
      this.mapCamera.left=-this.mapCamera.right;
      this.mapCamera.updateProjectionMatrix();
      this.renderer.setSize(this.width,this.height,false);
      this.overlay.width=this.width;
      this.overlay.height=this.height;
    }
    const elevation=(x:number,z:number)=>floorAt(c.field,x,z);
    this.time+=dt;
    const h=c.hero;
    const sin=Math.sin(h.yaw),cos=Math.cos(h.yaw);
    const y=elevation(h.x,h.z)+2.35;
    const r=this.zoom*Math.cos(this.pitch);
    const shake=this.duel.update(dt,this.time);
    this.camera.position.set(h.x-sin*r+.68*cos,y+Math.sin(this.pitch)*this.zoom+shake,h.z+cos*r+.68*sin);
    // Keep the player visible when the camera backs into a building or tree.
    const eye=this.camera.position;
    const dx=eye.x-h.x,dz=eye.z-h.z, length=dx*dx+dz*dz;
    let fraction=1;
    for(const b of c.obstacles) {
      const x=b.x-h.x,z=b.z-h.z;
      const t=(dx*x+dz*z)/length;
      if(t<=0) continue;
      const gap=(b.radius+.23)**2-((x-dx*t)**2+(z-dz*t)**2);
      if(gap>0) fraction=Math.min(fraction,Math.max(.08,t-Math.sqrt(gap/length)));
    }
    eye.x=h.x+fraction*dx;
    eye.z=h.z+fraction*dz;
    eye.y=Math.max(elevation(eye.x,eye.z)+.65,y+(eye.y-y)*fraction);
    this.camera.lookAt(h.x+sin*4,y-.62,h.z-cos*4);
    const siege=c.siege;
    if(siege) {
      // Shorten the boom if the wall blocks the camera, and keep it below the lintel.
      const eye=this.camera.position;
      if(!siege.clear(h,eye,.1)) {
        let lo=0,hi=1;
        for(let i=0;i<8;i++) {
          const t=(lo+hi)/2;
          if(siege.clear(h,{x:h.x+t*(eye.x-h.x),z:h.z+t*(eye.z-h.z)},.1)) lo=t;
          else hi=t;
        }
        eye.x=h.x+(eye.x-h.x)*lo;
        eye.z=h.z+(eye.z-h.z)*lo;
      }
      if(Math.abs(eye.z)<3.6 || Math.abs(h.z)<3.6) eye.y=Math.min(eye.y,5.3);
      this.camera.lookAt(h.x+sin*4,y-.62,h.z-cos*4);
    }
    const lens=this.overhead?this.mapCamera:this.camera;
    this.environment.update(eye.x,eye.z,this.overhead);
    this.environment.sky.position.copy(lens.position);
    this.parts.reset();
    this.crowd.reset();
    if(siege) standards(siege,this.crowd,this.parts,this.time);
    if(this.rallyPoint && c.command==='hold'){
      const {x,z}=this.rallyPoint;
      this.parts.origin(x,elevation(x,z),z);
      this.parts.part('barrel',0xffcb63,0,1.8,0,.07,3.6,.07);
      this.parts.part('box',0x36ddcd,.57,3,0,1.18,.73,.06);
    }
    for(const u of c.actors) {
      if (!u.active) continue;
      // Keep units behind the rider from filling the camera.
      const along=(u.x-h.x)*sin-(u.z-h.z)*cos;
      const across=(u.x-h.x)*cos+(u.z-h.z)*sin;
      if (!this.overhead && along<-.8 && along>-r-1 && Math.abs(across)<1.25) continue;
      const d=distance(h,u);
      if (!this.overhead && (along < -r-2 || Math.abs(across) > (along+r+5)*Math.max(1,this.camera.aspect))) continue;
      const floor=elevation(u.x,u.z);
      const trail=!this.overhead && !this.duel.reduced && (u===h || (u.target===h && d<4));
      this.crowd.unit(u,floor,this.overhead?45:d,this.time,trail?this.parts:undefined,u===h?c.state.worn:undefined);
      this.parts.origin(u.x,floor,u.z,u.yaw);
      this.parts.part('round',0x54472d,0,.018,0,u.mounted?1.53:1,.042,u.mounted?2.55:.84);
      if (!this.overhead && u!==h && d<23) {
        const top=u.mounted?3.45:2.53;
        const color=u.ally?0x65ddd3:0xff7249;
        this.parts.part('peak',color,0,top,0,.22,.23,.22,Math.PI);
        if (u.hp<u.max) {
          this.parts.origin(u.x,floor,u.z,h.yaw);
          this.parts.part('box',color,0,top+.19,0,.84*u.hp/u.max,.05,.06);
        }
      }
    }
    for(const {start,end,t} of c.shots) {
      const x=start.x+(end.x-start.x)*t, z=start.z+(end.z-start.z)*t;
      this.parts.origin(x,elevation(x,z)+1.4+5*t*(1-t),z,Math.atan2(end.x-start.x,start.z-end.z));
      this.parts.part('box',0xffdc80,0,0,0,.055,.055,1.25,Math.atan2(5-10*t,distance(start,end)));
    }
    this.parts.flush();
    this.crowd.flush();
    this.renderer.render(this.scene,lens);
    this.hud(c,paused);
  }

  private hud(c: Combat,paused: boolean) {
    const ctx=this.ctx, h=c.hero;
    const scale=Math.min(this.width/1180,this.height/640,1.45);
    const w=this.width/scale,b=this.height/scale;
    ctx.setTransform(scale,0,0,scale,0,0);
    ctx.clearRect(0,0,w,b);
    const gold='#f2cc83', ink='rgba(20,25,23,.87)';
    function rect(x:number,y:number,width:number,height:number,color:string) {
      ctx.fillStyle=color;
      ctx.fillRect(x,y,width,height);
    }
    function text(str:string,x:number,y:number,size=16,color='#fff1d0') {
      ctx.fillStyle=color;
      ctx.font='bold '+size+'px "Microsoft YaHei",sans-serif';
      ctx.fillText(str,x,y);
    }
    if (h.flash && !this.duel.reduced) {
      ctx.strokeStyle='rgba(185,36,17,'+h.flash*4+')';
      ctx.lineWidth=50;
      ctx.strokeRect(0,0,w,b);
    }
    rect(22,22,294,98,ink);
    rect(22,22,3,98,gold);
    text(officer(c.state.player.name).name+'  /  '+c.state.player.name,40,51,19,gold);
    text(h.hp+' / '+h.max,218,51,15);
    rect(40,64,254,10,'#472a29');
    rect(40,64,254*h.hp/h.max,10,'#cd5442');
    text('体力',40,102,13);
    rect(82,92,212,6,'#575247');
    rect(82,92,212*c.stamina/100,6,gold);
    const team=c.selected();
    const status=!team.length?'无兵':team.some(u=>u.command!==c.command)?'分令':orders[c.command];
    if(c.sparring) {
      const tutor=c.enemies[0];
      rect(w/2-184,22,368,88,ink);
      text('校场教头',w/2-162,49,17,gold);
      text(tutor.hp+' / '+tutor.max,w/2+82,49,16);
      rect(w/2-162,59,324,6,'#482a25');
      rect(w/2-162,59,324*tutor.hp/tutor.max,6,'#e26e55');
      text('格挡 '+c.blocks+'　　精准 '+c.parries+'　　反击 '+c.counters,w/2-115,93,16,'#82f2d8');
      rect(22,128,294,39,ink);
      text(h.heavy?'重甲持盾 · 错向消耗更多体力':'轻装 · 对准方向挡下来袭',38,154,15,gold);
    } else {
    const friends=c.allies.filter(f=>f.active).length;
    const enemies=c.enemies.filter(f=>f.active).length;
    rect(w/2-196,22,392,60,ink);
    text('我军 '+friends,w/2-178,50,18,'#77dbcd');
    text(status,w/2-20,50,18,gold);
    text(c.enemy.name+' '+enemies,w/2+72,50,16,'#ff9c80');
    rect(w/2-177,63,354,4,'#cd5442');
    rect(w/2-177,63,354*friends/Math.max(1,friends+enemies),4,'#43b4aa');
    rect(22,128,294,39,ink);
    text('士气 '+Math.ceil(c.morale)+'　'+(c.group==='all'?'全军':units[c.group].name)+' · '+status+'　'+(c.blocked?'格挡成功':h.motion.guarding?'防守中':h.mounted?'骑乘':'步行'),34,154,15,gold);
    rect(22,169,294,35,ink);
    const shape=team.length?team.some(u=>u.shape!==team[0].shape)?'混阵':shapes[team[0].shape]:'待命';
    text(shape+'  '+team.length+' 人',36,192,14,'#7ce1d3');
    if(h.mounted) text('马力 '+Math.round(h.mount.energy)+'   '+Math.abs(c.speed).toFixed(1)+' 米/秒',157,192,14,h.mount.tired?'#ff9266':gold);
    rect(w/2-126,83,252,29,ink);
    text(fieldNames[c.field]+' · '+c.tactic+'　士气 '+Math.ceil(c.enemyMorale),w/2-108,104,15);
    }
    const closest=nearest(h,c.enemies);
    const mx=w-105,my=104;
    ctx.beginPath();ctx.arc(mx,my,82,0,Math.PI*2);ctx.fillStyle=ink;ctx.fill();
    ctx.lineWidth=1;ctx.strokeStyle=gold;ctx.stroke();
    ctx.fillStyle='#f0dc9920';ctx.beginPath();ctx.moveTo(mx,my);ctx.arc(mx,my,80,-2.15,-.99);ctx.fill();
    for(const u of c.actors) {
      if (!u.active || u===h) continue;
      const x=u.x-h.x,z=u.z-h.z;
      const k=Math.min(1.48,76/Math.max(1,distance(h,u)));
      rect(mx+k*(x*Math.cos(h.yaw)+z*Math.sin(h.yaw))-2,my+k*(z*Math.cos(h.yaw)-x*Math.sin(h.yaw))-2,
        5,5,u.ally?'#7df4df':'#ff8263');
    }
    rect(mx-3,my-3,6,6,gold);
    if (closest) {
      rect(mx-77,my+88,154,30,ink);
      text('最近敌军  '+distance(h,closest).toFixed(1)+' 米',mx-64,my+109,14);
    }
    if(this.overhead) {
      const counts=new Map<string,number>();
      for(const u of c.allies) {
        if(!u.active || (c.group!=='all' && u.branch!==c.group)) continue;
        const action=u.brain.intent;
        counts.set(action,(counts.get(action)??0)+1);
      }
      if(counts.size) {
        rect(22,212,154,40+counts.size*24,ink);
        text('所选部队动态',38,237,15,gold);
        let y=263;
        for(const [name,count] of counts) {
          text(name,38,y,14);
          text(String(count),122,y,14,'#82e3cc');
          y+=24;
        }
      }
      const unit=b/(2*this.mapCamera.top);
      if(this.drag && team.length) {
        const {point,yaw,width}=placement(this.drag.start,this.drag.end);
        const color=this.valid(c,point)?gold:'#ff6042';
        for(const p of c.positions(team,point,yaw,width,team[0].shape)) {
          rect(w/2+p.x*unit-1.5,b/2+p.z*unit-1.5,3,3,color);
        }
        const x=w/2+point.x*unit,y=b/2+point.z*unit;
        ctx.save();ctx.translate(x,y);ctx.rotate(yaw);ctx.fillStyle=color;
        ctx.beginPath();ctx.moveTo(0,-24);ctx.lineTo(-6,-10);ctx.lineTo(6,-10);ctx.fill();ctx.restore();
      }
      if(this.warning) text(this.warning,w/2-125,b-66,15,gold);
      ctx.lineWidth=1.5;
      ctx.strokeStyle='#ffebbd99';
      ctx.strokeRect(w/2-unit*edge,b/2-unit*edge,2*edge*unit,2*edge*unit);
      for(const u of c.actors) {
        if(!u.active) continue;
        const size=u===c.hero?10:4;
        rect(w/2+u.x*unit-size/2,b/2+u.z*unit-size/2,size,size,u===c.hero?gold:u.ally?'#75fff1':'#ff6555');
      }
      if(this.rallyPoint && c.command==='hold'){
        ctx.beginPath();
        ctx.arc(w/2+this.rallyPoint.x*unit,b/2+this.rallyPoint.z*unit,10,0,Math.PI*2);
        ctx.strokeStyle=gold;
        ctx.stroke();
      }
    } else {
    ctx.strokeStyle=c.hit?'#ffcc5a':'#fffbea';
    ctx.lineWidth=2;
    ctx.beginPath();ctx.arc(w/2,b*.5,c.hit?11:4,0,Math.PI*2);ctx.stroke();
    this.duel.draw(ctx,c,this.camera,w,b);
    }
    if(c.siege) objectiveHud(ctx,this.overhead?this.mapCamera:this.camera,c.siege,w,b,this.overhead);
    if(this.menu) {
      rect(w/2-264,b-146,528,84,ink);
      text((this.menu==='F1'?'军令':'阵型')+'  ·  '+team.length+' 人     战场减速     Esc 取消',w/2-240,b-116,16,gold);
      text(this.menu==='F1'?'1 冲锋　2 跟随　3 原地守　4 指定位置　5 主将处集结':'1 横阵　2 锥阵　3 方阵　4 散阵　·　跟随中保持跟随',w/2-240,b-83,16);
    }
    rect(0,b-48,w,48,ink);
    text(this.overhead
      ? '左键点地坚守 / 拖出阵线　右键取消　0 全军 4 步 5 骑 6 弓　F1 军令　F2 变阵　1/2/3 冲跟守　V 返回　P 暂停　Esc 撤军'
      : c.sparring
        ? '左键轻点或按住选向　右键 / 空格格挡　精准后左键反击　WASD 移动　右拖 / QE 转向　P 暂停　Esc 离开'
        : 'WASD 移动　QE 转向　F 上下马　Shift 冲刺　左击右挡　Tab 选队　0 全 4 步 5 骑 6 弓　1/2/3 冲跟守　F1 军令　F2 变阵　V 俯瞰　P 暂停　Esc 撤军',16,b-18,13);
    text(this.duel.reduced?'H 恢复震动':'H 减弱动效',w-188,b-18,13,gold);
    text(muted?'N 开声音':'N 静音',w-88,b-18,13,gold);
    if(paused) {
      rect(0,0,w,b,'#10161299');
      text('战场暂停　·　按 P 继续',w/2-142,b/2,24,gold);
    }
  }

  dispose() {
    this.crowd.dispose();
    this.environment.landscape.dispose();
    this.scene.traverse(node=>{
      if (!(node instanceof T.Mesh)) return;
      if (node instanceof T.InstancedMesh) node.dispose();
      node.geometry.dispose();
      node.material.dispose();
    });
    this.renderer.dispose();
    this.renderer.forceContextLoss();
    this.renderer.domElement.remove();
    this.overlay.remove();
  }
}
