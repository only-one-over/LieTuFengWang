import type { Point } from './combat';

export const shapes={line:'横阵',wedge:'锥阵',box:'方阵',loose:'散阵'};
export type Formation=keyof typeof shapes;

// Local +z points toward the rear. A drag defines the front rank from left to right.
export function ranks(size:number,shape:Formation,width=0) {
  const spacing=shape==='loose'?3.6:2.05;
  const ratio=shape==='box'?1:shape==='wedge'?2:5;
  const preferred=width?1+Math.round(width/spacing):Math.ceil(Math.sqrt(size*ratio));
  const columns=Math.min(size,Math.max(Math.ceil(size/36),Math.min(70,preferred)));
  const slots:Point[]=[];
  for(let row=0;slots.length<size;row++) {
    const n=Math.min(shape==='wedge'?row*2+1:columns,columns,size-slots.length);
    for(let i=0;i<n;i++) slots.push({x:(i-(n-1)/2)*spacing,z:row*spacing});
  }
  return slots;
}

export function placement(a:Point,b:Point) {
  const width=Math.hypot(b.x-a.x,b.z-a.z);
  if(width<4) return {point:a,yaw:0,width:0};
  return {point:{x:(a.x+b.x)/2,z:(a.z+b.z)/2},yaw:Math.atan2(b.z-a.z,b.x-a.x),width};
}
