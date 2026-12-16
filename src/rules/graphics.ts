/** Graphics quality tier definitions, GPU auto-detection, persistence, and Auto-DRS FPS guard. */

export type QualityTier = 'low' | 'medium' | 'high' | 'ultra';

export interface QualityPreset {
  id: QualityTier;
  label: string;
  desc: string;
  /** Maximum devicePixelRatio cap (or scale < 1 for low tier). */
  pixelRatioMax: number;
  /** Distance (m) beyond which non-hero units switch to LOD1. */
  lodDistance: number;
  /** Maximum number of nearest units allowed to use LOD0 simultaneously. */
  maxLod0Count: number;
  /** Maximum bones per vertex evaluated in GPU BAT vertex shader (1, 2, or 4). */
  batMaxBones: 1 | 2 | 4;
  /** Shadow map size (0 disables real-time shadow map). */
  shadowMapSize: 0 | 1024 | 2048;
  /** Shadow camera half-extent in metres. */
  shadowRange: number;
  /** Enable tangent-space normal maps on PBR materials. */
  normalMaps: boolean;
  /** Texture anisotropic filtering level. */
  anisotropy: number;
  /** Ground grass / prop density multiplier. */
  foliageDensity: number;
}

export const QUALITY_PRESETS: Record<QualityTier, QualityPreset> = {
  low: {
    id: 'low',
    label: '低 · 核显流畅',
    desc: '1 骨快速蒙皮、关阴影与法线、16m 切低模',
    pixelRatioMax: 0.9,
    lodDistance: 16,
    maxLod0Count: 24,
    batMaxBones: 1,
    shadowMapSize: 0,
    shadowRange: 0,
    normalMaps: false,
    anisotropy: 1,
    foliageDensity: 0.25,
  },
  medium: {
    id: 'medium',
    label: '中 · 均衡推荐',
    desc: '2 骨平滑蒙皮、1024 阴影、28m 切低模',
    pixelRatioMax: 1.0,
    lodDistance: 28,
    maxLod0Count: 60,
    batMaxBones: 2,
    shadowMapSize: 1024,
    shadowRange: 26,
    normalMaps: true,
    anisotropy: 2,
    foliageDensity: 0.55,
  },
  high: {
    id: 'high',
    label: '高 · 独显精画',
    desc: '4 骨完整蒙皮、2048 软阴影、44m 切低模',
    pixelRatioMax: 1.5,
    lodDistance: 44,
    maxLod0Count: 120,
    batMaxBones: 4,
    shadowMapSize: 2048,
    shadowRange: 44,
    normalMaps: true,
    anisotropy: 4,
    foliageDensity: 1.0,
  },
  ultra: {
    id: 'ultra',
    label: '极高 · 满载特写',
    desc: '4 骨蒙皮、2048 广域软影、65m 切低模、高分辨率',
    pixelRatioMax: 2.0,
    lodDistance: 65,
    maxLod0Count: 260,
    batMaxBones: 4,
    shadowMapSize: 2048,
    shadowRange: 64,
    normalMaps: true,
    anisotropy: 8,
    foliageDensity: 1.5,
  },
};

export const QUALITY_ORDER: QualityTier[] = ['low', 'medium', 'high', 'ultra'];

const STORAGE_KEY = 'sanguo.graphics.v1';

export interface GraphicsSettings {
  tier: QualityTier;
  autoFpsGuard: boolean;
}

export function detectGpuInfo(gl: WebGLRenderingContext | WebGL2RenderingContext): {
  renderer: string;
  recommended: QualityTier;
} {
  let renderer = 'Unknown GPU';
  try {
    const ext = gl.getExtension('WEBGL_debug_renderer_info');
    if (ext) {
      renderer = String(gl.getParameter(ext.UNMASKED_RENDERER_WEBGL) || renderer);
    }
  } catch {
    // Ignore restricted WebGL driver strings
  }
  const s = renderer.toLowerCase();
  let recommended: QualityTier = 'medium';
  if (/rtx\s*(30|40|50)|rx\s*(6[789]|7[789]|90)|apple m[234]|radeon pro/.test(s)) {
    recommended = 'high';
  } else if (/uhd|hd graphics|swiftshader|llvmpipe|mesa|intel\(r\) iris\(r\) plus/.test(s)) {
    recommended = 'low';
  }
  return { renderer, recommended };
}

export function loadGraphicsSettings(fallbackTier: QualityTier): GraphicsSettings {
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    if (raw) {
      const parsed = JSON.parse(raw) as Partial<GraphicsSettings>;
      if (parsed.tier && parsed.tier in QUALITY_PRESETS) {
        return {
          tier: parsed.tier,
          autoFpsGuard: parsed.autoFpsGuard ?? true,
        };
      }
    }
  } catch {
    // Ignore unavailable storage
  }
  return { tier: fallbackTier, autoFpsGuard: true };
}

export function saveGraphicsSettings(settings: GraphicsSettings): void {
  try {
    localStorage.setItem(STORAGE_KEY, JSON.stringify(settings));
  } catch {
    // Ignore storage quota / privacy mode errors
  }
}

/**
 * Dynamic framerate guard (Auto-DRS):
 * Monitors rolling FPS and smoothly scales down LOD distance & DPR if FPS stays below 45,
 * restoring full quality once FPS stabilizes above 56.
 */
export class FpsGuard {
  private samples: number[] = [];
  private lowSec = 0;
  private highSec = 0;
  /** 1.0 = full preset quality, 0.72 = temporary emergency relief. */
  public scale = 1.0;

  update(dt: number, enabled: boolean): { fps: number; changed: boolean } {
    const instFps = dt > 0.0005 ? 1 / dt : 60;
    this.samples.push(Math.min(240, instFps));
    if (this.samples.length > 30) this.samples.shift();
    const fps = this.samples.reduce((a, b) => a + b, 0) / this.samples.length;

    if (!enabled) {
      const changed = this.scale !== 1.0;
      this.scale = 1.0;
      this.lowSec = 0;
      this.highSec = 0;
      return { fps, changed };
    }

    let changed = false;
    if (fps < 45 && this.scale > 0.75) {
      this.lowSec += dt;
      this.highSec = 0;
      if (this.lowSec > 1.8) {
        this.scale = 0.75;
        this.lowSec = 0;
        changed = true;
      }
    } else if (fps > 56 && this.scale < 1.0) {
      this.highSec += dt;
      this.lowSec = 0;
      if (this.highSec > 3.0) {
        this.scale = 1.0;
        this.highSec = 0;
        changed = true;
      }
    } else {
      this.lowSec = Math.max(0, this.lowSec - dt * 0.5);
      this.highSec = Math.max(0, this.highSec - dt * 0.5);
    }
    return { fps, changed };
  }
}
