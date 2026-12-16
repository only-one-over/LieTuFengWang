/** Realistic Three.js r187 rendering utilities:
 * - Procedural sunlit sky + warm earth IBL (PMREMGenerator) so PBR armor/blades reflect real sky & gold light
 * - Procedural tileable soil/grass/gravel albedo + tangent-space Normal + Roughness maps (zero external files)
 * - ACES Filmic tone mapping & soft PCF shadow setup
 */
import * as T from 'three';

export function configureRendererRealism(renderer: T.WebGLRenderer, exposure = 1.04): void {
  renderer.outputColorSpace = T.SRGBColorSpace;
  renderer.toneMapping = T.ACESFilmicToneMapping;
  renderer.toneMappingExposure = exposure;
  renderer.shadowMap.enabled = true;
  renderer.shadowMap.type = T.PCFShadowMap;
}

/** Generate a prefiltered HDR-like sky & earth environment cubemap for crisp PBR metal & armor reflections. */
export function createBattleEnvironment(renderer: T.WebGLRenderer, studio = false): T.Texture {
  const pmrem = new T.PMREMGenerator(renderer);
  pmrem.compileEquirectangularShader();

  const envScene = new T.Scene();
  // Procedural sky dome with bright directional sun lobe, cool zenith, dusty horizon, and grounded earth bounce
  const domeGeo = new T.SphereGeometry(40, 32, 24);
  const domeMat = new T.ShaderMaterial({
    side: T.BackSide,
    uniforms: {
      uStudio: { value: studio ? 1.0 : 0.0 },
    },
    vertexShader: `
      varying vec3 vDir;
      void main() {
        vDir = normalize(position);
        gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
      }
    `,
    fragmentShader: `
      uniform float uStudio;
      varying vec3 vDir;
      void main() {
        vec3 d = normalize(vDir);
        vec3 sunDir = normalize(vec3(-0.52, 0.62, -0.44));
        vec3 rimDir = normalize(vec3(0.65, 0.35, 0.65));

        // Outdoor golden-hour battlefield sky & warm earth bounce
        vec3 zenith = vec3(0.24, 0.44, 0.72);
        vec3 horizon = vec3(0.92, 0.78, 0.58);
        vec3 ground = vec3(0.24, 0.19, 0.14);
        vec3 skyCol = d.y >= 0.0
          ? mix(horizon, zenith, pow(clamp(d.y, 0.0, 1.0), 0.55))
          : mix(horizon * 0.55, ground, clamp(-d.y * 2.5, 0.0, 1.0));

        float sunDot = max(dot(d, sunDir), 0.0);
        skyCol += vec3(3.8, 3.0, 2.0) * pow(sunDot, 24.0);
        skyCol += vec3(1.1, 0.85, 0.55) * pow(sunDot, 4.0) * 0.45;
        skyCol += vec3(0.42, 0.58, 0.78) * pow(max(dot(d, rimDir), 0.0), 8.0);

        // Studio portrait probe for Fitting room
        vec3 stKey = vec3(2.8, 2.4, 1.9) * pow(max(dot(d, normalize(vec3(0.45, 0.65, 0.75))), 0.0), 14.0);
        vec3 stRim = vec3(1.2, 1.6, 2.2) * pow(max(dot(d, normalize(vec3(-0.65, 0.45, -0.65))), 0.0), 10.0);
        vec3 stBase = mix(vec3(0.16, 0.18, 0.20), vec3(0.55, 0.62, 0.68), smoothstep(-0.3, 0.8, d.y));
        vec3 studioCol = stBase + stKey + stRim;

        gl_FragColor = vec4(mix(skyCol, studioCol, uStudio), 1.0);
      }
    `,
  });
  envScene.add(new T.Mesh(domeGeo, domeMat));

  const rt = pmrem.fromScene(envScene, 0.035);
  domeGeo.dispose();
  domeMat.dispose();
  pmrem.dispose();
  return rt.texture;
}

export interface TerrainTextureSet {
  map: T.CanvasTexture;
  normalMap: T.CanvasTexture;
  roughnessMap: T.CanvasTexture;
  dispose: () => void;
}

/** Synthesize tileable organic soil/earth albedo modulation + tangent normal + roughness maps. */
export function createTerrainTextures(maxAnisotropy: number, repeats = 6): TerrainTextureSet {
  const size = 256;
  const hField = new Float32Array(size * size);

  // Tileable multi-octave value noise (periodic modulo wrap!)
  const hash = (x: number, y: number, seed: number) => {
    const n = Math.imul((x & 255) + 37, 374761393) ^ Math.imul((y & 255) + 17, 668265263) ^ seed;
    return (((Math.imul(n ^ (n >>> 13), 1274126177)) >>> 0) / 4294967296);
  };
  const samplePeriodic = (u: number, v: number, freq: number, seed: number) => {
    const x = u * freq;
    const y = v * freq;
    const x0 = Math.floor(x) % freq;
    const y0 = Math.floor(y) % freq;
    const x1 = (x0 + 1) % freq;
    const y1 = (y0 + 1) % freq;
    const fx = x - Math.floor(x);
    const fy = y - Math.floor(y);
    const sx = fx * fx * (3 - 2 * fx);
    const sy = fy * fy * (3 - 2 * fy);
    const a = hash(x0, y0, seed);
    const b = hash(x1, y0, seed);
    const c = hash(x0, y1, seed);
    const d = hash(x1, y1, seed);
    return (a * (1 - sx) + b * sx) * (1 - sy) + (c * (1 - sx) + d * sx) * sy;
  };

  for (let y = 0; y < size; y++) {
    const v = y / size;
    for (let x = 0; x < size; x++) {
      const u = x / size;
      const n1 = samplePeriodic(u, v, 8, 11);
      const n2 = samplePeriodic(u, v, 16, 47);
      const n3 = samplePeriodic(u, v, 32, 97);
      const n4 = samplePeriodic(u, v, 64, 193);
      hField[y * size + x] = n1 * 0.42 + n2 * 0.28 + n3 * 0.18 + n4 * 0.12;
    }
  }

  const albedoCanvas = document.createElement('canvas');
  const normalCanvas = document.createElement('canvas');
  const roughCanvas = document.createElement('canvas');
  albedoCanvas.width = albedoCanvas.height = size;
  normalCanvas.width = normalCanvas.height = size;
  roughCanvas.width = roughCanvas.height = size;

  const actx = albedoCanvas.getContext('2d')!;
  const nctx = normalCanvas.getContext('2d')!;
  const rctx = roughCanvas.getContext('2d')!;
  const aImg = actx.createImageData(size, size);
  const nImg = nctx.createImageData(size, size);
  const rImg = rctx.createImageData(size, size);

  const at = (x: number, y: number) => hField[((y + size) % size) * size + ((x + size) % size)];
  const strength = 2.6;

  for (let y = 0; y < size; y++) {
    for (let x = 0; x < size; x++) {
      const idx = (y * size + x) * 4;
      const h = at(x, y);
      // Neutral-warm micro contrast multiplier (0.78..1.14) so vertexColors drive biome palette cleanly
      const lum = Math.max(0, Math.min(255, Math.round((0.80 + h * 0.34) * 255)));
      const warm = Math.max(0, Math.min(255, Math.round((0.78 + h * 0.32) * 255)));
      aImg.data[idx + 0] = lum;
      aImg.data[idx + 1] = Math.round(lum * 0.99);
      aImg.data[idx + 2] = warm;
      aImg.data[idx + 3] = 255;

      // Sobel gradient for crisp tangent-space normal map
      const dx = (at(x + 1, y - 1) + 2 * at(x + 1, y) + at(x + 1, y + 1)) -
                 (at(x - 1, y - 1) + 2 * at(x - 1, y) + at(x - 1, y + 1));
      const dy = (at(x - 1, y + 1) + 2 * at(x, y + 1) + at(x + 1, y + 1)) -
                 (at(x - 1, y - 1) + 2 * at(x, y - 1) + at(x + 1, y - 1));
      let nx = -dx * strength;
      let ny = -dy * strength;
      let nz = 1.0;
      const len = Math.hypot(nx, ny, nz);
      nx /= len; ny /= len; nz /= len;
      nImg.data[idx + 0] = Math.round((nx * 0.5 + 0.5) * 255);
      nImg.data[idx + 1] = Math.round((ny * 0.5 + 0.5) * 255);
      nImg.data[idx + 2] = Math.round((nz * 0.5 + 0.5) * 255);
      nImg.data[idx + 3] = 255;

      // Roughness variation: damp soil crevices slightly smoother (~0.76), dusty ridges matte (~0.96)
      const rv = Math.round((0.76 + h * 0.20) * 255);
      rImg.data[idx + 0] = rv;
      rImg.data[idx + 1] = rv;
      rImg.data[idx + 2] = rv;
      rImg.data[idx + 3] = 255;
    }
  }
  actx.putImageData(aImg, 0, 0);
  nctx.putImageData(nImg, 0, 0);
  rctx.putImageData(rImg, 0, 0);

  const setup = (canvas: HTMLCanvasElement, isColor: boolean) => {
    const tex = new T.CanvasTexture(canvas);
    tex.wrapS = tex.wrapT = T.RepeatWrapping;
    tex.repeat.set(repeats, repeats);
    tex.anisotropy = Math.min(8, maxAnisotropy);
    if (isColor) tex.colorSpace = T.SRGBColorSpace;
    tex.needsUpdate = true;
    return tex;
  };

  const map = setup(albedoCanvas, true);
  const normalMap = setup(normalCanvas, false);
  const roughnessMap = setup(roughCanvas, false);

  return {
    map,
    normalMap,
    roughnessMap,
    dispose() {
      map.dispose();
      normalMap.dispose();
      roughnessMap.dispose();
    },
  };
}
