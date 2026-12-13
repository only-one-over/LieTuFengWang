import type { Field } from '../battle/fields';
import * as T from 'three';
import { CampaignState } from '../rules/gameState';
import { Point, roads } from '../rules/travel';
import { Parts } from '../battle/models';

export const unit=.04, tilt=.69, lift=Math.sqrt(1-tilt*tilt);
export const X=(x:number)=>(x-640)*unit;
export const Z=(y:number)=>(y-360)*unit/tilt;
const limit=(v:number)=>Math.min(1,Math.max(0,v));
const sq=(v:number)=>v*v;
const {sin,cos,abs}=Math;

const woodland=(x:number,y:number)=>sin(x*.035+y*.011)+cos(y*.031-x*.009)+sin(x*.066+y*.071)*.55;

function water(x:number,y:number) {
  const coast=1140+45*sin(y*.018)+23*cos(y*.042)+45*sin(y*.007);
  const river=400+39*sin(x*.009)+21*cos(x*.022)+54*sin(x*.0042);
  const north=182+48*sin(x*.012)+25*sin(x*.023);
  return Math.min(coast-x,abs(y-river)-10,abs(y-north)-5,
    Math.hypot(x-812,(y-570)*.82)-32,Math.hypot(x-997,y-330)-21);
}

export class Relief {
  constructor(private c:CampaignState) {}

  roadDistance(x:number,y:number) {
    let best=Infinity;
    for(const [i,j] of roads) {
      const a=this.c.cities[i],b=this.c.cities[j];
      const dx=b.x-a.x,dy=b.y-a.y;
      const t=limit(((x-a.x)*dx+(y-a.y)*dy)/(dx*dx+dy*dy));
      best=Math.min(best,sq(x-a.x-dx*t)+sq(y-a.y-dy*t));
    }
    return Math.sqrt(best);
  }

  height(x:number,y:number) {
    let town=Infinity;
    for(const city of this.c.cities) town=Math.min(town,sq(city.x-x)+sq(city.y-y));
    if(town<40*40) return 6;
    const blend=limit((Math.sqrt(town)-40)/26);
    const channel=water(x,y);
    if(channel<-6) return 6-14*blend;
    const ridge=limit((494-x)/263)+.78*limit((135-y)/97)+.62*limit((y-554)/145);
    const fold=sin(.021*x+.007*y)+.62*cos(.037*y-.017*x)+.31*sin(.07*x+.034*y);
    const valley=limit((this.roadDistance(x,y)-8)/46);
    const hill=(.45+.55*abs(fold))*(.5+.5*cos(.03*x+.015*y));
    const top=6+fold*2.4+valley*(ridge*54*hill+6*sin(x*.019+y*.04));
    const h=-7+(Math.max(3,top)+7)*limit((channel+5)/12);
    return 6+(h-6)*blend;
  }

  floor(p:Point) { return Math.max(1.6,this.height(p.x,p.y)); }

  private *segments() {
    for(const [i,j] of roads) {
      const a=this.c.cities[i],b=this.c.cities[j];
      const dx=b.x-a.x,dy=b.y-a.y;
      const count=Math.ceil(Math.hypot(dx,dy)/5);
      const yaw=Math.atan2(dx,-dy/tilt);
      for(let k=0;k<count;k++) {
        const t=(k+.5)/count, x=a.x+dx*t,y=a.y+dy*t;
        const h=this.height(x,y), bridge=h<3.4;
        yield {x,y,h,bridge,yaw,length:Math.hypot(dx,dy/tilt)*unit/count};
      }
    }
  }

  encounter(a:Point,b:Point):Field {
    for(const p of this.segments()) {
      if(p.bridge && (Math.hypot(p.x-a.x,p.y-a.y)<64 || Math.hypot(p.x-b.x,p.y-b.y)<64)) return 'bridge';
    }
    const x=(a.x+b.x)/2,y=(a.y+b.y)/2;
    if(this.c.cities.some(t=>Math.hypot(t.x-x,t.y-y)<73)) return 'village';
    if(this.height(x,y)>15 || x<455 || y<135) return 'ridge';
    if(woodland(x,y)>.28) return 'grove';
    return 'plain';
  }

  build(scene:T.Scene,parts:Parts) {
    let seed=7345;
    const random=()=>((seed=Math.imul(seed,1664525)+1013904223>>>0)/4294967296);
    const nx=226, ny=140;
    const vertices:number[]=[], colors:number[]=[], faces:number[]=[];
    for(let j=0;j<=ny;j++) for(let i=0;i<=nx;i++) {
      const x=i*6-38+random()*2.6, y=j*6-60+random()*2.6;
      const h=this.height(x,y);
      const grain=.5+.23*sin(.015*x+.03*y)+.17*cos(.047*x-.015*y)+.1*sin(x*.1+y*.071);
      const color=new T.Color(y<235?0xc6a25c:0xb7a967).lerp(new T.Color(y<430?0x859151:0x56815a),grain);
      if(h<3.4) color.lerp(new T.Color(0xe6c589),.83);
      if(h>12) color.lerp(new T.Color(0x637c51),limit((h-12)/12));
      if(h>23) color.lerp(new T.Color(0x627076),limit((h-23)/18));
      if(h>45) color.lerp(new T.Color(0xe1e2c9),limit((h-45+random()*6)/18));
      color.multiplyScalar(.9+random()*.15);
      vertices.push(X(x),h*unit,Z(y));
      colors.push(color.r,color.g,color.b);
      if(i<nx && j<ny) {
        const k=j*(nx+1)+i,l=k+nx+1;
        if(random()>.5) faces.push(k,l,k+1,k+1,l,l+1);
        else faces.push(k,l,l+1,k,l+1,k+1);
      }
    }
    const geo=new T.BufferGeometry();
    geo.setAttribute('position',new T.Float32BufferAttribute(vertices,3));
    geo.setAttribute('color',new T.Float32BufferAttribute(colors,3));
    geo.setIndex(faces);
    geo.computeVertexNormals();
    scene.add(new T.Mesh(geo,new T.MeshLambertMaterial({flatShading:true,vertexColors:true})));
    const sea=new T.PlaneGeometry(64,56,120,96).rotateX(-Math.PI/2);
    const v=sea.attributes.position, blues:number[]=[];
    for(let i=0;i<v.count;i++) {
      const depth=-water(v.getX(i)/unit+640,v.getZ(i)/unit*tilt+360);
      const blue=new T.Color(0x55b2aa).lerp(new T.Color(0x285e79),limit(depth/75));
      blue.multiplyScalar(.88+random()*.18);
      blues.push(blue.r,blue.g,blue.b);
    }
    sea.setAttribute('color',new T.Float32BufferAttribute(blues,3));
    scene.add(new T.Mesh(sea,new T.MeshLambertMaterial({vertexColors:true})));

    // A separate strip conforms to the relief. River crossings get decks and rails.
    for(const {x,y,h,bridge,yaw,length} of this.segments()) {
        const floor=Math.max(h,3.6)*unit;
        parts.origin(X(x),floor,Z(y),yaw);
        parts.part('box',bridge?0x8d5031:0xe0b879,0,-.024,0,bridge?.4:.25,.118,length+.03);
        if(bridge) {
          for(const side of [-1,1]) {
            parts.part('box',0x693e2f,side*.19,.098,0,.025,.046,length+.02);
            parts.part('box',0x523329,side*.19,.038,0,.046,.21,.038);
          }
        }
    }
    for(let i=0;i<3900;i++) {
      const x=random()*1330-25, y=random()*800-40;
      const h=this.height(x,y);
      if(h<0) {
        parts.origin(X(x),.008,Z(y));
        parts.part('box',0x9fd6c6,0,0,0,random()*.59+.1,.009,.031);
        continue;
      }
      if(h<3.5 || this.roadDistance(x,y)<14 || h>45 || this.c.cities.some(t=>sq(t.x-x)+sq(t.y-y)<sq(51))) continue;
      const density=woodland(x,y);
      parts.origin(X(x),unit*h,Z(y),random()*6);
      if(density>.28) {
        const r=(.34+random()*.48)*(h>25?.7:1);
        parts.part('barrel',0x475831,0,.013,0,r*.92,.055,r*.91);
        parts.part('box',0x62432d,0,.14,0,.061,.33,.065);
        const autumn=y<270 && random()<.42;
        parts.part('peak',autumn?0xa3632f:0x285442,0,r*.58,0,r*.81,r*1.14,r*.81);
        parts.part('peak',autumn?0xe7a339:0x427651,0,r*.98,0,r*.65,r*.98,r*.65);
      } else if(h>16 && random()<.45) {
        parts.part('barrel',0x6f765e,0,.08,0,.5,.42,.46,.3);
      } else if(h>4 && h<9 && random()<.14) {
        for(let q=-1;q<=1;q++) parts.part('box',q===0?0xb78a40:0xd0aa54,q*.19,.015,0,.16,.04,.72);
      }
    }
  }
}
