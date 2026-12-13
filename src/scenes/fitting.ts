import * as T from 'three';
import { Atlas } from '../battle/atlas';
import type { Outfit } from '../rules/items';

export class Fitting {
  private scene=new T.Scene();
  private models=new Atlas(this.scene,1,true);
  private camera=new T.OrthographicCamera(-2,2,2,-2,.1,40);

  draw(renderer:T.WebGLRenderer,w:Outfit,ride:boolean,angle:number) {
    const src=renderer.domElement,side=Math.min(src.width,src.height);
    const r=ride?1.98:1.37;
    const cam=this.camera;
    cam.right=r*src.width/side;
    cam.left=-cam.right;
    cam.top=r*src.height/side;
    cam.bottom=-cam.top;
    cam.position.set(0,3,9);
    cam.lookAt(0,ride?1.52:1.12,0);
    cam.updateProjectionMatrix();
    this.scene.background=new T.Color(0x182d2a);
    this.models.reset();
    this.models.dressed(w,ride,0,0,0,angle,1,24,25,24,25);
    this.models.flush();
    renderer.render(this.scene,cam);
    const canvas=document.createElement('canvas');
    canvas.width=canvas.height=480;
    canvas.getContext('2d')!.drawImage(src,(src.width-side)/2,(src.height-side)/2,side,side,0,0,480,480);
    return canvas;
  }
  dispose() {
    this.models.dispose();
    this.scene.traverse(obj=>{
      if(obj instanceof T.InstancedMesh) {
        obj.dispose();
        obj.geometry.dispose();
        obj.material.dispose();
      }
    });
  }
}
