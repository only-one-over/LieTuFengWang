import {clips} from '../battle/clips';
import * as T from 'three';
import { Atlas } from '../battle/atlas';
import type { Outfit } from '../rules/items';
import { BatSystem, type GeneralSkin } from '../bat/batMesh';
import { QUALITY_PRESETS } from '../rules/graphics';
import { createBattleEnvironment } from '../battle/realism';

const heroTransform = new T.Object3D();

export class Fitting {
  private scene=new T.Scene();
  private models=new Atlas(this.scene,1,true);
  private camera=new T.OrthographicCamera(-2,2,2,-2,.1,40);
  private bat=new BatSystem();
  private skin: GeneralSkin;
  private qualityApplied = false;
  private envTex?: T.Texture;
  private pending?: {
    canvas: HTMLCanvasElement;
    renderer: T.WebGLRenderer;
    w: Outfit;
    ride: boolean;
    angle: number;
    restore?: () => void;
  };

  constructor(skin: GeneralSkin = 'ShenHeng') {
    this.skin = skin;
    // Balanced cinematic 3-point studio lighting paired with studio IBL environment map
    const hemi = new T.HemisphereLight(0xd9e8ff, 0x3b332c, 0.78);
    const key = new T.DirectionalLight(0xffe4bc, 2.55);
    key.position.set(4, 7, 8);
    const rim = new T.DirectionalLight(0x84b6e8, 1.15);
    rim.position.set(-6, 5, -7);
    this.scene.add(hemi, key, rim);
    void this.bat.load('./bat', this.scene, 2, [skin]).then(() => {
      if (this.pending) {
        const p = this.pending;
        this.pending = undefined;
        this.paint(p.canvas, p.renderer, p.w, p.ride, p.angle);
        p.restore?.();
      }
    }).catch(() => {
      // Keep Atlas fallback cleanly if ./bat is unavailable
    });
  }

  private paint(canvas: HTMLCanvasElement, renderer: T.WebGLRenderer, w: Outfit, ride: boolean, angle: number) {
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
    if (!this.envTex) {
      this.envTex = createBattleEnvironment(renderer, true);
      this.scene.environment = this.envTex;
      this.scene.environmentIntensity = 1.05;
    }
    this.scene.background=new T.Color(0x162426);
    this.models.reset();
    const useBat = this.bat.hasSkin(this.skin);
    this.models.dressed(w,ride,0,0,0,angle,1,clips.idle.start,clips.idle.start+1,clips.idle.start,clips.idle.start+1,0,2,undefined,false,.78,undefined,useBat);
    this.models.flush();
    if (useBat) {
      if (!this.qualityApplied) {
        this.qualityApplied = true;
        this.bat.applyQuality(QUALITY_PRESETS.ultra, renderer.capabilities.getMaxAnisotropy());
      }
      this.bat.resetAll();
      const hy = ride ? 0.84 : 0;
      heroTransform.position.set(0, hy, 0);
      heroTransform.rotation.set(0, -angle + Math.PI, 0, 'YXZ');
      heroTransform.scale.setScalar(1);
      heroTransform.updateMatrix();
      const idleClip = this.bat.manifest.clips.idle;
      const rideClip = this.bat.manifest.clips.ride_legs;
      const uFrame = ride && rideClip ? rideClip.start : idleClip.start;
      const uNext = uFrame;
      this.bat.pushUnit(this.skin, 0, heroTransform.matrix, uFrame, uNext, ride && rideClip ? rideClip.start : -1, ride && rideClip ? rideClip.start : -1, true);
      this.bat.flushAll();
    }
    renderer.render(this.scene,cam);
    const ctx = canvas.getContext('2d')!;
    ctx.imageSmoothingEnabled = true;
    ctx.imageSmoothingQuality = 'high';
    ctx.clearRect(0, 0, canvas.width, canvas.height);
    ctx.drawImage(src,(src.width-side)/2,(src.height-side)/2,side,side,0,0,canvas.width,canvas.height);
  }

  draw(renderer:T.WebGLRenderer,w:Outfit,ride:boolean,angle:number,restore?:()=>void) {
    const canvas=document.createElement('canvas');
    canvas.width=canvas.height=720;
    this.paint(canvas, renderer, w, ride, angle);
    if (!this.bat.hasSkin(this.skin)) {
      this.pending = { canvas, renderer, w, ride, angle, restore };
    } else {
      this.pending = undefined;
    }
    return canvas;
  }
  dispose() {
    this.pending = undefined;
    this.envTex?.dispose();
    this.bat.dispose();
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
