import { Footfalls } from './dust';
import { rush } from './signals';
import { placement, shapes } from './formation';
import type { Point } from './combat';
import { edge, Field, fieldNames, floorAt, constrain } from './fields';
import * as T from 'three';
import { Combat, distance } from './combat';
import { DuelHud } from './duelHud';
import { Atlas } from './atlas';
import { Parts } from './models';
import { valley } from './valley';
import { configureRendererRealism, createBattleEnvironment } from './realism';
import { standards, objectiveHud } from './standards';
import { muted, signal } from './signals';
import { units } from '../rules/campaign';
import { officer } from '../rules/officers';
import { BatSystem, officerSkin, type GeneralSkin } from '../bat/batMesh';
import {
  FpsGuard,
  QUALITY_ORDER,
  QUALITY_PRESETS,
  detectGpuInfo,
  loadGraphicsSettings,
  saveGraphicsSettings,
  type GraphicsSettings,
  type QualityTier,
} from '../rules/graphics';

const orders = { hold:'坚守', charge:'冲锋', follow:'跟随' };
const heroTransform = new T.Object3D();
export class BattleView {
  private renderer = new T.WebGLRenderer({ antialias:true, powerPreference:'high-performance' });
  private scene = new T.Scene();
  private envTex: T.Texture;
  private environment: ReturnType<typeof valley>;
  private mapCamera = new T.OrthographicCamera(-60,60,60,-60,.1,400);
  overhead = false;
  footfalls=new Footfalls();
  looking=false;
  orbit=0;
  private sway=0;
  private swayRate=0;
  menu?:'F1'|'F2';
  private drag?:{start:Point;end:Point};
  private warning='';
  duel = new DuelHud();
  private rallyPoint?: {x:number;z:number};
  private crowd = new Atlas(this.scene,1100);
  private bat = new BatSystem();
  private heroSkin: GeneralSkin;
  private graphics: GraphicsSettings;
  private fpsGuard = new FpsGuard();
  private qualityToast = '';
  private qualityToastUntil = 0;
  private camera = new T.PerspectiveCamera(57,1,.08,400);
  private parts = new Parts(this.scene,2600);
  private overlay = document.createElement('canvas');
  private ctx = this.overlay.getContext('2d')!;
  private width = 0;
  private height = 0;
  private time = 0;
  zoom = 6.7;
  pitch = .31;

  constructor(field:Field, playerArmy = '中原义勇') {
    this.heroSkin = officerSkin(playerArmy);
    configureRendererRealism(this.renderer, 1.04);
    this.envTex = createBattleEnvironment(this.renderer, false);
    this.scene.environment = this.envTex;
    this.scene.environmentIntensity = 0.95;
    this.environment = valley(this.scene,field,this.renderer.capabilities.getMaxAnisotropy());
    // Subtle cool sky fill light from opposite side for sculpted 3D relief
    const fill = new T.DirectionalLight(0x8fb8e4, 0.48);
    fill.position.set(34, 20, 38);
    this.scene.add(fill);
    this.mapCamera.position.set(0,46,0);
    this.mapCamera.up.set(0,0,-1);
    this.mapCamera.lookAt(0,0,0);
    const gpu = detectGpuInfo(this.renderer.getContext());
    this.graphics = loadGraphicsSettings(gpu.recommended);
    this.applyQuality(1.0);
    // Async load GPU BAT general skin; falls back gracefully to Atlas during load or offline file://
    void this.bat.load('./bat', this.scene, 8, [this.heroSkin]).then(() => {
      this.applyQuality(this.fpsGuard.scale);
    }).catch(() => {
      // Keep Atlas fallback cleanly when ./bat is unavailable (e.g. offline single-file HTML)
    });
    for (const canvas of [this.renderer.domElement,this.overlay]) {
      canvas.style.cssText='position:fixed;inset:0;width:100%;height:100%;z-index:10;cursor:crosshair';
      document.body.append(canvas);
    }
  }

  get qualityTier(): QualityTier { return this.graphics.tier; }

  get qualityLabel(): string { return QUALITY_PRESETS[this.graphics.tier].label; }

  cycleQuality(): string {
    const idx = QUALITY_ORDER.indexOf(this.graphics.tier);
    this.graphics.tier = QUALITY_ORDER[(idx + 1) % QUALITY_ORDER.length];
    this.fpsGuard.scale = 1.0;
    saveGraphicsSettings(this.graphics);
    this.applyQuality(1.0);
    const p = QUALITY_PRESETS[this.graphics.tier];
    this.qualityToast = `画质已切换：${p.label}（${p.desc}）`;
    this.qualityToastUntil = this.time + 2.8;
    return p.label;
  }

  private applyQuality(drsScale: number) {
    const preset = QUALITY_PRESETS[this.graphics.tier];
    const dpr = Math.max(0.65, Math.min(window.devicePixelRatio || 1, preset.pixelRatioMax) * drsScale);
    this.renderer.setPixelRatio(dpr);
    if (this.width > 0 && this.height > 0) this.renderer.setSize(this.width, this.height, false);
    this.crowd.lodDistance = preset.lodDistance * drsScale;
    this.crowd.maxLod0 = Math.max(16, Math.round(preset.maxLod0Count * drsScale));
    this.environment.setFoliage(Math.min(1, preset.foliageDensity * drsScale));
    // Real-time PCF sun shadows scale with quality preset (off on low, 1024 on medium, 2048 on high/ultra)
    const shadowsOn = preset.shadowMapSize > 0;
    this.renderer.shadowMap.enabled = shadowsOn;
    const sun = this.environment.sun;
    sun.castShadow = shadowsOn;
    if (shadowsOn) {
      if (sun.shadow.mapSize.width !== preset.shadowMapSize) {
        sun.shadow.mapSize.set(preset.shadowMapSize, preset.shadowMapSize);
        sun.shadow.map?.dispose();
        sun.shadow.map = null;
      }
      const sr = Math.max(18, Math.min(48, preset.shadowRange));
      sun.shadow.camera.left = -sr;
      sun.shadow.camera.right = sr;
      sun.shadow.camera.top = sr;
      sun.shadow.camera.bottom = -sr;
      sun.shadow.camera.updateProjectionMatrix();
    }
    if (this.bat.ready) {
      this.bat.applyQuality(preset, this.renderer.capabilities.getMaxAnisotropy());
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
    if(!paused && dt > 0.0005) {
      const drs = this.fpsGuard.update(dt, this.graphics.autoFpsGuard);
      if(drs.changed) this.applyQuality(this.fpsGuard.scale);
    }
    const h=c.hero;
    if(!this.looking) this.orbit*=Math.exp(-9*dt);
    const yaw=h.yaw+this.orbit;
    const sin=Math.sin(yaw),cos=Math.cos(yaw);
    const speed=h.mounted && !this.overhead && !paused?Math.abs(h.mount.speed):0;
    rush(speed);
    const target=this.duel.reduced?0:Math.max(0,(speed-5)/12);
    this.swayRate+=((target-this.sway)*62-this.swayRate*14)*dt;
    this.sway+=this.swayRate*dt;
    if(this.duel.reduced) this.sway=this.swayRate=0;
    const fov=57+this.sway*8;
    if(Math.abs(this.camera.fov-fov)>.01) {
      this.camera.fov=fov;
      this.camera.updateProjectionMatrix();
    }
    const y=elevation(h.x,h.z)+2.35+(h.mounted?.53:0);
    const r=(this.zoom+this.sway*.82)*Math.cos(this.pitch);
    const shake=this.duel.update(dt,this.time);
    const shoulder=(c.sparring?1.65:.82)+this.duel.sideShake;
    this.camera.position.set(h.x-sin*r+shoulder*cos,y+Math.sin(this.pitch)*this.zoom+shake,h.z+cos*r+shoulder*sin);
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
    this.environment.update(eye.x,eye.z,this.overhead,h.x,h.z,this.duel.reduced?0:speed);
    this.environment.sky.position.copy(lens.position);
    this.parts.reset();
    this.crowd.reset();
    if(this.bat.ready) this.bat.resetAll();
    const useBatHero = this.bat.hasSkin(this.heroSkin);
    if(siege) standards(siege,this.crowd,this.parts,this.time);
    if(this.rallyPoint && c.command==='hold'){
      const {x,z}=this.rallyPoint;
      this.parts.origin(x,elevation(x,z),z);
      this.parts.part('barrel',0xffcb63,0,1.8,0,.07,3.6,.07);
      this.parts.part('box',0x36ddcd,.57,3,0,1.18,.73,.06);
    }
    for(const u of c.actors) {
      if (!u.active && (u.escaped || u.fall>=1.6)) continue;
      // Keep units behind the rider from filling the camera.
      const along=(u.x-h.x)*sin-(u.z-h.z)*cos;
      const across=(u.x-h.x)*cos+(u.z-h.z)*sin;
      if (!this.overhead && along<-.8 && along>-r-1 && Math.abs(across)<1.25) continue;
      const d=distance(h,u);
      if (!this.overhead && (along < -r-2 || Math.abs(across) > (along+r+5)*Math.max(1,this.camera.aspect))) continue;
      const floor=elevation(u.x,u.z)-Math.max(0,u.fall-1.14)*3;
      const trail=!this.overhead && !this.duel.reduced && (u===h || (u.active && d<6));
      const isBatHero = u===h && useBatHero;
      const pose = this.crowd.unit(u,floor,this.overhead?45:d,this.time,trail?this.parts:undefined,u===h?c.state.worn:undefined,isBatHero);
      if(isBatHero) {
        const m = u.mounted && !pose.dead ? u.mount : undefined;
        const heading = m ? m.yaw : u.yaw;
        let hx = u.x, hz = u.z;
        if(m) {
          const sx = m.seatX - m.roll * 1.62, sz = m.seatZ + m.pitch * 1.62;
          hx += Math.cos(heading) * sx - Math.sin(heading) * sz;
          hz += Math.sin(heading) * sx + Math.cos(heading) * sz;
        }
        const rideClip = this.bat.manifest.clips.ride_legs;
        const isCombatAction = pose.frame !== pose.cycle && !pose.dead;
        let upperFrame = pose.frame, upperNext = pose.next;
        let legFrame = -1, legNext = -1;
        if(u.mounted && !pose.dead && rideClip) {
          const local = ((pose.horseFrame % rideClip.count) + rideClip.count) % rideClip.count;
          legFrame = rideClip.start + local;
          legNext = rideClip.start + ((Math.floor(local) + 1) % rideClip.count);
          if(!isCombatAction) {
            // While riding without attacking, use poised mounted upper stance instead of foot-running arm swing!
            upperFrame = legFrame;
            upperNext = legNext;
          }
        } else if(pose.legs) {
          legFrame = pose.cycle;
          legNext = pose.step;
        }
        // Keep pelvis locked to exact saddle height (1.60m) both while riding and during horseback slashes
        const hy = pose.floor + (u.mounted ? (isCombatAction ? -0.05 : 0.06) : 0);
        heroTransform.position.set(hx, hy, hz);
        // BAT skins face +Z in glTF space whereas game Atlas faces -Z; rotate +PI to align!
        heroTransform.rotation.set(m ? -m.pitch : 0, -heading + Math.PI, m ? -m.roll : 0, 'YXZ');
        heroTransform.scale.setScalar(1);
        heroTransform.updateMatrix();
        this.bat.pushUnit(this.heroSkin, 0, heroTransform.matrix, upperFrame, upperNext, legFrame, legNext, true);
      }
      if(!u.active) continue;
      // Use real-time dynamic PCF shadow for the BAT hero when shadows are active; keep subtle contact oval for crowd
      if(!(isBatHero && this.renderer.shadowMap.enabled)) {
        this.parts.origin(u.x,floor,u.z,u.mounted?u.mount.yaw:u.yaw);
        this.parts.part('round',0x3d3322,0,.018,0,u.mounted?1.53:1,.042,u.mounted?2.55:.84);
      }
      if (!this.duel.hidden && !this.overhead && !c.sparring && u!==h && d<23) {
        this.parts.origin(u.x,floor,u.z,u.mounted?u.mount.yaw:u.yaw);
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
    this.footfalls.draw(this.parts,dt,!this.overhead&&!this.duel.reduced);
    this.parts.flush();
    this.crowd.flush();
    if(this.bat.ready) this.bat.flushAll();
    this.renderer.render(this.scene,lens);
    this.hud(c,paused);
  }

  private hud(c: Combat,paused: boolean) {
    const ctx=this.ctx, h=c.hero;
    const scale=Math.min(this.width/1180,this.height/640,1.45);
    const w=this.width/scale,b=this.height/scale;
    ctx.setTransform(scale,0,0,scale,0,0);
    ctx.clearRect(0,0,w,b);
    if(this.duel.hidden && !this.overhead && !this.menu && !paused) {
      this.duel.draw(ctx,c,this.camera,w,b);
      return;
    }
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
    const posture=(u:Combat['hero'],x:number,y:number,width:number)=>{
      if(u.settle<=0 && u.posture>.36*u.maxPosture && c.lock!==u) return;
      rect(x,y,width,4,'#6e4b34');
      rect(x,y,width*u.posture/u.maxPosture,4,u.posture<u.maxPosture*.36?'#ff9068':'#d5e7f5');
    };
    const team=c.selected();
    const mid=w/2;
    if(c.sparring) {
      const tutor=c.enemies[0];
      rect(mid-364,22,728,76,ink);
      const gauges=(x:number,name:string,unit:typeof h,color:string,reverse:boolean)=>{
        const hp=292*unit.hp/unit.max, energy=292*unit.stamina/100;
        text(name,x,48,17,color);
        text(unit.hp+' / '+unit.max,x+208,48,15);
        rect(x,59,292,9,'#513e35');
        rect(x+(reverse?292-hp:0),59,hp,9,color);
        posture(unit,x,85,292);
        rect(x,75,292,4,'#584f3d');
        rect(x+(reverse?292-energy:0),75,energy,4,gold);
      };
      gauges(mid-342,officer(c.state.player.name).name,h,'#72dfc9',true);
      gauges(mid+50,'校场教头',tutor,'#f38461',false);
      ctx.textAlign='center';
      text('切 磋',mid,55,16,gold);
      text(distance(h,tutor).toFixed(1)+' 米',mid,78,14);
      ctx.textAlign='left';
    } else {
      const command=c.command;
      const status=!team.length?'无兵':team.some(u=>u.command!==command)?'分令':orders[command];
      const shape=team.length?team.some(u=>u.shape!==team[0].shape)?'混阵':shapes[team[0].shape]:'待命';
      const group=c.group==='all'?'全军':units[c.group].name;
      rect(22,22,264,h.mounted?118:95,ink);
      text(officer(c.state.player.name).name,40,49,18,gold);
      text(h.hp+' / '+h.max,187,49,15);
      rect(40,60,228,8,'#503d34');
      rect(40,60,228*h.hp/h.max,8,'#71d9bc');
      posture(h,40,81,228);
      rect(40,73,228,4,'#534e3c');
      rect(40,73,228*c.stamina/100,4,gold);
      text(group+' '+team.length+'　'+shape+' · '+status+'　士气 '+Math.ceil(c.morale),40,101,14);
      if(h.mounted) {
        const gait={idle:'驻足',walk:'慢步',trot:'快步',canter:'跑步',charge:'疾驰',reverse:'倒退',brake:'制动',stumble:'失衡',flinch:'受惊',fall:'倒地'};
        text(gait[h.mount.gait]+'　马力 '+Math.round(h.mount.energy)+'　'+Math.abs(h.mount.speed).toFixed(1)+' 米/秒',40,126,14,h.mount.tired?'#ff9266':gold);
      }
      const friends=c.allies.filter(f=>f.active).length,enemies=c.enemies.filter(f=>f.active).length;
      rect(mid-168,22,336,55,ink);
      text('我军 '+friends,mid-150,49,16,'#77dbcd');
      text(fieldNames[c.field],mid-33,49,15,gold);
      text('敌军 '+enemies,mid+76,49,16,'#ff9c80');
      rect(mid-150,61,300,4,'#cd5442');
      rect(mid-150,61,300*friends/Math.max(1,friends+enemies),4,'#43b4aa');
      if(!this.overhead) {
        const mx=w-94,my=91;
        ctx.beginPath();ctx.arc(mx,my,66,0,Math.PI*2);ctx.fillStyle=ink;ctx.fill();
        ctx.lineWidth=1;ctx.strokeStyle=gold;ctx.stroke();
        ctx.fillStyle='#f0dc9920';ctx.beginPath();ctx.moveTo(mx,my);ctx.arc(mx,my,65,-2.15,-.99);ctx.fill();
        const sin=Math.sin(h.yaw),cos=Math.cos(h.yaw);
        for(const u of c.actors) {
          if(!u.active||u===h) continue;
          const x=u.x-h.x,z=u.z-h.z;
          const k=Math.min(1.35,60/Math.max(1,distance(h,u)));
          rect(mx+k*(x*cos+z*sin)-2,my+k*(z*cos-x*sin)-2,4,4,u.ally?'#7df4df':'#ff8263');
        }
        rect(mx-3,my-3,6,6,gold);
      } else {
        rect(w-222,22,200,44,ink);
        text(c.tactic+'　敌士气 '+Math.ceil(c.enemyMorale),w-205,50,15);
      }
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
    if(!c.sparring) {
    ctx.strokeStyle=c.hit?'#ffcc5a':'#fffbea';
    ctx.lineWidth=2;
    ctx.beginPath();ctx.arc(w/2,b*.5,c.hit?11:4,0,Math.PI*2);ctx.stroke();
    }
    if(!this.menu && !paused) this.duel.draw(ctx,c,this.camera,w,b);
    }
    if(c.siege && !this.menu) objectiveHud(ctx,this.overhead?this.mapCamera:this.camera,c.siege,w,b,this.overhead);
    if(this.menu) {
      rect(w/2-264,b-146,528,84,ink);
      text((this.menu==='F1'?'军令':'阵型')+'  ·  '+team.length+' 人     战场减速     Esc 取消',w/2-240,b-116,16,gold);
      text(this.menu==='F1'?'1 冲锋　2 跟随　3 原地守　4 指定位置　5 主将处集结':'1 横阵　2 锥阵　3 方阵　4 散阵　·　跟随中保持跟随',w/2-240,b-83,16);
    }
    if(!this.menu && !paused && this.time < this.qualityToastUntil && this.qualityToast) {
      rect(mid-210, 88, 420, 36, ink);
      ctx.textAlign='center';
      text(this.qualityToast, mid, 111, 14, gold);
      ctx.textAlign='left';
    }
    if(!this.menu && !paused) {
      const note=this.overhead?'拖动列阵   V 返回':c.sparring?(c.assist?'辅助格挡':'手动格挡'):'F1 军令   V 俯瞰';
      rect(22,b-53,286,32,ink);
      text(note,34,b-31,14);
      text('O '+QUALITY_PRESETS[this.graphics.tier].label.split(' · ')[0]+'   P 说明',152,b-31,14,gold);
    }
    if(paused) {
      rect(0,0,w,b,'#10161299');
      const rows=[
        '左键轻击　按住蓄力　划动或方向键变向　右键取消起手',
        '右键 / 空格防守　临近命中时起防可反击　G 切换辅助',
        '蓄力达 85% 可破普通防守　落空后收招更慢',
        'WASD 移动　QE 转向　中键锁定　X 切换目标',
        ...(c.sparring?['格挡 '+c.blocks+' 次　精准 '+c.parries+' 次　反击 '+c.counters+' 次']:
          ['F 低速上下马　Shift 疾驰　Alt 自由看　0 全军　4 步 5 骑 6 弓',
           '1 冲锋　2 跟随　3 坚守　F1 军令　F2 阵型　V 俯瞰']),
        'O 画质：'+this.qualityLabel+(this.fpsGuard.scale<0.99?'（稳帧保护中）':''),
        (this.duel.reduced?'H 恢复动效':'H 减弱动效')+'　'+(muted?'N 开声音':'N 静音')+'　U 界面　Esc '+(c.sparring?'离开校场':'撤军')
      ];
      const top=b/2-190;
      rect(mid-287,top,574,380,ink);
      text('战场暂停',mid-253,top+45,22,gold);
      text('P 继续',mid+191,top+44,16,gold);
      rows.forEach((row,i)=>text(row,mid-253,top+89+i*36,16));
    }
  }

  dispose() {
    rush(0);
    this.bat.dispose();
    this.crowd.dispose();
    this.environment.landscape.dispose();
    this.environment.disposeTextures();
    this.envTex.dispose();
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
