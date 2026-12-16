import * as T from 'three';
import { bank, edge, Field, ground, landmarks, lane } from './fields';
import { Atlas } from './atlas';
import { Parts } from './models';
import { createTerrainTextures } from './realism';

export function valley(scene:T.Scene,field:Field,maxAnisotropy=8) {
  const elevation=(x:number,z:number)=>ground(field,x,z);
  const palette={
    ridge:[0x626d65,0xa09976,0xc6d2d4],grove:[0x304e37,0x849743,0xced6b2],
    village:[0x8a843e,0xd1a957,0xf8c999],plain:[0x827633,0xb39950,0xf3d6af],
    bridge:[0x527455,0x9ca156,0xc0dad5],siege:[0x876a41,0xb39b68,0xf4c995],
    court:[0x806846,0xa68055,0xf3d6af],
  }[field];
  let seed = 137+palette[0];
  function random() {
    seed = (Math.imul(seed,1664525)+1013904223) >>> 0;
    return seed/4294967296;
  }
  const path = (z: number) => Math.sin(z*.089)*3;
  const tile=64;
  const extent=Math.ceil((edge+64)/tile)*tile;
  const groundTex = createTerrainTextures(maxAnisotropy, 9);
  const material=new T.MeshStandardMaterial({
    vertexColors:true,
    flatShading:false,
    map: groundTex.map,
    normalMap: groundTex.normalMap,
    normalScale: new T.Vector2(0.75, 0.75),
    roughnessMap: groundTex.roughnessMap,
    roughness: 0.94,
    metalness: 0.0,
  });
  const chunks:T.Mesh[]=[];
  for(let cx=-extent+tile/2;cx<extent;cx+=tile) for(let cz=-extent+tile/2;cz<extent;cz+=tile) {
    const terrain=new T.PlaneGeometry(tile,tile,32,32).rotateX(-Math.PI/2);
    const vertices = terrain.attributes.position;
    const colors = [];
    for (let i=0;i<vertices.count;i++) {
      const x=vertices.getX(i)+cx, z=vertices.getZ(i)+cz;
      const noise=((Math.imul(x,73856093)^Math.imul(z,19349663))>>>0)/4294967296;
      vertices.setY(i,elevation(x,z));
      const d = Math.abs(x-path(z));
      const color = new T.Color(palette[0]).lerp(new T.Color(palette[1]),
        .5+.23*Math.sin(x*.37+z*.14)+.18*Math.cos(z*.29)+noise*.1);
      if (d<2.8+noise*.8) color.lerp(new T.Color(0x9a7d56),.82);
      if(field==='bridge' && Math.abs(z)<bank+2) color.lerp(new T.Color(0xb09972),.83);
      if(field==='ridge' && Math.abs(x)>57) color.lerp(new T.Color(0xd2d8d1),Math.min(.85,(Math.abs(x)-57)/49));
      if(field==='village' && Math.abs(x)>12 && Math.abs(x)<60 && Math.abs(z)>30 && Math.abs(z)<49)
        color.setHex(Math.floor(x*.54)%2?0xb39344:0x8e7634);
      color.multiplyScalar(.78+noise*.24);
      colors.push(color.r,color.g,color.b);
    }
    terrain.setAttribute('color',new T.Float32BufferAttribute(colors,3));
    terrain.computeVertexNormals();
    const chunk=new T.Mesh(terrain,material);
    chunk.position.set(cx,0,cz);
    chunk.receiveShadow=true;
    chunks.push(chunk);
    scene.add(chunk);
  }
  const wake={value:new T.Vector3()};
  const {sky, sun} = daylight(scene);
  function update(x:number,z:number,overhead:boolean,hx:number,hz:number,speed:number) {
    wake.value.set(hx,hz,overhead?0:Math.min(1,speed/8));
    // Snap directional shadow camera cleanly to player coordinates (texel-snapped to avoid shadow shimmer!)
    const snap = 0.5;
    const sx = Math.round(hx / snap) * snap;
    const sz = Math.round(hz / snap) * snap;
    sun.target.position.set(sx, elevation(sx, sz), sz);
    sun.position.set(sx - 34, sun.target.position.y + 48, sz - 28);
    sun.target.updateMatrixWorld();
    for(const chunk of chunks) {
      const dx=Math.max(0,Math.abs(chunk.position.x-x)-tile/2);
      const dz=Math.max(0,Math.abs(chunk.position.z-z)-tile/2);
      chunk.visible=overhead || dx*dx+dz*dz<236*236;
    }
  }
  scene.fog=new T.FogExp2(palette[2],field==='grove'?.0105:.0068);
  const landscape=new Atlas(scene,1250);
  const p=new Parts(scene,12500);
  // Closed ridges keep a continuous skyline through a full camera orbit.
  for(let layer=0;layer<3;layer++) {
    const ridge=new T.BufferGeometry();
    const points:number[]=[],triangles:number[]=[];
    for(let i=0;i<144;i++){
      const a=i*Math.PI/72;
      const h=12+layer*13+Math.sin(a*7+layer)*6+Math.cos(a*15+layer*2)*4+random()*6;
      const r=edge*1.5+layer*29+random()*8;
      for(const [level,inset] of [[-6,0],[h*.55,12],[h,25]]) {
        points.push(Math.cos(a)*(r+inset),level,Math.sin(a)*(r+inset));
      }
      const k=i*3,j=((i+1)%144)*3;
      for(let l=0;l<2;l++) triangles.push(k+l,j+l,k+l+1,j+l,j+l+1,k+l+1);
    }
    ridge.setAttribute('position',new T.Float32BufferAttribute(points,3));
    ridge.setIndex(triangles);
    scene.add(new T.Mesh(ridge,new T.MeshLambertMaterial({
      color:[0x394d42,0x425363,0x655463][layer],flatShading:true,side:T.DoubleSide
    })));
  }
  for(let i=0;i<850;i++) {
    const x=(random()-.5)*(edge*2+86),z=(random()-.5)*(edge*2+86);
    if(Math.max(Math.abs(x),Math.abs(z))<edge+5) continue;
    if(field==='bridge' && Math.abs(z)<bank) continue;
    const kind=i%5===0 || (field==='ridge' && i%3!==0)?'rock':'pine';
    landscape.add(kind,1,x,elevation(x,z),z,i,kind==='pine'? .8+random()*1.1 : 1+random()*3);
  }
  for(const b of landmarks(field)) {
    landscape.add(b.kind,0,b.x,elevation(b.x,b.z)-.04,b.z,b.kind==='house'?Math.sign(b.x)*Math.PI/2:b.x,b.size);
  }
  if(field==='bridge') crossing(p,random);
  if(field==='village') {
    for(const side of [-1,1]) for(const dir of [-1,1]) {
      for(let i=0;i<20;i++) {
        const x=side*(14+i*2.24),z=dir*39.5;
        p.origin(x,elevation(x,z),z);
        for(let j=-4;j<=4;j++) p.part('box',j%2?0xd9ac4c:0xb09d40,0,.08,j*1.94,.92,.35,1.75);
      }
    }
  }
  if(field==='grove') for(let i=0;i<160;i++) {
    const a=i*.23;
    const x=(i%2?1:-1)*(edge+4+random()*7),z=edge*Math.sin(a);
    landscape.add('pine',0,x,elevation(x,z),z,a,1.3+random()*1.7);
  }
  const grass=new T.InstancedMesh(new T.ConeGeometry(.085,1,4),new T.ShaderMaterial({
    uniforms:{wake,low:{value:new T.Color(palette[0])},high:{value:new T.Color(palette[1])}},
    vertexShader:`
      uniform vec3 wake;
      varying float shade;
      varying float mist;
      void main() {
        vec4 pos=instanceMatrix*vec4(position,1.);
        vec2 offset=pos.xz-wake.xy;
        float tip=position.y+.5;
        float force=(1.-smoothstep(.3,2.6,length(offset)))*tip*wake.z;
        pos.xz+=offset*.36*force;
        pos.y-=.22*force;
        shade=.2+.65*tip;
        mist=smoothstep(40.,140.,distance(pos.xyz,cameraPosition));
        gl_Position=projectionMatrix*viewMatrix*pos;
      }`,
    fragmentShader:`
      uniform vec3 low,high;
      varying float shade;
      varying float mist;
      void main(){
        gl_FragColor=vec4(mix(mix(low,high,shade)*.88,vec3(.56,.38,.22),mist),1.);
        #include <tonemapping_fragment>
        #include <colorspace_fragment>
      }`
  }),9700);
  const blade=new T.Object3D();
  grass.count=0;
  for(let i=0;i<9700;i++) {
    const x=(random()-.5)*(edge*2+16),z=(random()-.5)*(edge*2+16);
    if(field==='bridge' && Math.abs(z)<bank+.6) continue;
    if(Math.abs(x-path(z))<2.9) continue;
    const height=.14+random()*.29;
    blade.position.set(x,elevation(x,z)+height*.45,z);
    blade.rotation.set(.34,random()*6,0);
    blade.scale.set(1,height,1);
    blade.updateMatrix();
    grass.setMatrixAt(grass.count++,blade.matrix);
  }
  const maxGrass=grass.count;
  function setFoliage(density:number) {
    grass.count=Math.max(0,Math.min(maxGrass,Math.round(maxGrass*density)));
  }
  grass.instanceMatrix.needsUpdate=true;
  scene.add(grass);
  for(const side of [-1,1]) {
    for(let i=-edge/8;i<=edge/8;i++) {
      for(const [x,z] of [[side*(edge+3),i*8],[i*8,side*(edge+3)]]) {
        if(field==='bridge' && Math.abs(z)<bank) continue;
        p.origin(x,elevation(x,z),z);
        p.part('barrel',0x493728,0,2,0,.1,4,.1);
        p.part('box',z<0?0x8f291b:0x0a5052,.55,3.1,0,1.15,1.78,.07);
        p.part('box',0xdfad5e,.55,2.36,0,1.17,.09,.08);
        p.part('box',0xdfad5e,.55,3.2,0,.49,.49,.1,0,.785);
      }
    }
    if(field==='grove'||field==='ridge'||field==='bridge') continue;
    for(let i=-Math.floor(edge/6);i<=Math.floor(edge/6);i++) {
      const x=i*6,z=side*(edge+11);
      p.origin(x,elevation(x,z),z);
      if (i%4===0) {
        landscape.add('fort',0,x,elevation(x,z),z,0);
      } else {
        p.part('box',0x927954,0,1.6,0,6,4.4,2);
        for(let j=-2;j<3;j+=2) p.part('box',0x776346,j,4,0,1.2,1,2);
      }
    }
  }
  for(const side of [-1,1]) {
    if(field==='grove'||field==='ridge') continue;
    for(let z=9-edge;z<=edge;z+=18) {
      if(field==='bridge' && Math.abs(z)<bank) continue;
      const x=side*(edge+7+random()*2);
      landscape.add('house',0,x,elevation(x,z),z,side*Math.PI/2,.9+random()*.35);
      landscape.add('crate',0,x-side*3.9,elevation(x,z),z+2,random());
    }
  }
  if (field==='siege') {
    landscape.add('gatehouse',0,0,0,0,0);
    for (const side of [-1,1]) {
      for (let i=0;13+i*6<edge+3;i++) {
        landscape.add('rampart',0,side*(13+i*6),0,0,0);
      }
      for (const x of [25,49,73]) {
        landscape.add('fort',0,x*side,0,0,0,.80);
      }
      for (const x of [11.8,38]) {
        landscape.add('beacon',0,side*x,6,0,0);
      }
      for (const x of [12,21,30,39]) {
        landscape.add('house',0,x*side,elevation(x*side,-edge-5),-edge-5,Math.PI);
      }
    }
  }
  landscape.flush();
  p.flush();
  return {sky,sun,landscape,update,setFoliage,disposeTextures:()=>groundTex.dispose()};
}

function crossing(p:Parts,random:()=>number) {
  p.origin(0,0,0);
  p.part('box',0x348d93,0,-.96,0,2*(edge+96),.46,bank*2);
  for(let i=0;i<500;i++) {
    const x=(random()-.5)*(edge*2+80);
    if(Math.abs(x)<lane) continue;
    p.part('box',i%3?0x72b7ad:0xb5d9bf,x,-.719,(random()-.5)*18.6,.25+random()*2,.014,.04+random()*.08);
  }
  for(let i=-20;i<=20;i++)
    p.part('box',i%3?0x985b37:0xad7348,0,-.09,i*.5,lane*2,.34,.49);
  for(const s of [-1,1]) {
    for(const z of [-10,-7.5,-5,-2.5,0,2.5,5,7.5,10]) {
      p.part('box',0x513225,s*lane,0,z,.42,2.85,.42);
      p.part('box',0xd4a85f,s*lane,1.42,z,.51,.12,.51);
      if(Math.abs(z)===10) {
        p.part('barrel',0x6c3825,s*lane,2.2,z,.15,3.35,.15);
        p.part('barrel',0xd34424,s*lane,3.33,z,.89,1.1,.89);
        p.part('peak',0x49342b,s*lane,4,z,1.1,.4,1.1);
      }
    }
    for(const h of [.49,1.12]) p.part('box',0x863725,s*lane,h,0,.21,.18,20.4);
    for(const x of [-5,0,5]) p.part('box',0x573627,x,-.46,s*5,.6,.66,10);
    for(let i=0;i<200;i++) {
      const x=(random()-.5)*(edge*2+10);
      if(Math.abs(x)<lane+2) continue;
      p.part('peak',i%2?0xb5a554:0x6f8438,x,.21,s*(bank+random()*1.18),.23,.6+random(),.21,0,.26);
    }
  }
}

export function daylight(scene:T.Scene) {
  scene.background = new T.Color(0xffdeb0);
  scene.fog = new T.FogExp2(0xf3d6af,.0105);
  const sky = new T.Mesh(new T.SphereGeometry(245,40,32),new T.ShaderMaterial({
    side:T.BackSide, depthWrite:false,
    uniforms:{dusk:{value:0}},
    vertexShader:`varying vec3 v; void main(){v=position; gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.);}`,
    fragmentShader:`uniform float dusk; varying vec3 v; void main(){
      vec3 n=normalize(v);
      float a=max(dot(n,normalize(vec3(-.56,.31,-1.))),0.);
      vec3 col=mix(vec3(1.,.73,.44),vec3(.15,.39,.56),smoothstep(-.02,.72,n.y));
      col+=vec3(1.,.68,.32)*pow(a,26.)*.64+vec3(2.)*smoothstep(.998,.9986,a);
      vec3 evening=mix(vec3(.44,.14,.085),vec3(.018,.033,.105),smoothstep(-.04,.49,n.y));
      evening+=vec3(.96,.92,.72)*smoothstep(.997,.998,a);
      gl_FragColor=vec4(mix(col,evening,dusk),1.);
      #include <colorspace_fragment>
    }`,
  }));
  scene.add(sky,new T.HemisphereLight(0xd9e8ff,0x5a4c3f,0.92));
  const sun=new T.DirectionalLight(0xffdfad,2.85);
  sun.position.set(-34,48,-28);
  sun.castShadow=true;
  sun.shadow.mapSize.set(2048,2048);
  sun.shadow.bias=-0.00045;
  sun.shadow.normalBias=0.035;
  const sc=sun.shadow.camera;
  sc.near=6; sc.far=140;
  sc.left=-36; sc.right=36; sc.top=36; sc.bottom=-36;
  scene.add(sun,sun.target);
  return {sky,sun};
}
