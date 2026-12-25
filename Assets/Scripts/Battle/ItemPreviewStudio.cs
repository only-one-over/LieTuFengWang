using System.Collections.Generic;
using UnityEngine;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Lightweight offscreen studio that renders small 128x128 3D thumbnail snapshots of equipment meshes
    /// (weapons, shields, etc.) into cached Texture2Ds so UI slots display real 3D models instead of text only.
    /// Places temporary preview geometry far off-map with an isolated camera & warm key light, then destroys immediately.
    /// </summary>
    public sealed class ItemPreviewStudio
    {
        private static readonly Vector3 StageOrigin = new(920f, 480f, 920f);
        private readonly Dictionary<string, Texture2D> _cache = new();

        public Texture2D GetThumbnail(GameObject prefab, Material mat, Texture2D palette, Color tint, string cacheKey, int size = 128)
        {
            if (prefab == null) return null;
            if (_cache.TryGetValue(cacheKey, out var cached) && cached != null) return cached;

            var root = new GameObject("__ItemPreviewStage");
            root.transform.position = StageOrigin;

            bool isShield = cacheKey != null && cacheKey.StartsWith("shd");
            var inst = Object.Instantiate(prefab, root.transform);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = isShield ? Quaternion.Euler(10f, 156f, 0f) : Quaternion.Euler(14f, -35f, -28f);
            inst.transform.localScale = prefab.transform.localScale;

            var mpb = new MaterialPropertyBlock();
            Bounds bounds = new(inst.transform.position, Vector3.one * 0.01f);
            bool hasBounds = false;
            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                if (mat != null) r.sharedMaterial = mat;
                r.enabled = true;
                r.gameObject.SetActive(true);
                mpb.Clear();
                if (palette != null) mpb.SetTexture("_BaseMap", palette);
                mpb.SetColor("_BaseColor", tint);
                r.SetPropertyBlock(mpb);
                if (!hasBounds) { bounds = r.bounds; hasBounds = true; }
                else bounds.Encapsulate(r.bounds);
            }

            float radius = Mathf.Max(0.005f, bounds.extents.magnitude);
            Vector3 center = bounds.center;

            var camGo = new GameObject("PreviewCam");
            camGo.transform.SetParent(root.transform, false);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.095f, 0.082f, 0.068f, 1f);
            cam.fieldOfView = 30f;
            float dist = radius / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.12f;
            cam.nearClipPlane = Mathf.Max(0.005f, dist * 0.05f);
            cam.farClipPlane = Mathf.Max(40f, dist * 4f);
            cam.cullingMask = ~0;
            cam.transform.position = center + new Vector3(0f, radius * 0.10f, -dist);
            cam.transform.LookAt(center);

            var lightGo = new GameObject("PreviewKey");
            lightGo.transform.SetParent(root.transform, false);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1.0f, 0.92f, 0.80f);
            light.intensity = 2.2f;
            light.shadows = LightShadows.None;
            lightGo.transform.rotation = Quaternion.Euler(26f, -32f, 0f);

            var rt = RenderTexture.GetTemporary(size, size, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prevActive = RenderTexture.active;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Thumb_" + cacheKey,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            tex.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            tex.Apply(false, true);

            cam.targetTexture = null;
            RenderTexture.active = prevActive;
            RenderTexture.ReleaseTemporary(rt);

            if (Application.isPlaying) Object.Destroy(root);
            else Object.DestroyImmediate(root);

            _cache[cacheKey] = tex;
            return tex;
        }

        public void Dispose()
        {
            foreach (var kv in _cache)
            {
                if (kv.Value == null) continue;
                if (Application.isPlaying) Object.Destroy(kv.Value);
                else Object.DestroyImmediate(kv.Value);
            }
            _cache.Clear();
        }
    }
}
