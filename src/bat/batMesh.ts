/** GPU Bone Animation Texture (BAT) Instanced Renderer for Three.js WebGL 2.
 *
 * All skinned meshes share ONE RGBA16F DataTexture storing 3x4 affine skinning matrices
 * (Pose @ InvBind in Y-up space). Hundreds to thousands of animated characters render
 * in a handful of GPU instanced draw calls with smooth 1/2/4-bone skinning, normal-map
 * tangent transformation, upper/lower-body clip blending, and animated shadows.
 */
import * as THREE from 'three';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';
import type { QualityPreset } from '../rules/graphics';

export type GeneralSkin = 'HanShuo' | 'ShenHeng' | 'LuQingheng';

/** Map campaign army/officer name to its corresponding Hunyuan3D-2 Mini BAT skin. */
export function officerSkin(armyOrName: string): GeneralSkin {
  if (armyOrName === '北地游骑' || armyOrName === '韩朔') return 'HanShuo';
  if (armyOrName === '荆楚弓营' || armyOrName === '陆青蘅') return 'LuQingheng';
  return 'ShenHeng';
}

export interface BatClipInfo {
  start: number;
  count: number;
  loop: boolean;
}

export interface BatSkinFileInfo {
  file: string;
  verts: number;
  tris: number;
  kb: number;
}

export interface BatManifest {
  bones: string[];
  numBones: number;
  legBoneStart: number;
  frames: number;
  fps: number;
  texWidth: number;
  texHeight: number;
  format: string;
  bytes: number;
  clips: Record<string, BatClipInfo>;
  skins: Record<string, { lod0: BatSkinFileInfo; lod1: BatSkinFileInfo }>;
}

interface BatUniforms {
  uBatTex: { value: THREE.DataTexture };
  uLegBoneStart: { value: number };
  uMaxBones: { value: number };
  uTexBias: { value: number };
}

const BAT_GLSL_COMMON = /* glsl */ `
uniform highp sampler2D uBatTex;
uniform int uLegBoneStart;
uniform int uMaxBones;
attribute vec4 aBatFrame;
attribute vec4 skinIndex;
attribute vec4 skinWeight;

mat4 batFetchBone(int boneIdx, int frameRow) {
  int col = boneIdx * 3;
  vec4 r0 = texelFetch(uBatTex, ivec2(col + 0, frameRow), 0);
  vec4 r1 = texelFetch(uBatTex, ivec2(col + 1, frameRow), 0);
  vec4 r2 = texelFetch(uBatTex, ivec2(col + 2, frameRow), 0);
  return mat4(
    vec4(r0.x, r1.x, r2.x, 0.0),
    vec4(r0.y, r1.y, r2.y, 0.0),
    vec4(r0.z, r1.z, r2.z, 0.0),
    vec4(r0.w, r1.w, r2.w, 1.0)
  );
}

mat4 batSampleBone(int boneIdx) {
  bool useLeg = (boneIdx >= uLegBoneStart) && (aBatFrame.z >= 0.0);
  float f = useLeg ? aBatFrame.z : aBatFrame.x;
  int f0 = int(floor(f));
  int f1 = int(useLeg ? aBatFrame.w : aBatFrame.y);
  float t = fract(f);
  mat4 m0 = batFetchBone(boneIdx, f0);
  if (f0 == f1 || t < 0.001) return m0;
  mat4 m1 = batFetchBone(boneIdx, f1);
  return m0 * (1.0 - t) + m1 * t;
}

mat4 batSkinMatrix() {
  mat4 m = batSampleBone(int(skinIndex.x)) * skinWeight.x;
  if (uMaxBones >= 2 && skinWeight.y > 0.001) {
    m += batSampleBone(int(skinIndex.y)) * skinWeight.y;
  }
  if (uMaxBones >= 4) {
    if (skinWeight.z > 0.001) m += batSampleBone(int(skinIndex.z)) * skinWeight.z;
    if (skinWeight.w > 0.001) m += batSampleBone(int(skinIndex.w)) * skinWeight.w;
  } else {
    float wSum = skinWeight.x + (uMaxBones >= 2 ? skinWeight.y : 0.0);
    if (wSum > 0.001) m *= (1.0 / wSum);
  }
  return m;
}
`;

function patchMaterialForBat(mat: THREE.Material, sharedUniforms: BatUniforms, isDepth: boolean): void {
  mat.customProgramCacheKey = () => (isDepth ? 'bat_depth_v1' : 'bat_pbr_v2');
  mat.onBeforeCompile = (shader) => {
    shader.uniforms.uBatTex = sharedUniforms.uBatTex;
    shader.uniforms.uLegBoneStart = sharedUniforms.uLegBoneStart;
    shader.uniforms.uMaxBones = sharedUniforms.uMaxBones;
    shader.uniforms.uTexBias = sharedUniforms.uTexBias;

    shader.vertexShader = shader.vertexShader.replace(
      '#include <common>',
      `#include <common>\n${BAT_GLSL_COMMON}`
    );

    if (!isDepth) {
      shader.vertexShader = shader.vertexShader.replace(
        '#include <beginnormal_vertex>',
        /* glsl */ `
        mat4 batSkin = batSkinMatrix();
        mat3 batNrm = mat3(batSkin);
        vec3 objectNormal = normalize(batNrm * vec3(normal));
        #ifdef USE_TANGENT
          vec3 objectTangent = normalize(batNrm * vec3(tangent.xyz));
        #endif
        `
      );
      shader.vertexShader = shader.vertexShader.replace(
        '#include <begin_vertex>',
        /* glsl */ `
        vec3 transformed = (batSkin * vec4(position, 1.0)).xyz;
        `
      );
      // Negative mipmap LOD bias keeps character faces & armor razor-sharp at oblique camera angles
      shader.fragmentShader = shader.fragmentShader.replace(
        '#include <common>',
        `#include <common>\nuniform float uTexBias;`
      );
      shader.fragmentShader = shader.fragmentShader.replace(
        '#include <map_fragment>',
        /* glsl */ `
        #ifdef USE_MAP
          vec4 sampledDiffuseColor = texture2D( map, vMapUv, uTexBias );
          diffuseColor *= sampledDiffuseColor;
        #endif
        `
      );
    } else {
      shader.vertexShader = shader.vertexShader.replace(
        '#include <begin_vertex>',
        /* glsl */ `
        mat4 batSkin = batSkinMatrix();
        vec3 transformed = (batSkin * vec4(position, 1.0)).xyz;
        `
      );
    }
  };
  mat.needsUpdate = true;
}

interface SubBatch {
  mesh: THREE.InstancedMesh;
  frameAttr: THREE.InstancedBufferAttribute;
  material: THREE.MeshStandardMaterial;
  hasNormalMap: boolean;
  isWeapon: boolean;
  tris: number;
}

export class BatSkinLot {
  private subBatches: SubBatch[] = [];
  public count = 0;

  constructor(
    private scene: THREE.Scene,
    private capacity: number,
    private sharedUniforms: BatUniforms,
    private depthMat: THREE.MeshDepthMaterial
  ) {}

  initFromGltf(root: THREE.Object3D, boneIndexByName: Map<string, number>): void {
    root.updateMatrixWorld(true);
    const skinned: THREE.SkinnedMesh[] = [];
    root.traverse((obj) => {
      if ((obj as THREE.SkinnedMesh).isSkinnedMesh) {
        skinned.push(obj as THREE.SkinnedMesh);
      }
    });

    for (const sm of skinned) {
      const geo = sm.geometry.clone();
      // Remap local glTF joint indices -> global BAT bone indices
      const localBones = sm.skeleton.bones;
      const remap = localBones.map((b) => boneIndexByName.get(b.name) ?? 0);
      const srcIdx = geo.getAttribute('skinIndex') as THREE.BufferAttribute;
      const dstIdx = new Float32Array(srcIdx.count * 4);
      for (let i = 0; i < srcIdx.count; i++) {
        dstIdx[i * 4 + 0] = remap[srcIdx.getX(i)] ?? 0;
        dstIdx[i * 4 + 1] = remap[srcIdx.getY(i)] ?? 0;
        dstIdx[i * 4 + 2] = remap[srcIdx.getZ(i)] ?? 0;
        dstIdx[i * 4 + 3] = remap[srcIdx.getW(i)] ?? 0;
      }
      geo.setAttribute('skinIndex', new THREE.BufferAttribute(dstIdx, 4));

      const frameAttr = new THREE.InstancedBufferAttribute(new Float32Array(this.capacity * 4), 4);
      frameAttr.setUsage(THREE.DynamicDrawUsage);
      geo.setAttribute('aBatFrame', frameAttr);

      const srcMat = (Array.isArray(sm.material) ? sm.material[0] : sm.material) as THREE.MeshStandardMaterial;
      const mat = srcMat.clone();
      patchMaterialForBat(mat, this.sharedUniforms, false);

      const inst = new THREE.InstancedMesh(geo, mat, this.capacity);
      inst.count = 0;
      inst.frustumCulled = false;
      inst.castShadow = true;
      inst.receiveShadow = true;
      inst.customDepthMaterial = this.depthMat;
      inst.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
      this.scene.add(inst);

      const tris = geo.index ? geo.index.count / 3 : geo.getAttribute('position').count / 3;
      const isWeapon =
        sm.name.startsWith('Weapon_') || Boolean(sm.parent && sm.parent.name.startsWith('Weapon_'));
      this.subBatches.push({
        mesh: inst,
        frameAttr,
        material: mat,
        hasNormalMap: Boolean(mat.normalMap),
        isWeapon,
        tris: Math.round(tris),
      });
    }
  }

  reset(): void {
    this.count = 0;
    for (const sb of this.subBatches) sb.mesh.count = 0;
  }

  push(
    matrix: THREE.Matrix4,
    upperFrame: number,
    upperNext: number,
    legFrame: number,
    legNext: number,
    showWeapon = true
  ): void {
    if (this.count >= this.capacity) return;
    this.count++;
    for (const sb of this.subBatches) {
      if (sb.isWeapon && !showWeapon) continue;
      const i = sb.mesh.count++;
      sb.mesh.setMatrixAt(i, matrix);
      sb.frameAttr.setXYZW(i, upperFrame, upperNext, legFrame, legNext);
    }
  }

  dispose(): void {
    for (const sb of this.subBatches) {
      this.scene.remove(sb.mesh);
      sb.mesh.dispose();
      sb.mesh.geometry.dispose();
      sb.material.map?.dispose();
      sb.material.normalMap?.dispose();
      sb.material.roughnessMap?.dispose();
      sb.material.metalnessMap?.dispose();
      sb.material.dispose();
    }
    this.subBatches.length = 0;
  }

  flush(): { drawCalls: number; triangles: number } {
    let drawCalls = 0;
    let triangles = 0;
    for (const sb of this.subBatches) {
      if (sb.mesh.count > 0) {
        sb.mesh.instanceMatrix.needsUpdate = true;
        sb.frameAttr.needsUpdate = true;
        drawCalls++;
        triangles += sb.mesh.count * sb.tris;
      }
    }
    return { drawCalls, triangles };
  }

  applyQuality(preset: QualityPreset, maxAnisotropy: number): void {
    const aniso = Math.min(Math.max(4, preset.anisotropy * 2), maxAnisotropy);
    for (const sb of this.subBatches) {
      sb.mesh.castShadow = preset.shadowMapSize > 0;
      sb.mesh.receiveShadow = preset.shadowMapSize > 0;
      if (sb.hasNormalMap) {
        const s = preset.normalMaps ? 1.15 : 0.0;
        sb.material.normalScale.set(s, s);
      }
      if (sb.material.map) {
        sb.material.map.anisotropy = aniso;
        sb.material.map.needsUpdate = true;
      }
      if (sb.material.normalMap) {
        sb.material.normalMap.anisotropy = aniso;
        sb.material.normalMap.needsUpdate = true;
      }
    }
  }
}

export class BatSystem {
  public manifest!: BatManifest;
  public texture!: THREE.DataTexture;
  public sharedUniforms!: BatUniforms;
  public ready = false;
  private disposed = false;
  private depthMat!: THREE.MeshDepthMaterial;
  private lots = new Map<string, { lod0: BatSkinLot; lod1: BatSkinLot }>();

  async load(baseUrl: string, scene: THREE.Scene, capacity: number, filterSkins?: string[]): Promise<void> {
    const manifestRes = await fetch(`${baseUrl}/bat_manifest.json`);
    if (!manifestRes.ok) throw new Error(`BAT manifest fetch failed: ${manifestRes.status}`);
    this.manifest = (await manifestRes.json()) as BatManifest;

    const binRes = await fetch(`${baseUrl}/bat_rig.bin`);
    if (!binRes.ok) throw new Error(`BAT binary fetch failed: ${binRes.status}`);
    const rawBuf = await binRes.arrayBuffer();
    if (this.disposed) return;
    const halfData = new Uint16Array(rawBuf);

    this.texture = new THREE.DataTexture(
      halfData,
      this.manifest.texWidth,
      this.manifest.texHeight,
      THREE.RGBAFormat,
      THREE.HalfFloatType
    );
    this.texture.minFilter = THREE.NearestFilter;
    this.texture.magFilter = THREE.NearestFilter;
    this.texture.generateMipmaps = false;
    this.texture.needsUpdate = true;

    this.sharedUniforms = {
      uBatTex: { value: this.texture },
      uLegBoneStart: { value: this.manifest.legBoneStart },
      uMaxBones: { value: 4 },
      uTexBias: { value: -0.65 },
    };

    this.depthMat = new THREE.MeshDepthMaterial({ depthPacking: THREE.RGBADepthPacking });
    patchMaterialForBat(this.depthMat, this.sharedUniforms, true);

    const boneIndexByName = new Map<string, number>();
    this.manifest.bones.forEach((name, idx) => boneIndexByName.set(name, idx));

    const loader = new GLTFLoader();
    const allSkins = Object.keys(this.manifest.skins);
    const skinNames = filterSkins ? allSkins.filter((s) => filterSkins.includes(s)) : allSkins;

    await Promise.all(
      skinNames.map(async (skinName) => {
        const entry = this.manifest.skins[skinName];
        const [g0, g1] = await Promise.all([
          loader.loadAsync(`${baseUrl}/${entry.lod0.file}`),
          loader.loadAsync(`${baseUrl}/${entry.lod1.file}`),
        ]);
        if (this.disposed) return;
        const lod0 = new BatSkinLot(scene, capacity, this.sharedUniforms, this.depthMat);
        lod0.initFromGltf(g0.scene, boneIndexByName);
        const lod1 = new BatSkinLot(scene, capacity, this.sharedUniforms, this.depthMat);
        lod1.initFromGltf(g1.scene, boneIndexByName);
        this.lots.set(skinName, { lod0, lod1 });
      })
    );
    if (!this.disposed) this.ready = true;
  }

  hasSkin(skin: string): boolean {
    return this.ready && !this.disposed && this.lots.has(skin);
  }

  dispose(): void {
    this.disposed = true;
    this.ready = false;
    for (const pair of this.lots.values()) {
      pair.lod0.dispose();
      pair.lod1.dispose();
    }
    this.lots.clear();
    this.texture?.dispose();
    this.depthMat?.dispose();
  }

  sampleClip(clipName: string, timeSec: number): [number, number] {
    const c = this.manifest.clips[clipName] ?? this.manifest.clips.idle;
    const raw = timeSec * this.manifest.fps;
    if (c.loop) {
      const local = ((raw % c.count) + c.count) % c.count;
      const f0 = Math.floor(local);
      const f1 = (f0 + 1) % c.count;
      return [c.start + local, c.start + f1];
    } else {
      const local = Math.min(c.count - 1, ((raw % (c.count + 6)) + c.count + 6) % (c.count + 6));
      const f0 = Math.floor(local);
      const f1 = Math.min(c.count - 1, f0 + 1);
      return [c.start + local, c.start + f1];
    }
  }

  resetAll(): void {
    for (const pair of this.lots.values()) {
      pair.lod0.reset();
      pair.lod1.reset();
    }
  }

  pushUnit(
    skin: string,
    lod: 0 | 1,
    matrix: THREE.Matrix4,
    upperFrame: number,
    upperNext: number,
    legFrame = -1,
    legNext = -1,
    showWeapon = true
  ): void {
    const pair = this.lots.get(skin);
    if (!pair) return;
    (lod === 0 ? pair.lod0 : pair.lod1).push(matrix, upperFrame, upperNext, legFrame, legNext, showWeapon);
  }

  flushAll(): { drawCalls: number; triangles: number; lod0Units: number; lod1Units: number } {
    let drawCalls = 0;
    let triangles = 0;
    let lod0Units = 0;
    let lod1Units = 0;
    for (const pair of this.lots.values()) {
      lod0Units += pair.lod0.count;
      lod1Units += pair.lod1.count;
      const s0 = pair.lod0.flush();
      const s1 = pair.lod1.flush();
      drawCalls += s0.drawCalls + s1.drawCalls;
      triangles += s0.triangles + s1.triangles;
    }
    return { drawCalls, triangles, lod0Units, lod1Units };
  }

  applyQuality(preset: QualityPreset, maxAnisotropy: number): void {
    this.sharedUniforms.uMaxBones.value = preset.batMaxBones;
    for (const pair of this.lots.values()) {
      pair.lod0.applyQuality(preset, maxAnisotropy);
      pair.lod1.applyQuality(preset, maxAnisotropy);
    }
  }
}
