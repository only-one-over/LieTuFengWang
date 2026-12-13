import { Parts } from '../battle/models';
import { Structure } from '../rules/building';

export function district(p:Parts,k:Structure,rank:number,x:number,y:number,z:number,size=1) {
  p.origin(x,y,z);
  const wood=0x673a25, tile=0x354b50, red=0xa43f2b, brass=0xedad47;
  const box=(c:number,a:number,b:number,d:number,w:number,h:number,l:number,pitch=0,roll=0)=>
    p.part('box',c,a*size,b*size,d*size,w*size,h*size,l*size,pitch,roll);
  const roof=(base:number,width:number,depth:number)=>{
    for(const s of [-1,1]) {
      box(tile,0,base+.27,s*depth*.24,width,.19,depth*.58,s*.42);
      box(wood,0,base,s*depth*.49,width+.06,.13,.14);
      for(const j of [-1,1]) box(brass,j*(width*.5-.09),base+.08,s*depth*.49,.48,.14,.18,0,j*.43);
    }
    box(0x243538,0,base+.58,0,width+.24,.21,.21);
  };
  box(0x988265,0,.09,0,3.86,.18,3.18);
  if(k==='home') {
    box(0xe8cf9a,0,1.01,-.26,2.82,1.71,1.96);
    box(wood,0,.34,-.26,2.95,.3,2.08);
    for(const s of [-1,1]) {
      box(red,s*1.32,1,.78,.14,1.65,.14);
      box(wood,s*.85,1.19,.74,.6,.66,.08);
      for(let i=-1;i<=1;i++) box(0xf4bf66,s*.85+i*.16,1.19,.79,.108,.51,.045);
      box(wood,s*1.66,.48,1.09,.08,.6,1.02);
      box(wood,s*1.19,.48,1.52,.98,.6,.09);
    }
    box(wood,0,.91,.77,.74,1.48,.12);
    box(brass,.14,.86,.85,.09,.11,.08);
    box(0x918678,.92,2.26,-.55,.41,1.16,.43);
    box(0x4a4a3f,.92,2.85,-.55,.49,.14,.49);
    roof(1.84,3.65,2.92);
    box(red,0,1.72,.85,.59,.18,.095);
  } else if(k==='grove') {
    box(0x778641,0,.2,0,3.6,.1,3.05);
    for(const a of [-1,1]) for(const b of [-1,1]) {
      const x=a*.91,z=b*.77,h=1.46+.17*a+.1*b;
      box(wood,x,.78,z,.21,1.2,.21);
      p.part('round',a*b>0?0x91ab51:0x4b8249,x*size,h*size,z*size,1.62*size,1.43*size,1.56*size);
      for(let i=0;i<5;i++) {
        const theta=i*1.26;
        p.part('round',i%2?0xffb544:0xda5033,(x+.62*Math.sin(theta))*size,(h+.23*Math.cos(theta*2))*size,
          (z+.62*Math.cos(theta))*size,.31*size,.32*size,.31*size);
      }
    }
  } else if(k==='stall') {
    for(const d of [-1,1]) {
      box(wood,d*1.42,1.17,0,.12,2.1,.12);
      box(red,d*1.44,1.53,.73,.26,.42,.26);
      box(brass,d*1.44,1.27,.73,.055,.19,.06);
    }
    for(let i=-3;i<=3;i++) {
      const c=i%2?0xcf6136:0xf0cf8d;
      box(c,i*.48,2.18,0,.49,.11,2.34,.19);
      box(c,i*.48,1.8,1.11,.49,.34,.09);
    }
    box(wood,0,.58,.35,2.91,.84,1.28);
    for(let i=-3;i<=3;i++) {
      box(i%2?0x75a573:0xede2a7,i*.38,1.15,.46,.33,.32,.82);
      box(brass,i*.38,1.16,.48,.055,.34,.84);
    }
  } else if(k==='farm') {
    box(0x5c9794,0,.19,0,3.52,.04,2.88);
    for(let i=-2;i<=2;i++) {
      box(0x664c2c,i*.65,.24,0,.38,.12,2.66);
      for(let j=-2;j<=2;j++) box(j%2?0xb9bf54:0x82953d,i*.65,.37+.05*rank,j*.52,.33,.24+.12*rank,.41,0,j*.09);
    }
    for(const a of [-1,1]) {
      box(wood,1.68*a,.94,-1.34,.12,1.58,.12);
      box(0xd9b168,0,1.25,-1.34,3.68,.09,.09);
    }
  } else if(k==='granary') {
    for(const [a,d] of [[-.8,.44],[.8,.44],[0,-.76]].slice(0,rank)) {
      for(const [shape,c,b,w,h] of [['barrel',0xc48f46,1.04,1.49,1.76],['barrel',wood,.36,1.5,.12],
        ['barrel',wood,1.68,1.42,.14],['peak',0xe3ad52,2.33,2.05,.99]] as const)
        p.part(shape,c,a*size,b*size,d*size,w*size,h*size,w*size);
      box(wood,a,.92,d+.68,.6,.96,.1);
      box(brass,a,1.08,d+.74,.27,.31,.04);
    }
  } else if(k==='guild') {
    for(const s of [-1,1]) box(wood,s*1.48,1.32,0,.14,2.48,.14);
    for(let i=-3;i<=3;i++) {
      const c=i%2?0xeac474:0x248779;
      box(c,i*.49,2.43,0,.5,.13,2.73,.22);
      box(c,i*.49,1.98,1.34,.5,.35,.09);
    }
    box(wood,0,.56,.58,3.32,.86,1.05);
    for(let i=-2;i<=2;i++) for(let n=0;n<rank;n++)
      box([red,brass,0x73ae94][(i+n+3)%3],i*.59,1.06+n*.19,.59,.53,.18,.89);
  } else {
    const tower=k==='tower', floors=tower?rank+1:k==='academy'&&rank===3?2:1;
    for(let j=0;j<floors;j++) {
      const b=.18+j*1.61, w=tower?1.72:2.82-j*.5;
      box(tower?wood:0xe4c58a,0,b+.79,0,w,1.58,1.73);
      for(const s of [-1,1]) for(const t of [-1,1]) box(red,s*w*.5,b+.82,t*.93,.17,1.66,.18);
      box(wood,0,b+.73,.89,w*.55,1.46,.1);
      for(let i=-2;i<=2;i++) box(brass,i*w*.097,b+1,.96,.09,.51,.06);
      if(tower) box(0xa85531,0,b+.52,1.15,2.52,.18,.19);
      roof(b+1.52,w+.76,2.57);
    }
    if(k==='mill') {
      box(0x5793a2,0,.21,1.26,3.82,.05,.6);
      const r=.74+.11*rank;
      for(let i=0;i<12;i++) {
        const a=i*Math.PI/6;
        box(wood,.53+Math.cos(a)*r,1.26+Math.sin(a)*r,1.32,.19,r*.56,.48,0,a);
        if(i<6) box(0xb66c36,.53,1.26,1.32,2*r,.09,.15,0,a);
      }
      box(brass,.53,1.26,1.32,.26,.26,.72);
    } else for(const s of [-1,1]) {
      box(red,s*1.36,1.61,1.25,.38,.83,.31);
      box(brass,s*1.36,1.3,1.25,.39,.09,.33);
    }
  }
  for(let i=0;i<rank;i++) box(brass,(i-(rank-1)/2)*.38,.12,1.61,.23,.12,.06);
}
