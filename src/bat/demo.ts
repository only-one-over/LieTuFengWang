/** Interactive GPU BAT + 4-Tier Graphics Quality Preset & 1000-Unit Verification Demo. */
import * as THREE from 'three';
import { OrbitControls } from 'three/examples/jsm/controls/OrbitControls.js';
import { BatSystem } from './batMesh';
import {
  FpsGuard,
  QUALITY_ORDER,
  QUALITY_PRESETS,
  detectGpuInfo,
  loadGraphicsSettings,
  saveGraphicsSettings,
  type QualityTier,
} from '../rules/graphics';

interface DemoUnit {
  skin: string;
  x: number;
  z: number;
  yaw: number;
  phase: number;
  clip: string;
  hero: boolean;
  distSq: number;
}

const MAX_UNITS = 1000;
const CROWD_SKINS = ['HanShuo', 'ShenHeng', 'LuQingheng'];
const MIXED_CLIPS = ['walk', 'right', 'guard_right', 'idle'];

async function init(): Promise<void> {
  const container = document.getElementById('viewport')!;
  const renderer = new THREE.WebGLRenderer({ antialias: true, powerPreference: 'high-performance' });
  renderer.outputColorSpace = THREE.SRGBColorSpace;
  renderer.toneMapping = THREE.ACESFilmicToneMapping;
  renderer.toneMappingExposure = 1.05;
  renderer.shadowMap.enabled = true;
  renderer.shadowMap.type = THREE.PCFSoftShadowMap;
  renderer.setSize(window.innerWidth, window.innerHeight);
  container.appendChild(renderer.domElement);

  const gpuInfo = detectGpuInfo(renderer.getContext());
  const settings = loadGraphicsSettings(gpuInfo.recommended);
  const fpsGuard = new FpsGuard();

  const scene = new THREE.Scene();
  scene.background = new THREE.Color(0x28303b);
  scene.fog = new THREE.FogExp2(0x28303b, 0.0085);

  const camera = new THREE.PerspectiveCamera(44, window.innerWidth / window.innerHeight, 0.1, 320);
  camera.position.set(0, 4.2, 10.5);

  const controls = new OrbitControls(camera, renderer.domElement);
  controls.target.set(0, 1.2, -1.5);
  controls.enableDamping = true;
  controls.maxPolarAngle = Math.PI * 0.49;
  controls.minDistance = 1.6;
  controls.maxDistance = 110;
  controls.update();

  // Warm battlefield 3-point lighting
  const hemi = new THREE.HemisphereLight(0xd9e6ff, 0x5c4a38, 0.95);
  scene.add(hemi);

  const sun = new THREE.DirectionalLight(0xfff1d6, 2.2);
  sun.position.set(16, 26, 18);
  sun.castShadow = true;
  sun.shadow.bias = -0.0005;
  sun.shadow.normalBias = 0.025;
  scene.add(sun);

  const rim = new THREE.DirectionalLight(0x88b8ff, 0.75);
  rim.position.set(-14, 10, -18);
  scene.add(rim);

  // Ground plane + procedural subtle battlefield tile texture
  const groundTexCanvas = document.createElement('canvas');
  groundTexCanvas.width = groundTexCanvas.height = 256;
  const gctx = groundTexCanvas.getContext('2d')!;
  gctx.fillStyle = '#4e483d';
  gctx.fillRect(0, 0, 256, 256);
  gctx.strokeStyle = 'rgba(220, 195, 145, 0.14)';
  gctx.lineWidth = 2;
  gctx.strokeRect(1, 1, 254, 254);
  for (let i = 0; i < 600; i++) {
    gctx.fillStyle = i % 2 ? 'rgba(95, 86, 68, 0.35)' : 'rgba(60, 54, 44, 0.35)';
    gctx.fillRect(Math.random() * 256, Math.random() * 256, 3, 3);
  }
  const groundTex = new THREE.CanvasTexture(groundTexCanvas);
  groundTex.wrapS = groundTex.wrapT = THREE.RepeatWrapping;
  groundTex.repeat.set(45, 45);
  groundTex.colorSpace = THREE.SRGBColorSpace;

  const ground = new THREE.Mesh(
    new THREE.PlaneGeometry(240, 240),
    new THREE.MeshStandardMaterial({ map: groundTex, roughness: 0.92, metalness: 0.0 })
  );
  ground.rotation.x = -Math.PI / 2;
  ground.receiveShadow = true;
  scene.add(ground);

  // Instanced grass tufts to demonstrate foliageDensity quality scaling
  const MAX_GRASS = 3000;
  const grassGeo = new THREE.ConeGeometry(0.08, 0.42, 4);
  grassGeo.translate(0, 0.21, 0);
  const grassMat = new THREE.MeshLambertMaterial({ color: 0x5c6d45 });
  const grassMesh = new THREE.InstancedMesh(grassGeo, grassMat, MAX_GRASS);
  const dummy = new THREE.Object3D();
  for (let i = 0; i < MAX_GRASS; i++) {
    const r = 4 + Math.sqrt(Math.random()) * 65;
    const a = Math.random() * Math.PI * 2;
    dummy.position.set(Math.cos(a) * r, 0, Math.sin(a) * r - 12);
    dummy.rotation.set(0, Math.random() * Math.PI, (Math.random() - 0.5) * 0.2);
    const sc = 0.6 + Math.random() * 0.9;
    dummy.scale.set(sc, sc, sc);
    dummy.updateMatrix();
    grassMesh.setMatrixAt(i, dummy.matrix);
  }
  grassMesh.instanceMatrix.needsUpdate = true;
  scene.add(grassMesh);

  // Load GPU BAT System
  const statusEl = document.getElementById('status-text')!;
  statusEl.textContent = '正在加载 76 KB 共享骨骼纹理与 LOD0/LOD1 皮肤…';

  const bat = new BatSystem();
  await bat.load('./bat', scene, MAX_UNITS);

  const hasAiSkin = Boolean(bat.manifest.skins.HanShuo_AI);
  statusEl.textContent = `已加载 1 张 ${(bat.manifest.bytes / 1024).toFixed(1)} KB BAT 共享纹理（${bat.manifest.numBones} 骨 × ${bat.manifest.frames} 帧）`;

  // Build unit roster (Front showcase heroes + scalable crowd formation)
  const units: DemoUnit[] = [];
  let unitCount = 400;
  let activeClip = 'mixed';
  let upperLowerSplit = true;
  let animateWalkMotion = true;

  function rebuildFormation(count: number): void {
    units.length = 0;
    // Front 4 showcase P0 heroes (always LOD0)
    const frontHeroes = hasAiSkin
      ? [
          { skin: 'HanShuo_AI', x: -2.4, z: 2.2 },
          { skin: 'HanShuo', x: -0.8, z: 2.2 },
          { skin: 'ShenHeng', x: 0.8, z: 2.2 },
          { skin: 'LuQingheng', x: 2.4, z: 2.2 },
        ]
      : [
          { skin: 'HanShuo', x: -1.6, z: 2.2 },
          { skin: 'ShenHeng', x: 0.0, z: 2.2 },
          { skin: 'LuQingheng', x: 1.6, z: 2.2 },
        ];

    for (let i = 0; i < Math.min(count, frontHeroes.length); i++) {
      const h = frontHeroes[i];
      units.push({
        skin: h.skin,
        x: h.x,
        z: h.z,
        yaw: 0,
        phase: i * 0.45,
        clip: MIXED_CLIPS[i % MIXED_CLIPS.length],
        hero: true,
        distSq: 0,
      });
    }

    // Battle ranks behind showcase heroes
    const rest = Math.max(0, count - units.length);
    const cols = Math.max(8, Math.ceil(Math.sqrt(rest * 1.65)));
    const spacingX = 1.65;
    const spacingZ = 1.85;
    for (let i = 0; i < rest; i++) {
      const row = Math.floor(i / cols);
      const col = i % cols;
      const jitterX = ((i * 73) % 100) / 100 - 0.5;
      const jitterZ = ((i * 37) % 100) / 100 - 0.5;
      const x = (col - (cols - 1) / 2) * spacingX + jitterX * 0.45;
      const z = -2.2 - row * spacingZ + jitterZ * 0.45;
      units.push({
        skin: CROWD_SKINS[i % CROWD_SKINS.length],
        x,
        z,
        yaw: jitterX * 0.25,
        phase: ((i * 19) % 100) * 0.03,
        clip: MIXED_CLIPS[i % MIXED_CLIPS.length],
        hero: false,
        distSq: 0,
      });
    }
  }

  function applyQuality(tier: QualityTier, drsScale = 1.0): void {
    const preset = QUALITY_PRESETS[tier];
    const maxAniso = renderer.capabilities.getMaxAnisotropy();

    const targetDpr = Math.min(window.devicePixelRatio || 1, preset.pixelRatioMax) * drsScale;
    renderer.setPixelRatio(Math.max(0.65, targetDpr));
    renderer.setSize(window.innerWidth, window.innerHeight, false);

    // Shadow map reconfiguration
    const shadowEnabled = preset.shadowMapSize > 0;
    renderer.shadowMap.enabled = shadowEnabled;
    sun.castShadow = shadowEnabled;
    if (shadowEnabled) {
      if (sun.shadow.mapSize.width !== preset.shadowMapSize) {
        sun.shadow.mapSize.set(preset.shadowMapSize, preset.shadowMapSize);
        sun.shadow.map?.dispose();
        sun.shadow.map = null;
      }
      const r = preset.shadowRange;
      sun.shadow.camera.left = -r;
      sun.shadow.camera.right = r;
      sun.shadow.camera.top = r;
      sun.shadow.camera.bottom = -r;
      sun.shadow.camera.near = 2;
      sun.shadow.camera.far = 120;
      sun.shadow.camera.updateProjectionMatrix();
    }

    groundTex.anisotropy = Math.min(preset.anisotropy, maxAniso);
    groundTex.needsUpdate = true;
    grassMesh.count = Math.min(MAX_GRASS, Math.round(1800 * preset.foliageDensity * drsScale));

    bat.applyQuality(preset, maxAniso);
    updatePresetButtons(tier);
  }

  // Wire up UI controls
  const presetBtns = new Map<QualityTier, HTMLButtonElement>();
  const presetRow = document.getElementById('preset-buttons')!;
  for (const tier of QUALITY_ORDER) {
    const btn = document.createElement('button');
    btn.textContent = QUALITY_PRESETS[tier].label.split(' · ')[0];
    btn.title = QUALITY_PRESETS[tier].desc;
    btn.onclick = () => {
      settings.tier = tier;
      fpsGuard.scale = 1.0;
      saveGraphicsSettings(settings);
      applyQuality(tier, 1.0);
    };
    presetRow.appendChild(btn);
    presetBtns.set(tier, btn);
  }

  function updatePresetButtons(active: QualityTier): void {
    for (const [t, b] of presetBtns) {
      b.classList.toggle('active', t === active);
    }
    const p = QUALITY_PRESETS[active];
    document.getElementById('preset-desc')!.textContent = `${p.label} — ${p.desc}`;
  }

  const drsCheckbox = document.getElementById('auto-drs') as HTMLInputElement;
  drsCheckbox.checked = settings.autoFpsGuard;
  drsCheckbox.onchange = () => {
    settings.autoFpsGuard = drsCheckbox.checked;
    saveGraphicsSettings(settings);
    if (!settings.autoFpsGuard) {
      fpsGuard.scale = 1.0;
      applyQuality(settings.tier, 1.0);
    }
  };

  const countSelect = document.getElementById('unit-count') as HTMLSelectElement;
  countSelect.value = String(unitCount);
  countSelect.onchange = () => {
    unitCount = Number(countSelect.value);
    rebuildFormation(unitCount);
  };

  const clipSelect = document.getElementById('clip-mode') as HTMLSelectElement;
  clipSelect.onchange = () => {
    activeClip = clipSelect.value;
  };

  const splitCheckbox = document.getElementById('upper-lower') as HTMLInputElement;
  splitCheckbox.checked = upperLowerSplit;
  splitCheckbox.onchange = () => {
    upperLowerSplit = splitCheckbox.checked;
  };

  const camPresetBtn = (id: string, pos: [number, number, number], tgt: [number, number, number]) => {
    document.getElementById(id)!.onclick = () => {
      camera.position.set(...pos);
      controls.target.set(...tgt);
      controls.update();
    };
  };
  camPresetBtn('cam-hero', [0.3, 2.1, 8.6], [0.2, 1.15, 2.0]);
  camPresetBtn('cam-battle', [0, 5.2, 12.5], [0, 1.2, -5.0]);
  camPresetBtn('cam-overview', [0, 34, 32], [0, 0, -18]);

  document.getElementById('gpu-name')!.textContent = `${gpuInfo.renderer}（推荐：${QUALITY_PRESETS[gpuInfo.recommended].label.split(' · ')[0]}）`;

  rebuildFormation(unitCount);
  applyQuality(settings.tier, 1.0);

  window.addEventListener('resize', () => {
    camera.aspect = window.innerWidth / window.innerHeight;
    camera.updateProjectionMatrix();
    applyQuality(settings.tier, fpsGuard.scale);
  });

  // Expose automation hook for scripted testing
  (window as unknown as Record<string, unknown>).__batDemo = {
    setTier: (t: QualityTier) => {
      settings.tier = t;
      fpsGuard.scale = 1.0;
      applyQuality(t, 1.0);
    },
    setCount: (n: number) => {
      unitCount = n;
      countSelect.value = String(n);
      rebuildFormation(n);
    },
    setClip: (c: string) => {
      activeClip = c;
      clipSelect.value = c;
    },
    setCamera: (pos: [number, number, number], tgt: [number, number, number]) => {
      camera.position.set(...pos);
      controls.target.set(...tgt);
      controls.update();
    },
    getStats: () => latestStats,
  };

  const latestStats = {
    fps: 60,
    frameMs: 16.6,
    drawCalls: 0,
    triangles: 0,
    lod0Units: 0,
    lod1Units: 0,
    tier: settings.tier,
    batBytes: bat.manifest.bytes,
    bones: 4,
    drsScale: 1.0,
  };

  const mObj = new THREE.Object3D();
  const sortedIndices: number[] = [];
  let prevTime = performance.now();
  let hudTimer = 0;

  function frame(now: number): void {
    requestAnimationFrame(frame);
    const dt = Math.min(0.1, (now - prevTime) / 1000);
    prevTime = now;

    const { fps, changed } = fpsGuard.update(dt, settings.autoFpsGuard);
    if (changed) applyQuality(settings.tier, fpsGuard.scale);

    controls.update();

    const preset = QUALITY_PRESETS[settings.tier];
    const effLodDist = preset.lodDistance * fpsGuard.scale;
    const effLodDistSq = effLodDist * effLodDist;
    const effMaxLod0 = Math.max(4, Math.round(preset.maxLod0Count * fpsGuard.scale));

    const cx = camera.position.x;
    const cz = camera.position.z;
    sortedIndices.length = units.length;
    for (let i = 0; i < units.length; i++) {
      const u = units[i];
      const dx = u.x - cx;
      const dz = u.z - cz;
      u.distSq = dx * dx + dz * dz;
      sortedIndices[i] = i;
    }
    // Nearest-first sort for strict LOD0 budget cap
    sortedIndices.sort((a, b) => units[a].distSq - units[b].distSq);

    const tSec = now * 0.001;
    bat.resetAll();
    let usedLod0 = 0;

    for (let k = 0; k < sortedIndices.length; k++) {
      const u = units[sortedIndices[k]];
      const useLod0 = u.hero || (u.distSq <= effLodDistSq && usedLod0 < effMaxLod0);
      if (useLod0 && !u.hero) usedLod0++;

      const clip = activeClip === 'mixed' ? u.clip : activeClip;
      const [uFrame, uNext] = bat.sampleClip(clip, tSec + u.phase);

      let lFrame = -1;
      let lNext = -1;
      if (upperLowerSplit && (clip === 'right' || clip === 'guard_right')) {
        [lFrame, lNext] = bat.sampleClip('walk', tSec + u.phase);
      }

      const walkOffset = animateWalkMotion && (clip === 'walk' || lFrame >= 0)
        ? Math.sin((tSec + u.phase) * 2.2) * 0.12
        : 0;

      mObj.position.set(u.x, 0, u.z + walkOffset);
      mObj.rotation.set(0, u.yaw, 0);
      mObj.scale.setScalar(1);
      mObj.updateMatrix();

      bat.pushUnit(u.skin, useLod0 ? 0 : 1, mObj.matrix, uFrame, uNext, lFrame, lNext);
    }

    const batStats = bat.flushAll();
    renderer.render(scene, camera);

    hudTimer += dt;
    if (hudTimer >= 0.15) {
      hudTimer = 0;
      latestStats.fps = Math.round(fps);
      latestStats.frameMs = Number((dt * 1000).toFixed(1));
      latestStats.drawCalls = renderer.info.render.calls;
      latestStats.triangles = renderer.info.render.triangles;
      latestStats.lod0Units = batStats.lod0Units;
      latestStats.lod1Units = batStats.lod1Units;
      latestStats.tier = settings.tier;
      latestStats.bones = preset.batMaxBones;
      latestStats.drsScale = fpsGuard.scale;

      document.getElementById('m-fps')!.textContent = `${latestStats.fps} FPS (${latestStats.frameMs} ms)`;
      document.getElementById('m-calls')!.textContent = `${latestStats.drawCalls} 次`;
      document.getElementById('m-tris')!.textContent = `${(latestStats.triangles / 1000).toFixed(1)}K`;
      document.getElementById('m-lods')!.textContent = `LOD0: ${batStats.lod0Units} / LOD1: ${batStats.lod1Units}`;
      document.getElementById('m-bones')!.textContent = `${preset.batMaxBones} 骨/顶点 · ${(bat.manifest.bytes / 1024).toFixed(1)} KB`;
      document.getElementById('m-render')!.textContent =
        `DPR ${renderer.getPixelRatio().toFixed(2)} · 阴影 ${preset.shadowMapSize || '关'}${fpsGuard.scale < 1 ? ' [动态稳帧降档中]' : ''}`;
    }
  }

  requestAnimationFrame(frame);
}

init().catch((err) => {
  const el = document.getElementById('status-text');
  if (el) el.textContent = `加载失败: ${String(err)}`;
  console.error(err);
});
