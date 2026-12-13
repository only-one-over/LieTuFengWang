import type { Outfit } from '../rules/items';
import * as T from 'three';
import catalog from '../generated/catalog.json';
import type { Parts } from './models';
import type { Motion } from './exchange';
import type { Fighter } from './combat';

type Model = keyof typeof catalog.models;
type Batch = {layer:T.InstancedBufferAttribute;mesh:T.InstancedMesh; motion:T.InstancedBufferAttribute; texture:T.DataTexture; trace:T.Vector3[]};
const palette = catalog.palette.map(c=>new T.Color(c));
const transform = new T.Object3D();

function build(model: Model, lod: number, capacity: number, map:boolean): Batch {
  const data=catalog.models[model].lods[lod];
  const source = new Int16Array(Uint8Array.from(atob(data.vat), c=>c.charCodeAt(0)).buffer);
  const width=data.color.length;
  const pixels=new Float32Array(width*data.frames*4);
  for(let i=0;i<width*data.frames;i++){
    for(let j=0;j<3;j++) pixels[i*4+j]=source[i*3+j]/1000;
  }
  // Store the bone-derived leg mask in unused alpha on the first pose.
  for(const v of data.legs) pixels[v*4+3]=1;
  const texture=new T.DataTexture(pixels,width,data.frames,T.RGBAFormat,T.FloatType);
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
  const material=new T.ShaderMaterial({
    uniforms:{frames:{value:texture},mistDensity:{value:map?0:.00011}},
    vertexShader:`
      uniform sampler2D frames;
      attribute vec4 motion;
      attribute vec4 dye;
      attribute vec4 layer;
      vec3 sampleClip(float f) {
        int a=int(f);
        int b=a-a%8+(a+1)%8;
        return mix(texelFetch(frames,ivec2(gl_VertexID,a),0).xyz,
          texelFetch(frames,ivec2(gl_VertexID,b),0).xyz,fract(f));
      }
      varying vec3 tint;
      varying vec3 world;
      void main(){
        int frame=int(motion.x);
        vec3 p=mix(texelFetch(frames,ivec2(gl_VertexID,frame),0).xyz,
          texelFetch(frames,ivec2(gl_VertexID,int(motion.y)),0).xyz,fract(motion.x));
        if(layer.w>0.5) {
          if(texelFetch(frames,ivec2(gl_VertexID,0),0).a>0.5) p=sampleClip(layer.x);
          else if(layer.z>0.) p=mix(p,sampleClip(layer.y),layer.z);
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
        float light=dot(n,normalize(vec3(-.58,.85,-.46)));
        float band=.57+.23*smoothstep(-.25,-.14,light)+.4*smoothstep(.32,.39,light);
        vec3 rim=vec3(.16,.09,.025)*pow(1.-abs(dot(n,normalize(cameraPosition-world))),3.);
        float mist=1.-exp(-mistDensity*dot(cameraPosition-world,cameraPosition-world));
        gl_FragColor=vec4(mix(tint*band+rim,vec3(.89,.67,.43),mist),1.);
        #include <colorspace_fragment>
      }`,
  });
  const mesh=new T.InstancedMesh(geo,material,capacity);
  mesh.count=0;
  mesh.frustumCulled=false;
  mesh.instanceMatrix.setUsage(T.DynamicDrawUsage);
  const trace:T.Vector3[]=[];
  if(data.trace>=0 && lod===0) {
    for(let f=0;f<data.frames;f++) {
      const i=(f*width+data.trace)*4;
      trace.push(new T.Vector3(pixels[i],pixels[i+1],pixels[i+2]));
    }
  }
  return {mesh,motion,texture,trace,layer};
}

export class Atlas {
  private batches=new Map<string,Batch>();
  constructor(private scene:T.Scene,private capacity:number,private map=false){}
  reset(){
    for(const b of this.batches.values()) b.mesh.count=0;
  }
  add(name:Model,lod:number,x:number,y:number,z:number,yaw:number,scale=1,frame=0,next=0,dye=0,flash=0,pose?:Motion,cycle=0){
    const key=name+lod;
    let b=this.batches.get(key);
    if(!b){
      b=build(name,lod,this.capacity,this.map);
      this.scene.add(b.mesh);
      this.batches.set(key,b);
    }
    transform.position.set(x,y,z);
    transform.rotation.y=-yaw;
    transform.scale.setScalar(scale);
    transform.updateMatrix();
    const i=b.mesh.count++;
    b.mesh.setMatrixAt(i,transform.matrix);
    b.motion.setXYZW(i,frame,next,dye,flash);
    b.layer.setXYZW(i,cycle,pose?.previous??0,pose?.blend??0,pose?1:0);
    return b;
  }
  dressed(w:Outfit,ride:boolean,x:number,y:number,z:number,yaw:number,size:number,frame:number,next:number,
    cycle:number,step:number,flash=0,dye=2,pose?:Motion) {
    if(ride) {
      this.add('mount',0,x,y,z,yaw,size,cycle,step,dye,flash*2);
      this.add(w.saddle as Model,0,x,y,z,yaw,size,cycle,step,dye,flash*2);
    }
    const layer=(key:string)=>this.add((key+(ride?'Ride':'Foot')) as Model,0,x,y+(ride?.78*size:0),z,yaw,size,frame,next,dye,flash*5,pose,cycle);
    const base=layer('body');
    layer(w.armor);
    layer(w.boots);
    layer(w.token);
    return base;
  }
  unit(u:Fighter,y:number,d:number,time:number,trail?:Parts,worn?:Outfit){
    const hero=u.kind==='hero';
    const foot=u.heavy?'guardFoot':'captain';
    const mounted=u.heavy?'guardRide':'general';
    const kit:Model=hero||u.heavy?(u.mounted?mounted:foot):
      u.mounted?'rider':(u.kind==='sharpshooter'||u.kind==='ranger')?'sharpshooter':u.ranged?'archer':(u.kind==='runner'||u.kind==='vanguard')?'captain':'infantry';
    const lod=Number(!hero && d>31);
    const dye=hero?2:u.ally?0:1;
    const cycle=u.moving ? (u.phase*4/Math.PI)%8 : 24+(time*4)%8;
    const next=(f:number)=>Math.floor(f/8)*8+(Math.floor(f)+1)%8;
    const frame=u.motion.pose(cycle);
    const pose=lod?undefined:u.motion;
    if(!hero && !lod && (u.heavy || u.mounted || u.kind==='vanguard' || u.kind==='runner')) {
      worn={armor:u.heavy?'scale':'tunic',boots:u.kind==='runner'?'wraps':'boots',
        token:u.kind==='sentinel'?'jade':'knot',saddle:u.kind==='tiger'?'saddle':'plain'};
    }
    if(u.mounted && !worn) this.add('horse',lod,u.x,y,u.z,u.yaw,1,cycle,next(cycle),dye,u.flash*2);
    const floor=y+(u.mounted?.78:0);
    const {trace}=worn?this.dressed(worn,u.mounted,u.x,y,u.z,u.yaw,1,frame,next(frame),cycle,next(cycle),u.flash,dye,pose):this.add(kit,lod,u.x,floor,u.z,u.yaw,1,frame,next(frame),dye,u.flash*5,pose,cycle);
    if(trail && trace.length && u.motion.stage==='active') {
      trail.origin(u.x,floor,u.z,u.yaw);
      const p=new T.Vector3();
      for(let i=0;i<16;i++) {
        const f=frame-i*.075;
        const a=Math.floor(f);
        p.copy(trace[a]).lerp(trace[a+1],f-a);
        const r=.074-i*.0038;
        trail.part('round',hero?0xffe39d:0xff9767,p.x,p.y,p.z,r,r,r);
      }
    }
  }
  flush(){
    for(const b of this.batches.values()){
      b.mesh.instanceMatrix.needsUpdate=true;
      b.motion.needsUpdate=true;
      b.layer.needsUpdate=true;
    }
  }
  dispose(){for(const b of this.batches.values()) b.texture.dispose();}
}

export const radii={
  rider:catalog.models.horse.radius,
  foot:catalog.models.infantry.radius,
};
