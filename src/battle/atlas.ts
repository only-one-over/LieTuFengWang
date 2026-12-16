import {actionFrame, clips, sample, successor, pathFor, type Clip} from './clips';
import type { Outfit } from '../rules/items';
import * as T from 'three';
import catalog from '../generated/catalog.json';
import type { Parts } from './models';
import type { Motion } from './exchange';
import type { Fighter } from './combat';

type Model = keyof typeof catalog.models;
type Batch = { bend:T.InstancedBufferAttribute; detail:T.InstancedBufferAttribute;layer:T.InstancedBufferAttribute;mesh:T.InstancedMesh; motion:T.InstancedBufferAttribute; texture:T.DataTexture};
const palette = catalog.palette.map(c=>new T.Color(c));
const transform = new T.Object3D();

function build(model: Model, lod: number, capacity: number, map:boolean): Batch {
  const data=catalog.models[model].lods[lod];
  const source = new Int16Array(Uint8Array.from(atob(data.vat), c=>c.charCodeAt(0)).buffer);
  const width=data.color.length;
  const pixels=new Int16Array(width*data.frames*4);
  for(let i=0;i<width*data.frames;i++){
    for(let j=0;j<3;j++) pixels[i*4+j]=source[i*3+j];
  }
  // Store the bone-derived leg mask in unused alpha on the first pose.
  for(const v of data.legs) pixels[v*4+3]=1;
  const texture=new T.DataTexture(pixels,width,data.frames,T.RGBAIntegerFormat,T.ShortType);
  texture.needsUpdate=true;
  const geo=new T.BufferGeometry();
  geo.setIndex(data.indices);
  geo.setAttribute('position',new T.Float32BufferAttribute(Array.from(source.slice(0,width*3),v=>v/1000),3));
  geo.setAttribute('dye',new T.Float32BufferAttribute(data.color.flatMap(i=>[...palette[i].toArray(),i===3?1:0]),4));
  const motion=new T.InstancedBufferAttribute(new Float32Array(capacity*4),4);
  motion.setUsage(T.DynamicDrawUsage);
  geo.setAttribute('motion',motion);
  const layer=new T.InstancedBufferAttribute(new Float32Array(capacity*4),4);
  layer.setUsage(T.DynamicDrawUsage);
  geo.setAttribute('layer',layer);
  geo.setAttribute('zone',new T.Float32BufferAttribute(data.zones,1));
  const bend=new T.InstancedBufferAttribute(new Float32Array(capacity*4),4);
  const detail=new T.InstancedBufferAttribute(new Float32Array(capacity*4),4);
  geo.setAttribute('bend',bend);
  geo.setAttribute('detail',detail);
  const material=new T.ShaderMaterial({
    uniforms:{frames:{value:texture},mistDensity:{value:map?0:.00011}},
    vertexShader:`
      uniform highp isampler2D frames;
      vec3 positionAt(int row) {
        return vec3(texelFetch(frames,ivec2(gl_VertexID,row),0).xyz)*.001;
      }
      attribute vec4 motion;
      attribute vec4 dye;
      attribute vec4 layer;
      attribute vec4 bend;
      attribute vec4 detail;
      attribute float zone;
      mat2 rotate2(float a) {return mat2(cos(a),sin(a),-sin(a),cos(a));}
      varying vec3 tint;
      varying vec3 world;
      void main(){
        int frame=int(motion.x);
        vec3 p=mix(positionAt(frame),
          positionAt(int(motion.y)),fract(motion.x));
        if(layer.w< -1.5) {
          if(layer.z>0.) p=mix(p,mix(positionAt(int(layer.x)),positionAt(int(layer.y)),fract(layer.x)),layer.z);
          if(zone>=10.) p.y+=detail[int(zone)-10]*clamp(1.-p.y/.65,0.,1.);
        } else if(layer.w>=0.) {
          if(layer.w>0.) p=mix(p,positionAt(int(layer.z)),layer.w);
          if(layer.y>=0. && texelFetch(frames,ivec2(gl_VertexID,0),0).a>0) {
            vec3 legs=mix(positionAt(int(layer.x)),
              positionAt(int(layer.y)),fract(layer.x));
            p=mix(p,legs,.94);
          }
          // Rotate connected regions around the pelvis, then apply local secondary motion.
          if(zone>=2. && zone<9.) {
            p.y-=.84;
            p.xz=rotate2(bend.x+detail.y*.17)*p.xz;
            p.yz=rotate2(bend.y+detail.x*.11-detail.z*.27)*p.yz;
            p.xy=rotate2(bend.z+detail.y*.1)*p.xy;
            p.y+=.84;
            if(zone==3.) p.yz=rotate2(detail.x*.16)*(p.yz-vec2(1.42,0.))+vec2(1.42,0.);
            if(zone==6. || zone==4.) p.z+=detail.x*.095;
            if(zone==8. || zone==5.) p.z+=detail.x*.065+bend.w*.045;
            if(zone==7.) p.z+=max(0.,1.4-p.y)*detail.w;
          }
        }
        world=(instanceMatrix*vec4(p,1.)).xyz;
        vec3 team=motion.z<0.5?vec3(.012,.28,.28):motion.z<1.5?vec3(.62,.045,.022):vec3(.72,.18,.018);
        if(motion.z>2.5) team=motion.z<3.5?vec3(.036,.19,.62):motion.z<4.5?vec3(.026,.42,.19):vec3(.45,.11,.06);
        tint=mix(mix(dye.rgb,team,dye.a),vec3(1.,.71,.42),motion.w);
        gl_Position=projectionMatrix*viewMatrix*vec4(world,1.);
      }`,
    fragmentShader:`
      uniform float mistDensity;
      varying vec3 tint;
      varying vec3 world;
      void main(){
        vec3 n=normalize(cross(dFdx(world),dFdy(world)));
        vec3 sunDir=normalize(vec3(-.56,.82,-.46));
        vec3 viewDir=normalize(cameraPosition-world);
        float ndl=dot(n,sunDir);
        // Smooth physical-inspired Half-Lambert + cool sky bounce (replaces cartoon 2-band cel shading!)
        float sunLit=smoothstep(-.18,.92,ndl);
        float skyFill=.5+.5*n.y;
        vec3 ambient=mix(vec3(.24,.21,.19),vec3(.44,.51,.60),skyFill);
        vec3 direct=vec3(1.18,1.06,.88)*sunLit;
        // Subtle metallic/armor specular glint on helmets, spears, and neutral-toned metal surfaces
        vec3 halfV=normalize(sunDir+viewDir);
        float maxC=max(tint.r,max(tint.g,tint.b));
        float minC=min(tint.r,min(tint.g,tint.b));
        float sat=maxC-minC;
        float isMetal=smoothstep(.22,.06,sat)*smoothstep(.12,.52,maxC);
        float specPow=mix(14.,42.,isMetal);
        float specAmt=mix(.06,.52,isMetal)*pow(max(dot(n,halfV),0.),specPow)*smoothstep(-.05,.25,ndl);
        vec3 spec=vec3(1.,.92,.76)*specAmt;
        // Grazing atmospheric rim light
        float fresnel=pow(1.-max(dot(n,viewDir),0.),3.5);
        vec3 rim=mix(vec3(.22,.28,.34),vec3(.45,.36,.24),sunLit)*fresnel*.32;
        vec3 lit=tint*(ambient+direct)+spec+rim;
        float mist=1.-exp(-mistDensity*dot(cameraPosition-world,cameraPosition-world));
        // True linear-space warm golden horizon fog (matches ACES + sRGB valley fog without chalky white washout!)
        vec3 fogCol=vec3(.56,.38,.22);
        gl_FragColor=vec4(mix(lit,fogCol,mist),1.);
        #include <tonemapping_fragment>
        #include <colorspace_fragment>
      }`,
  });
  const mesh=new T.InstancedMesh(geo,material,capacity);
  mesh.count=0;
  mesh.frustumCulled=false;
  mesh.instanceMatrix.setUsage(T.DynamicDrawUsage);
  return {mesh,motion,texture,layer,bend,detail};
}

export interface UnitPose {
  floor: number;
  seat: number;
  frame: number;
  next: number;
  cycle: number;
  step: number;
  legs: boolean;
  dead: boolean;
  riding: boolean;
  horseFrame: number;
}

export class Atlas {
  private clock=0;
  private batches=new Map<string,Batch>();
  public lodDistance=31;
  public maxLod0=260;
  private lod0Count=0;
  constructor(private scene:T.Scene,private capacity:number,private map=false){}
  reset(){
    this.lod0Count=0;
    for(const b of this.batches.values()) b.mesh.count=0;
  }
  add(name:Model,lod:number,x:number,y:number,z:number,yaw:number,scale=1,frame=0,next=0,dye=0,flash=0,pose?:Motion,cycle=0,step=-1,unit?:Fighter,horse=false){
    const key=name+lod;
    let b=this.batches.get(key);
    if(!b){
      b=build(name,lod,this.capacity,this.map);
      this.scene.add(b.mesh);
      this.batches.set(key,b);
    }
    const m=unit?.mounted?unit.mount:undefined;
    const riding=m && !horse;
    const heading=m?m.yaw:yaw;
    if(riding) {
      const sx=m.seatX-m.roll*1.62,sz=m.seatZ+m.pitch*1.62;
      x+=Math.cos(heading)*sx-Math.sin(heading)*sz;
      z+=Math.sin(heading)*sx+Math.cos(heading)*sz;
    }
    transform.position.set(x,y,z);
    transform.rotation.set(m?.pitch??0,-heading,m?.roll??0,'YXZ');
    transform.scale.setScalar(scale);
    transform.updateMatrix();
    const i=b.mesh.count++;
    b.mesh.setMatrixAt(i,transform.matrix);
    b.motion.setXYZW(i,frame,next,dye,flash);
    if(m && horse) {
      b.layer.setXYZW(i,m.oldFrame,m.oldNext,m.blend,-2);
      b.detail.setXYZW(i,m.hoof[0],m.hoof[1],m.hoof[2],m.hoof[3]);
    } else {
      b.layer.setXYZW(i,cycle,step,pose?.previous??0,pose?.blend??-1);
      if(pose && unit) {
        const impulse=pose.impulse;
        b.bend.setXYZW(i,m?unit.yaw-m.yaw:0,m?m.lean+m.seatPitch:0,m?m.bank+m.seatRoll:0,m?.lean??0);
        b.detail.setXYZW(i,impulse,pose.twist*impulse,pose.balance,
          (m?m.speed*.016:unit.moving?.09:0)+Math.sin(this.clock*8+unit.brain.id)*.044);
      }
    }
    return b;
  }
  dressed(w:Outfit,ride:boolean,x:number,y:number,z:number,yaw:number,size:number,frame:number,next:number,
    cycle:number,step:number,flash=0,dye=2,pose?:Motion,legs=false,seat=.78,unit?:Fighter,skipRider=false) {
    if(ride) {
      this.add('mount',0,x,y,z,yaw,size,cycle,step,dye,flash*2,undefined,0,-1,unit,true);
      this.add(w.saddle as Model,0,x,y,z,yaw,size,cycle,step,dye,flash*2,undefined,0,-1,unit,true);
    }
    if(skipRider) return undefined;
    const layer=(key:string)=>this.add((key+(ride?'Ride':'Foot')) as Model,0,x,y+(ride?seat*size:0),z,yaw,size,frame,next,dye,flash*5,pose,ride && unit?sample('walk',unit.phase):cycle,legs?(ride && unit?successor('walk',sample('walk',unit.phase)):step):-1,unit);
    const base=layer('body');
    layer(w.armor);
    layer(w.boots);
    layer(w.token);
    return base;
  }
  unit(u:Fighter,y:number,d:number,time:number,trail?:Parts,worn?:Outfit,skipRider=false): UnitPose {
    this.clock=time;
    const hero=u.kind==='hero';
    const foot=u.heavy?'guardFoot':'captain';
    const mounted=u.heavy?'guardRide':'general';
    const kit:Model=hero||u.heavy?(u.mounted?mounted:foot):
      u.mounted?'rider':(u.kind==='sharpshooter'||u.kind==='ranger')?'sharpshooter':u.ranged?'archer':(u.kind==='runner'||u.kind==='vanguard')?'captain':'infantry';
    const lod=Number(!hero && (d>this.lodDistance || this.lod0Count>=this.maxLod0));
    if(!hero && !lod) this.lod0Count++;
    const dye=hero?2:u.ally?0:1;
    const dead=u.hp===0;
    const gait:Clip=dead?'fall':!u.moving?'idle':u.mounted && u.mount.speed>9?'charge':'walk';
    const phase=dead?u.fall/clips.fall.duration:u.moving?u.phase:time/clips.idle.duration+u.brain.id*.131;
    const cycle=sample(gait,phase);
    const step=successor(gait,cycle);
    const frame=dead?cycle:lod?actionFrame(u.motion,cycle):u.motion.pose(cycle,gait);
    const next=frame===cycle?step:Math.ceil(frame);
    const pose=lod||dead?undefined:u.motion;
    const legs=u.moving && !dead && frame!==cycle && !u.motion.knockdown;
    const near=hero||!lod;
    const mount=u.mounted && !dead?u.mount:undefined;
    const horseFrame=mount?.frame??cycle,horseNext=mount?.next??step;
    if(mount && near && mount.initialized) y=mount.height;
    const seat=dead?.78*Math.max(0,1-phase*1.3):mount?.seat??.78;
    if(!hero && !lod && (u.heavy || u.mounted || u.kind==='vanguard' || u.kind==='runner')) {
      worn={armor:u.heavy?'scale':'tunic',boots:u.kind==='runner'?'wraps':'boots',
        token:u.kind==='sentinel'?'jade':'knot',saddle:u.kind==='tiger'?'saddle':'plain'};
    }
    if(u.mounted && !worn) this.add('horse',lod,u.x,y,u.z,u.mount.yaw,1,horseFrame,horseNext,dye,u.flash*2,undefined,0,-1,near&&!dead?u:undefined,true);
    const floor=y+(u.mounted?seat:0);
    if(worn) this.dressed(worn,u.mounted,u.x,y,u.z,u.yaw,1,frame,next,horseFrame,horseNext,u.flash,dye,pose,legs,seat,dead?undefined:u,skipRider);
    else if(!skipRider) this.add(kit,lod,u.x,floor,u.z,u.yaw,1,frame,next,dye,u.flash*5,pose,cycle,legs?step:-1,near&&!dead?u:undefined);
    if(trail && !dead && !u.ranged && u.motion.stage==='active') {
      const path=pathFor(u), strength=u.motion.force;
      trail.origin(u.x,floor,u.z,u.yaw);
      const count=hero?14:6;
      for(let i=0;i<count;i++) {
        const f=Math.max(clips[u.motion.dir].start,frame-i*1.65*strength/count);
        const a=Math.floor(f)*9+6,t=f-Math.floor(f);
        const r=.077*strength*(1-i/count);
        trail.part('round',hero?0xffe39d:0xff9767,
          path[a]*(1-t)+path[a+9]*t,path[a+1]*(1-t)+path[a+10]*t,path[a+2]*(1-t)+path[a+11]*t,r,r,r);
      }
    }
    return {floor,seat,frame,next,cycle,step,legs,dead,riding:Boolean(u.mounted),horseFrame};
  }
  flush(){
    for(const b of this.batches.values()){
      if(!b.mesh.count) continue;
      b.mesh.instanceMatrix.needsUpdate=true;
      b.motion.needsUpdate=true;
      b.layer.needsUpdate=true;
      b.bend.needsUpdate=true;
      b.detail.needsUpdate=true;
    }
  }
  dispose(){for(const b of this.batches.values()) b.texture.dispose();}
}

export const radii={
  rider:catalog.models.horse.radius,
  foot:catalog.models.infantry.radius,
};
