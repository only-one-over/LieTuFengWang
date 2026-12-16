import {clips,sample,successor} from '../battle/clips';
import { Fitting } from './fitting';
import type { Outfit } from '../rules/items';
import { district } from './district';
import { Structure, level, plots, tenant, isLocal } from '../rules/building';
import * as T from 'three';
import { Atlas } from '../battle/atlas';
import { Parts } from '../battle/models';
import { Fighter } from '../battle/combat';
import { daylight } from '../battle/valley';
import { configureRendererRealism, createBattleEnvironment } from '../battle/realism';
import { CityData, FACTION_COLORS } from '../rules/gameState';
import { specialty } from '../rules/trade';
import { BatSystem, officerSkin, type GeneralSkin } from '../bat/batMesh';
import { QUALITY_PRESETS, detectGpuInfo, loadGraphicsSettings } from '../rules/graphics';

const townHeroTransform = new T.Object3D();

export const stops=[
  {name:'西市',service:'买卖货物',x:-5,z:4,color:0x26736a},
  {name:'军营',service:'募兵晋升',x:5,z:4,color:0xa43e29},
  {name:'客舍',service:'休整补给',x:-5,z:-5,color:0xbe772b},
  {name:'府衙',service:'投军悬赏',x:5,z:-5,color:0x375478},
];
export type Stop=typeof stops[number];

export class TownView {
  private renderer=new T.WebGLRenderer({antialias:true});
  private scene=new T.Scene();
  private camera=new T.PerspectiveCamera(51,1,.12,300);
  private sky: T.Mesh<T.SphereGeometry, T.ShaderMaterial>;
  private sun: T.DirectionalLight;
  private envTex: T.Texture;
  private buildings=new Atlas(this.scene,100);
  private people=new Atlas(this.scene,36);
  private details=new Parts(this.scene,2400);
  private lanterns=new Parts(this.scene,300,0xca430d);
  private festival=false;
  private works=new Parts(this.scene,1200);
  private aerial=new T.OrthographicCamera(-30,30,24,-24,.1,200);
  private ghost=new Parts(this.scene,128);
  private plan=new T.Scene();
  private model=new Parts(this.plan,128);
  private shadows=new Parts(this.scene,48);
  private width=0;
  private height=0;
  private time=0;
  private residents=0;
  private bat=new BatSystem();
  private heroSkin: GeneralSkin;
  private fitting: Fitting;

  constructor(root:HTMLElement,city:CityData,playerArmy='中原义勇') {
    this.heroSkin = officerSkin(playerArmy);
    this.fitting = new Fitting(this.heroSkin);
    configureRendererRealism(this.renderer, 1.04);
    const { sky, sun } = daylight(this.scene);
    this.sky = sky;
    this.sun = sun;
    this.envTex = createBattleEnvironment(this.renderer, false);
    this.scene.environment = this.envTex;
    this.scene.environmentIntensity = 0.95;
    const gpu = detectGpuInfo(this.renderer.getContext());
    const preset = QUALITY_PRESETS[loadGraphicsSettings(gpu.recommended).tier];
    this.renderer.setPixelRatio(Math.max(0.65, Math.min(devicePixelRatio || 1, preset.pixelRatioMax)));
    this.renderer.shadowMap.enabled = preset.shadowMapSize > 0;
    this.sun.castShadow = preset.shadowMapSize > 0;
    const fill = new T.DirectionalLight(0x8fb8e4, 0.48);
    fill.position.set(22, 18, 28);
    this.scene.add(fill);
    void this.bat.load('./bat', this.scene, 4, [this.heroSkin]).then(() => {
      this.bat.applyQuality(preset, this.renderer.capabilities.getMaxAnisotropy());
    }).catch(() => {
      // Keep Atlas fallback cleanly when ./bat is unavailable
    });
    const light=new T.DirectionalLight(0xffdeac,2.35);
    light.position.set(-4,7,5);
    this.plan.add(new T.HemisphereLight(0xfff5df,0xc19b85,1.86),light);
    this.plan.background=new T.Color(0x192f2d);
    root.prepend(this.renderer.domElement);
    const p=this.details, a=this.buildings, banner=FACTION_COLORS[city.faction];
    const product=specialty(city);
    const goodsColor={tea:0x83a253,silk:0xd56844,salt:0xeee0c7,iron:0x525663}[product];
    const roof=product==='tea'?0x485f53:product==='salt'?0x50617a:0x503d37;
    p.origin(0,0,0);
    p.part('box',0xad8a61,0,-.26,0,150,.45,130);
    for(let j=-13;j<15;j++) {
      const stagger=j%2*.68;
      for(let i=-5;i<=5;i++) {
        const tone=[0xc8ad80,0xc1a57b,0xc4a579,0xbda07a][Math.abs(i*7+j*13+i*j)%4];
        p.part('box',tone,i*1.36+stagger,-.055,j*1.16,1.34,.11,1.14);
      }
      for(const s of [-1,1]) p.part('box',0x9f8565,3.2*s,.002,j*1.16,.08,.012,1.14);
    }
    for(const [i,lot] of plots.entries()) {
      p.origin(lot.x,0,lot.z);
      p.part('box',i%3?0x869554:0x92a361,0,.015,0,4.92,.13,4.92);
      p.part('box',0xb9a17e,0,.002,2.98,6,.06,1);
      p.part('box',0xb9a17e,2.98,.002,0,1,.06,6);
      if(i%6===0 || i%6===5) {
        const side=Math.sign(lot.x);
        a.add('pine',0,side*20,0,lot.z,0,1.2);
        a.add('house',0,side*24,0,lot.z,side*Math.PI/2);
      }
    }
    a.add('gatehouse',0,0,0,-42,Math.PI,1.14);
    for(let i=-4;i<=4;i++) {
      if(Math.abs(i)>1) a.add('rampart',0,i*6,0,-42,0);
      a.add('pine',0,i*5,0,-49,0,2.1+.7*Math.cos(i+city.x));
      a.add('house',0,i*6.4,0,-55,0,1.3);
    }
    for(const side of [-1,1]) {
      a.add('fort',0,side*14,0,-41,0);
      for(let j=-1;j<=2;j++) {
        a.add('house',0,side*11,0,j*6.6,side*Math.PI/2,1.06);
        a.add('house',0,side*17,2,j*7.3,0,1.45);
        a.add('pine',0,side*14,0,j*7.3+2.9,0,1.6);
      }
      for(const z of [-12,0,11]) {
        a.add('pine',0,side*7.8,0,z,0,1.17);
        a.add('rock',0,side*7.7,0,z+.39,0);
      }
      // Local goods flank the street without obstructing the walkable area.
      for(const z of [-8.7,7.65]) {
        p.origin(side*6.85,0,z);
        p.part('box',0x684129,0,.32,0,1.9,.64,1.38);
        if(product==='silk') {
          for(const x of [-.81,.81]) p.part('barrel',0x4e3020,x,1.51,0,.09,3.02,.09);
          p.part('box',0x5f321f,0,2.88,0,1.98,.11,.11);
          for(const x of [-.52,0,.52]) {
            p.part('box',x===0?0x33938a:0xb94235,x,1.94,0,.48,1.82,.07);
            p.part('box',0xecc764,x,1.16,.04,.48,.081,.022);
          }
        } else if(product==='tea') {
          for(let k=0;k<6;k++) {
            const x=k*.29-.78,y=1.12+.38*Math.sin(k*2+city.y);
            p.part('barrel',0x888f42,x,y,0,.065,y*2,.065);
            p.part('round',k%2?0x577135:0x809445,x,y*2,0,.68,.96,.72);
          }
        } else if(product==='salt') {
          for(const x of [-.52,.52]) {
            p.part('barrel',0x966241,x,1,0,.94,.82,.94);
            p.part('peak',0xf0e9cf,x,1.58,0,.85,.4,.85);
          }
        } else {
          for(let j=0;j<3;j++) for(let k=0;k<4-j;k++)
            p.part('box',j%2?0x526579:0x384555,(k-1.5+j*.5)*.44,.77+j*.25,0,.41,.235,1.06);
        }
      }
      for(const z of [-10,0,9]) {
        p.origin(side*6.25,0,z);
        p.part('barrel',0x553628,0,1.86,0,.13,3.72,.13);
        p.part('box',0x43271b,-side*.49,3.56,0,1.34,.12,.14);
        p.part('barrel',0xc84428,-side*.92,3.02,0,.62,.82,.62);
        for(const y of [2.65,3.41]) p.part('barrel',0xe1ad49,-side*.92,y,0,.65,.08,.65);
        p.part('box',0xf6bd53,-side*.92,2.42,0,.07,.43,.07);
      }
    }
    for(const [i,site] of stops.entries()) {
      const s=Math.sign(site.x);
      p.origin(s*7.5,0,site.z,-s*Math.PI/2);
      p.part('box',0x563c29,0,.5,-.54,3.65,1,1);
      p.part('box',0xc08a56,0,1.03,-.54,3.92,.13,1.16);
      for(const x of [-1.79,1.79]) p.part('barrel',0x692d1d,x,1.6,0,.16,3.2,.16);
      for(let k=-4;k<=4;k++) {
        const cloth=i===3?banner:site.color;
        p.part('box',k%2?cloth:0xe7c47f,k*.48,2.97,-.3,.49,.12,2.62,-.24);
        p.part('box',k%2?cloth:0xe7c47f,k*.48,2.51,-1.55,.49,.36,.08);
      }
      if(i===0 || i===2) {
        for(let k=-3;k<=3;k++) {
          p.part('barrel',k%2?0xecd5a1:goodsColor,k*.39,1.26,-.58,.41,.34,.41);
          p.part('round',i===0?goodsColor:0xd18333,k*.39,1.44,-.58,.39,.16,.39);
        }
      } else {
        for(let k=0;k<3;k++) p.part('box',k%2?banner:roof,.87,1.17+k*.16,-.4,1.3,.145,.75);
        p.part('box',0xe8d9b1,-.88,1.11,-.45,1.3,.035,.74);
      }
      a.add('crate',0,s*6.8,0,site.z+2.12,.12,.86);
      a.add('crate',0,s*7.6,0,site.z+2.47,-.22,.67);
    }
    for(let i=-4;i<=4;i++) {
      p.origin(i*1.72,0,-11.2);
      const y=4.2+i*i*.058;
      p.part('box',0x4d352b,0,y,0,1.83,.044,.05,0,i*.064);
      p.part('box',i%2?banner:0xac3a26,0,y-.59,0,.85,1.17,.06);
      p.part('box',0xf6c26c,0,y-.61,.04,.39,.39,.04,0,Math.PI/4);
    }
    p.flush();
    a.flush();
  }

  refreshCity(city:CityData) {
    const p=this.works;
    p.reset();
    this.residents=city.families??0;
    this.festival=!!city.festival;
    this.sky.material.uniforms.dusk.value=this.festival?1:0;
    this.scene.fog=new T.FogExp2(this.festival?0x543953:0xf3d6af,this.festival?.019:.0105);
    this.scene.traverse(obj=>{
      if(obj instanceof T.HemisphereLight) obj.intensity=this.festival?.93:1.75;
      if(obj instanceof T.DirectionalLight) obj.intensity=this.festival?.98:2.15;
    });
    if(this.festival) {
      for(const z of [-38,-26,-14,-2,8]) {
        const span=z<=-14?18:6;
        p.origin(0,0,z);
        for(const s of [-1,1]) {
          p.part('barrel',0x732c1b,s*span,2.6,0,.13,5.2,.13);
          p.part('peak',0xf5b445,s*span,5.37,0,.48,.51,.48);
        }
        for(let x=-span;x<span;x+=2) {
          const u=(x+1)/span;
          p.part('box',0x54231e,x+1,4+u*u,0,2.13,.045,.052,0,2*u/span);
        }
      }
    }
    for(const [id,{x,z}] of plots.entries()) {
      const k=tenant(city,id);
      if(!k) continue;
      const rank=isLocal(k)?1:level(city,k);
      if(rank) district(p,k,rank,x,.09,z);
      if(city.project?.kind===k) {
        p.origin(x,.09,z);
        for(const s of [-1,1]) {
          p.part('barrel',0x88532e,s*1.84,1.68,1.6,.15,3.36,.15);
          p.part('box',0xdeb361,0,1.5+s,1.6,3.92,.15,.15);
        }
      }
    }
    p.flush();
  }

  private lightMarket() {
    const p=this.lanterns;
    p.reset();
    if(this.festival) {
      for(const z of [-38,-26,-14,-2,8]) {
        const span=z<=-14?18:6;
        for(let x=1-span;x<span;x+=2) {
          const sway=Math.sin(this.time*1.43+.37*x+z)*.11;
          p.origin(x+sway,3.56+(x/span)**2,z+sway);
          p.part('barrel',x%3?0xfd4420:0xffb544,0,0,0,.52,.73,.52,0,sway);
          p.part('barrel',0xffd77d,0,-.31,0,.51,.07,.51);
          p.part('box',0xff8317,0,-.52,0,.05,.32,.05);
        }
      }
      for(let i=0;i<32;i++) {
        const t=(this.time*.044+i*.618)%1;
        p.origin(24*Math.cos(i*17)+Math.sin(t*8+i)*2,4+t*19,-22+17*Math.sin(i*19));
        p.part('barrel',0xff941f,0,0,0,.59,.78,.59,.18*Math.cos(i+t*8));
        p.part('round',0xffec9c,0,-.31,0,.39,.25,.39);
      }
    }
    p.flush();
  }

  preview(kind:Structure,rank:number) {
    const canvas=document.createElement('canvas');
    canvas.width=240;
    canvas.height=168;
    const source=this.renderer.domElement;
    const w=Math.min(source.width,source.height*10/7), h=w*.7;
    const dx=4.65*source.width/w, dy=3.255*source.height/h;
    const camera=new T.OrthographicCamera(-dx,dx,dy,-dy,.1,80);
    camera.position.set(5,7,11);
    camera.lookAt(0,1.38,0);
    this.model.reset();
    district(this.model,kind,rank,0,0,0,kind==='tower'?.73:1);
    this.model.flush();
    this.renderer.render(this.plan,camera);
    canvas.getContext('2d')!.drawImage(source,(source.width-w)/2,(source.height-h)/2,w,h,0,0,240,168);
    this.renderer.render(this.scene,this.camera);
    return canvas;
  }

  private resize() {
    if(innerWidth!==this.width || innerHeight!==this.height) {
      this.width=innerWidth;
      this.height=innerHeight;
      this.camera.aspect=this.width/this.height;
      this.camera.updateProjectionMatrix();
      this.renderer.setSize(this.width,this.height);
    }
  }

  survey(cells:HTMLButtonElement[],area:DOMRect,zoom:number,hover?:{id:number;k:Structure;rank:number}) {
    this.resize();
    const cam=this.aerial;
    const scale=Math.min(area.width/48,area.height/31)*zoom;
    cam.left=-area.width*.5/scale;
    cam.right=cam.left+innerWidth/scale;
    cam.top=(area.top+area.height*.5)/scale;
    cam.bottom=cam.top-innerHeight/scale;
    cam.position.set(12,44,4);
    cam.lookAt(0,0,-26);
    cam.updateProjectionMatrix();
    this.sky.position.copy(cam.position);
    this.people.reset();
    if(this.bat.ready) this.bat.resetAll();
    this.shadows.reset();
    this.ghost.reset();
    if(hover) {
      const lot=plots[hover.id];
      district(this.ghost,hover.k,hover.rank,lot.x,.18,lot.z);
    }
    this.ghost.flush();
    this.lightMarket();
    this.renderer.render(this.scene,cam);
    plots.forEach(({x,z},i)=>{
      const v=new T.Vector3(x,.15,z).project(cam);
      cells[i].style.left=(1+v.x)*innerWidth/2+'px';
      cells[i].style.top=(1-v.y)*innerHeight/2+'px';
    });
  }

  render(hero:Fighter,dt:number,labels:HTMLButtonElement[],worn:Outfit) {
    this.time+=dt;
    this.resize();
    this.ghost.reset();
    const z=hero.z, x=hero.x*(z<-11?1:.54);
    this.camera.position.set(x,8.6,z+11.2);
    this.camera.lookAt(x,1.15,z-2.8);
    this.sky.position.copy(this.camera.position);
    const a=this.people, p=this.shadows;
    a.reset(); p.reset();
    if(this.bat.ready) this.bat.resetAll();
    const shadow=(px:number,pz:number)=>{
      p.origin(px,pz<-14?.034:0,pz);
      p.part('round',0x8d724f,.13,.014,.12,1.04,.025,.74);
    };
    const useBat = this.bat.hasSkin(this.heroSkin);
    const pose = a.unit(hero,0,0,this.time,undefined,worn,useBat);
    if(useBat) {
      townHeroTransform.position.set(hero.x, pose.floor, hero.z);
      townHeroTransform.rotation.set(0, -hero.yaw + Math.PI, 0, 'YXZ');
      townHeroTransform.scale.setScalar(1);
      townHeroTransform.updateMatrix();
      // Sheathed/unarmed when strolling in town
      this.bat.pushUnit(this.heroSkin, 0, townHeroTransform.matrix, pose.frame, pose.next, -1, -1, false);
    }
    shadow(hero.x,hero.z);
    for(let i=0;i<4;i++) {
      const site=stops[i],s=Math.sign(site.x);
      a.add(i%2?'infantry':'porter',0,s*5.96,0,site.z-.88,-s*Math.PI/2,1,clips.idle.start,clips.idle.start+1,i===2?1:0);
      shadow(s*5.96,site.z-.88);
    }
    for(let i=0;i<8;i++) {
      const t=this.time*.32+i*1.75;
      const px=(i%2?1:-1)*(1.55+i*.31),pz=Math.sin(t)*12;
      const f=sample('walk',this.time*8/8+i*.13);
      a.add('porter',0,px,0,pz,Math.cos(t)>0?Math.PI:0,.9+i*.015,f,successor('walk',f),i%3);
      shadow(px,pz);
    }
    for(let i=0;i<3+Math.min(15,this.residents);i++) {
      const x=(i%6-3)*6+Math.floor(i/6)*.23,z=-26+Math.sin(this.time*.24+i)*11;
      const frame=sample('walk',this.time*7/8+i*.13);
      a.add('porter',0,x,.06,z,Math.cos(this.time*.24+i)>0?Math.PI:0,.95,frame,successor('walk',frame),i%3);
      shadow(x,z);
    }
    this.lightMarket();
    p.flush(); a.flush();
    if(this.bat.ready) this.bat.flushAll();
    this.renderer.render(this.scene,this.camera);
    for(const [i,label] of labels.entries()) {
      const site=stops[i];
      const v=new T.Vector3(site.x,3.9,site.z).project(this.camera);
      label.hidden=v.z>1 || v.y<-.68 || v.y>.72 || Math.abs(v.x)>.87;
      label.style.left=(1+v.x)*50+'%';
      label.style.top=(1-v.y)*50+'%';
    }
  }

  portrait(w:import('../rules/items').Outfit,ride:boolean,yaw:number) {
    const restore = () => this.renderer.render(this.scene,this.camera);
    const canvas=this.fitting.draw(this.renderer,w,ride,yaw,restore);
    restore();
    return canvas;
  }

  dispose() {
    this.bat.dispose();
    this.fitting.dispose();
    this.envTex.dispose();
    this.people.dispose();
    this.buildings.dispose();
    for(const scene of [this.scene,this.plan]) scene.traverse(node=>{
      if(!(node instanceof T.Mesh)) return;
      if(node instanceof T.InstancedMesh) node.dispose();
      node.geometry.dispose();
      node.material.dispose();
    });
    this.renderer.dispose();
    this.renderer.forceContextLoss();
  }
}
