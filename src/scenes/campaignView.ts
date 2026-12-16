import {clips,sample,successor} from '../battle/clips';
import { Fitting } from './fitting';
import { officerSkin } from '../bat/batMesh';
import { QUALITY_PRESETS, detectGpuInfo, loadGraphicsSettings } from '../rules/graphics';
import { configureRendererRealism } from '../battle/realism';
import { district } from './district';
import { level, plots, tenant, isLocal } from '../rules/building';
import { horses } from '../rules/gameState';
import * as T from 'three';
import { Atlas } from '../battle/atlas';
import { Parts } from '../battle/models';
import { CampaignState, CityData, EnemyParty, FACTION_COLORS, PartyState, getTotalTroops } from '../rules/gameState';
import { specialty } from '../rules/trade';
import { Point, distance } from '../rules/travel';
import { Relief, unit, X, Z, tilt, lift } from './relief';

type Party=PartyState|EnemyParty;
type Pose={x:number;y:number;angle:number;stride:number};
const bound=(n:number,a:number,b:number)=>Math.max(a,Math.min(b,n));

export class CampaignView {
  private renderer=new T.WebGLRenderer({antialias:true});
  private scene=new T.Scene();
  private camera=new T.OrthographicCamera(-640*unit,640*unit,360*unit,-360*unit,.1,185);
  private terrain:Relief;
  private buildings=new Atlas(this.scene,240,true);
  private riders=new Atlas(this.scene,80,true);
  private detail=new Parts(this.scene,16500);
  private districts=new Parts(this.scene,11000);
  private lastDay=0;
  private moving=new Parts(this.scene,1200);
  private poses=new Map<Party,Pose>();
  private center={x:640,y:360};
  private time=0;
  private fitting: Fitting;
  zoom=1;

  constructor(private c:CampaignState) {
    this.fitting = new Fitting(officerSkin(c.player.name));
    const canvas=this.renderer.domElement;
    canvas.className='relief';
    const gpu = detectGpuInfo(this.renderer.getContext());
    const preset = QUALITY_PRESETS[loadGraphicsSettings(gpu.recommended).tier];
    configureRendererRealism(this.renderer, 1.02);
    this.renderer.shadowMap.enabled = false;
    this.renderer.setPixelRatio(Math.max(0.65, Math.min(devicePixelRatio || 1, preset.pixelRatioMax)));
    this.renderer.setSize(1280,720,false);
    this.scene.background=new T.Color(0x305976);
    const sun=new T.DirectionalLight(0xffedc4,2.35);
    sun.position.set(-36,52,12);
    this.scene.add(sun,new T.HemisphereLight(0xfff6e5,0x96a5ae,1.47));
    this.terrain=new Relief(c);
    this.terrain.build(this.scene,this.detail);
    for(const [i,city] of c.cities.entries()) this.town(city,i);
    this.buildings.flush();
    this.detail.flush();
    this.frame();
    this.render(0);
    document.body.prepend(canvas);
  }

  private frame() {
    const x=X(this.center.x),z=Z(this.center.y);
    this.camera.position.set(x,tilt*80,z+lift*80);
    this.camera.lookAt(x,0,z);
    this.camera.zoom=this.zoom;
    this.camera.updateProjectionMatrix();
  }

  private marker(p:Point) {
    if((p===this.c.player || 'lordId' in p) && this.c.cities.some(city=>distance(p,city)<1))
      return {x:p.x+48,y:p.y+18};
    return p;
  }

  project(p:Point,above=0):Point {
    p=this.marker(p);
    return {x:640+(p.x-this.center.x)*this.zoom,
      y:360+(p.y-this.center.y-(this.terrain.floor(p)+above)*lift)*this.zoom};
  }

  unproject(pixel:Point) {
    const x=(pixel.x-640)/this.zoom+this.center.x;
    const y=(pixel.y-360)/this.zoom+this.center.y;
    // First visible surface along the tilted camera ray, also on steep mountain faces.
    for(let rise=134;rise>=0;rise-=2) {
      const p={x,y:y+rise*lift};
      if(this.terrain.floor(p)>=rise) return p;
    }
    return {x,y};
  }

  pan(dx:number,dy:number) {
    const w=640/this.zoom, h=360/this.zoom;
    this.center.x=bound(this.center.x-dx/this.zoom,w,1280-w);
    this.center.y=bound(this.center.y-dy/this.zoom,h,720-h);
    this.frame();
  }

  magnify(x:number,y:number,value:number) {
    const old=this.zoom;
    this.zoom=bound(value,1,3.5);
    this.pan((x-640)*(1-this.zoom/old),(y-360)*(1-this.zoom/old));
  }

  follow() {
    if(this.zoom===1) return;
    const p=this.project(this.c.player);
    const dx=bound(p.x,235,1045)-p.x, dy=bound(p.y,155,568)-p.y;
    if(dx||dy) this.pan(dx,dy);
  }

  private town(city:CityData,index:number) {
    const p=this.detail,a=this.buildings;
    const x=X(city.x),z=Z(city.y), y=6*unit;
    const size=city.id==='luoyang'||city.id==='jianye'||city.id==='chengdu'?1.15:1;
    const angle=((index*7)%5-2)*.115+.12;
    const ca=Math.cos(angle),sa=Math.sin(angle);
    const build=(name:'house'|'gatehouse'|'fort',dx:number,dz:number,scale:number,turn=0)=>{
      a.add(name,0,x+(dx*ca-dz*sa)*size,y+.05,z+(dx*sa+dz*ca)*size,angle+turn,scale*size);
    };
    p.origin(x,y,z,angle);
    p.part('barrel',0x6e6340,.06,.016,.06,3.92*size,.14,3.04*size);
    p.part('box',0xb89a69,0,.06,0,3.04*size,.12,2.13*size);
    for(const side of [-1,1]) {
      p.part('box',0x938475,side*1.41*size,.24,0,.18,.47,2.12*size);
      p.part('box',0x5d5450,side*1.41*size,.48,0,.21,.055,2.12*size);
      p.part('box',0x928672,side*.96*size,.23,1*size,.97*size,.45,.21);
      p.part('box',0x928672,0,.22,-1*size,2.84*size,.44,.15);
      for(let i=-3;i<=3;i++) {
        p.part('box',0xb9ab8c,side*1.41*size,.56,i*.28*size,.17,.13,.14);
        if(i>=0) p.part('box',0xb9ab8c,side*(.68+i*.23)*size,.5,1*size,.145,.13,.19);
      }
      for(const corner of [-1,1]) {
        build('fort',side*1.37,corner*.97,.049);
        build('house',side*.96,corner*.39,.102,side*Math.PI/2);
      }
      build('house',side*.49,.25,.095);
      if(index%2===0) build('house',side*1.78,-.32,.082);
    }
    build('fort',0,-.53,.126+index%3*.011);
    build('gatehouse',0,1,.078);
    const goods=specialty(city);
    if(goods==='tea') {
      for(const side of [-1,1]) {
        for(let k=0;k<4;k++) {
          const tx=side*(1.74+.14*(k%2)),tz=.41+k*.21;
          p.part('barrel',0x58662e,tx,.094,tz,.48,.11,.19);
          p.part('barrel',0x79913c,tx,.17,tz,.39,.098,.14);
        }
      }
    } else if(goods==='silk') {
      for(let i=0;i<6;i++) {
        const tx=(i<3?-1:1)*(.68+i%3*.31);
        p.part('box',0x72482c,tx,.18,1.34,.26,.32,.28);
        p.part('box',i%2?0xa63222:0xf3bf63,tx,.38,1.34,.3,.09,.38,.18);
      }
    } else if(goods==='iron') {
      for(const side of [-1,1]) build('fort',side*.97,-.59,.085);
    } else {
      for(const side of [-1,1]) {
        for(let k=0;k<3;k++) {
          p.part('barrel',0x966342,side*1.76,.19,k*.34,.33,.34,.32);
          p.part('peak',0xffefcd,side*1.76,.44,k*.34,.33,.21,.32);
        }
      }
    }
  }

  private flag(x:number,y:number,z:number,color:number,size:number,phase:number) {
    const p=this.moving;
    p.origin(x,y,z);
    p.part('barrel',0x392c20,0,.54*size,0,.044*size,1.13*size,.044*size);
    p.part('round',0xffcb65,0,1.12*size,0,.09*size,.09*size,.09*size);
    for(let i=0;i<5;i++) {
      const wave=.041*Math.sin(this.time*4+phase-i*.95);
      p.part('box',color,(i+.5)*size*.113,(.846+wave*.36)*size,wave*size,.126*size,.42*size,.05*size);
      p.part('box',0xffdf93,(i+.5)*size*.113,(.68+wave*.36)*size,wave*size,.126*size,.036*size,.062*size);
    }
  }

  private party(p:Party,dye:number,color:number,main=false) {
    const pose=this.poses.get(p)??{x:p.x,y:p.y,angle:2.18,stride:0};
    const d=distance(p,pose);
    if(d>.001) {
      pose.angle=Math.atan2(p.x-pose.x,(pose.y-p.y)/tilt);
      pose.stride=(pose.stride+d*.015)%1;
    }
    pose.x=p.x;
    pose.y=p.y;
    this.poses.set(p,pose);
    const gait=d>.001?'walk':'idle';
    const base=sample(gait,d>.001?pose.stride:this.time/clips.idle.duration+p.x*.004);
    const next=successor(gait,base);
    const town=this.c.cities.find(city=>distance(city,p)<39);
    const place=this.marker(p);
    const x=X(place.x),z=Z(place.y),a=this.riders;
    const onWater=this.terrain.height(place.x,place.y)<0;
    const bridge=onWater && this.terrain.roadDistance(place.x,place.y)<5;
    const ferry=onWater && !bridge;
    const y=this.terrain.floor(place)*unit+(town && place===p ? .52 : bridge ? .17 : .082);
    const scale=main?.86:.54;
    const s=this.moving;
    const mounted=main || horses(p.troops)>0;
    const angle=pose.angle;
    s.origin(x,y,z,angle);
    if(ferry) {
      s.part('barrel',0x714028,0,-.065,0,2.05*scale,.2,3.62*scale);
      s.part('barrel',0xc59158,0,.02,0,1.81*scale,.08,3.42*scale);
      for(const side of [-1,1]) s.part('box',0x47291c,side*.75*scale,.11,0,.09,.22,1.94*scale);
    } else s.part('barrel',0x534833,0,.021,0,1.52*scale,.072,2.43*scale);
    if(main) {
      for(let i=0;i<32;i++) {
        const arc=i*Math.PI/16;
        s.part('box',0xffdb67,Math.sin(arc)*1.13,.077,Math.cos(arc)*1.13,.213,.058,.087,0,0,arc);
      }
    }
    if(main) a.dressed(this.c.worn,true,x,y,z,angle,scale,base,next,base,next);
    else {
      if(mounted) a.add('horse',0,x,y,z,angle,scale,base,next,dye);
      a.add(mounted?'rider':'infantry',0,x,y+(mounted?.78*scale:0),z,angle,scale,base,next,dye);
    }
    this.flag(x-1.32*scale,y+.04*scale,z-.17,color,2.03*scale,p.y);
    if(ferry) return;
    const n=getTotalTroops(p);
    const count=Math.min(4,Math.ceil(n/20));
    for(let i=0;i<count;i++) {
      const side=(i%2?1:-1)*(.64+Math.floor(i/2)*.26)*scale;
      const back=(1.08+Math.floor(i/2)*.71)*scale;
      const px=place.x+(side*Math.cos(angle)-back*Math.sin(angle))/unit;
      const py=place.y+(side*Math.sin(angle)+back*Math.cos(angle))*tilt/unit;
      const floor=this.terrain.floor({x:px,y:py})*unit+.036;
      const size=scale*.51;
      a.add(i%2?'archer':'infantry',0,X(px),floor,Z(py),angle,size,base,next,dye);
      s.origin(X(px),floor,Z(py));
      s.part('barrel',0x5b5438,0,.013,0,size,.043,size);
    }
  }

  render(dt:number) {
    this.time+=dt;
    if(this.lastDay!==this.c.day) {
      this.lastDay=this.c.day;
      this.districts.reset();
      for(const city of this.c.cities) for(const [id,lot] of plots.entries()) {
        const k=tenant(city,id);
        if(!k) continue;
        const rank=isLocal(k)?1:level(city,k);
        if(rank) district(this.districts,k,rank,X(city.x)+lot.x*.083,.31,Z(city.y)-1.5+(lot.z+17)*.075,.103);
      }
      this.districts.flush();
    }
    this.moving.reset();
    this.riders.reset();
    for(const [i,t] of this.c.cities.entries()) {
      const color=FACTION_COLORS[t.faction];
      this.flag(X(t.x)+.66,1.18,Z(t.y)-.22,color,1.25,i);
      if(t.festival) {
        this.moving.origin(X(t.x),.29,Z(t.y));
        for(let j=0;j<7;j++) {
          const u=(this.time*.19+j*.431)%1;
          const x=Math.sin(j*14+u)*1.45;
          this.moving.part('barrel',j%2?0xff813b:0xffce68,x,1.3+u*1.8,.72,.18,.24,.18);
        }
      }
      const angle=((i*7)%5-2)*.115+.12;
      const size=t.id==='luoyang'||t.id==='jianye'||t.id==='chengdu'?1.15:1;
      this.moving.origin(X(t.x),.29,Z(t.y),angle);
      this.moving.part('box',color,0,.59*size,1.17*size,.32,.18,.032);
    }
    for(const u of this.c.officers) {
      if(u.recovery) continue;
      const colors={wei:3,shu:4,wu:1,bandit:5};
      this.party(u,colors[u.faction],FACTION_COLORS[u.faction]);
    }
    for(const u of this.c.enemies) this.party(u,5,0x9a2e16);
    this.party(this.c.player,2,0xf4a42f,true);
    this.moving.flush();
    this.riders.flush();
    this.renderer.render(this.scene,this.camera);
  }

  portrait(w:import('../rules/items').Outfit,ride:boolean,yaw:number) {
    const restore = () => this.renderer.render(this.scene,this.camera);
    const canvas=this.fitting.draw(this.renderer,w,ride,yaw,restore);
    restore();
    return canvas;
  }

  dispose() {
    this.fitting.dispose();
    this.buildings.dispose();
    this.riders.dispose();
    this.scene.traverse(node=>{
      if(!(node instanceof T.Mesh)) return;
      if(node instanceof T.InstancedMesh) node.dispose();
      node.geometry.dispose();
      node.material.dispose();
    });
    this.renderer.dispose();
    this.renderer.forceContextLoss();
    this.renderer.domElement.remove();
  }
}
