using System;
using System.IO;
using RiverMarch.Campaign;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Bakes all three continent-matched visual textures for 《裂土封王》:
    /// 1) Assets/Resources/Title/TitleBg.jpg       — 1920x1080 dramatic golden-hour citadel vista from WorldMap.unity
    /// 2) Assets/Resources/WorldMap/MinimapBase.png — 880x720 exact-aspect orthographic render of the 3D diorama
    /// 3) Assets/Resources/WorldMap/StrategicMap2D.jpg — 1600x900 antique parchment cartographic map (2200x1240 aligned)
    /// </summary>
    public static class WorldMapArtBaker
    {
        private const string WorldMapScenePath = "Assets/Scenes/WorldMap.unity";
        private const string TitleBgPath = "Assets/Resources/Title/TitleBg.jpg";
        private const string MinimapPath = "Assets/Resources/WorldMap/MinimapBase.png";
        private const string StrategicPath = "Assets/Resources/WorldMap/StrategicMap2D.jpg";

        // Normalized parchment ink-border margins shared with WorldMapController.RefreshNameplates()
        public const float PaperPadX = 0.045f;
        public const float PaperPadY = 0.065f;

        [MenuItem("RiverMarch/World/Bake Title & Strategic Maps")]
        public static void BakeAll()
        {
            CampaignState state = CampaignRules.CreateInitialCampaign(0);

            // 1. Bake high-resolution antique parchment StrategicMap2D.jpg (exact 2200x1240 coords!)
            BakeStrategicParchmentMap(state);

            // 2. Bake orthographic MinimapBase.png + dramatic TitleBg.jpg from WorldMap.unity
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (active.path != WorldMapScenePath && !EditorApplication.isPlaying && File.Exists(WorldMapScenePath))
            {
                EditorSceneManager.OpenScene(WorldMapScenePath, OpenSceneMode.Single);
                DynamicGI.UpdateEnvironment();
                var probe = UnityEngine.Object.FindAnyObjectByType<ReflectionProbe>();
                if (probe != null) probe.RenderProbe();
            }

            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path == WorldMapScenePath)
            {
                BakeOrthographicMinimap();
                BakeCinematicTitleBg(state);
            }

            AssetDatabase.Refresh();
            ConfigureImportedTexture(TitleBgPath, 2048);
            ConfigureImportedTexture(MinimapPath, 1024);
            ConfigureImportedTexture(StrategicPath, 2048);
            AssetDatabase.SaveAssets();
            Debug.Log("[WorldMapArtBaker] Finished baking TitleBg.jpg, MinimapBase.png, and StrategicMap2D.jpg.");
        }

        private static void ConfigureImportedTexture(string path, int maxSize)
        {
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) return;
            ti.sRGBTexture = true;
            ti.maxTextureSize = maxSize;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.filterMode = FilterMode.Bilinear;
            ti.mipmapEnabled = path.EndsWith("TitleBg.jpg", StringComparison.OrdinalIgnoreCase);
            ti.SaveAndReimport();
        }

        private static void BakeOrthographicMinimap()
        {
            const int w = 880;
            const int h = 720;
            float halfH = (CampaignConstants.MapHeight * 0.5f) * CampaignReliefMath.Unit / CampaignReliefMath.Tilt;

            GameObject mist = GameObject.Find("WorldMapMist");
            GameObject preview = GameObject.Find("WorldMapPreviewActors");
            GameObject actors = GameObject.Find("WorldMapActors");
            GameObject canvas = GameObject.Find("WorldMapCanvas");
            // Ensure static CC0 trees/rocks are visible even if PlayMode _meadow temporarily hid WorldMapDecor!
            GameObject decor = FindByNameIncludingInactive("WorldMapDecor");
            bool prevMist = mist != null && mist.activeSelf;
            bool prevPrev = preview != null && preview.activeSelf;
            bool prevAct = actors != null && actors.activeSelf;
            bool prevCan = canvas != null && canvas.activeSelf;
            bool prevDec = decor != null && decor.activeSelf;
            if (mist != null) mist.SetActive(false);
            if (preview != null) preview.SetActive(false);
            if (actors != null) actors.SetActive(false);
            if (canvas != null) canvas.SetActive(false);
            if (decor != null) decor.SetActive(true);

            var camGo = new GameObject("TempMinimapBakeCam");
            var cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = halfH;
            cam.aspect = w / (float)h;
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = 240f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.06f, 0.22f, 0.42f, 1f);
            cam.transform.SetPositionAndRotation(new Vector3(0f, 110f, 0f), Quaternion.Euler(90f, 0f, 0f));

            var urp = camGo.AddComponent<UniversalAdditionalCameraData>();
            urp.renderPostProcessing = true;
            urp.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;

            try
            {
                Texture2D tex = RenderToTex(cam, w, h);
                EnsureDir(MinimapPath);
                File.WriteAllBytes(Path.GetFullPath(MinimapPath), tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                Debug.Log($"[WorldMapArtBaker] Saved {MinimapPath} ({w}x{h})");
            }
            finally
            {
                if (mist != null) mist.SetActive(prevMist);
                if (preview != null) preview.SetActive(prevPrev);
                if (actors != null) actors.SetActive(prevAct);
                if (canvas != null) canvas.SetActive(prevCan);
                if (decor != null) decor.SetActive(prevDec);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static void BakeCinematicTitleBg(CampaignState state)
        {
            const int w = 1920;
            const int h = 1080;

            GameObject preview = GameObject.Find("WorldMapPreviewActors");
            GameObject actors = GameObject.Find("WorldMapActors");
            GameObject canvas = GameObject.Find("WorldMapCanvas");
            GameObject decor = FindByNameIncludingInactive("WorldMapDecor");
            bool prevPrev = preview != null && preview.activeSelf;
            bool prevAct = actors != null && actors.activeSelf;
            bool prevCan = canvas != null && canvas.activeSelf;
            bool prevDec = decor != null && decor.activeSelf;
            if (preview != null) preview.SetActive(false);
            if (actors != null) actors.SetActive(false);
            if (canvas != null) canvas.SetActive(false);
            if (decor != null) decor.SetActive(true);

            Light sun = RenderSettings.sun;
            Quaternion oldRot = sun != null ? sun.transform.rotation : Quaternion.identity;
            Color oldCol = sun != null ? sun.color : Color.white;
            float oldInt = sun != null ? sun.intensity : 1f;
            float oldShad = sun != null ? sun.shadowStrength : 0.6f;
            Color oldSky = RenderSettings.ambientSkyColor;
            Color oldEq = RenderSettings.ambientEquatorColor;
            Color oldGr = RenderSettings.ambientGroundColor;
            bool oldFog = RenderSettings.fog;
            FogMode oldFogMode = RenderSettings.fogMode;
            Color oldFogCol = RenderSettings.fogColor;
            float oldFogDens = RenderSettings.fogDensity;

            var camGo = new GameObject("TempTitleBakeCam");
            var cam = camGo.AddComponent<Camera>();
            cam.orthographic = false;
            cam.fieldOfView = 38f;
            cam.aspect = w / (float)h;
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = 420f;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.backgroundColor = new Color(0.10f, 0.14f, 0.22f, 1f);

            var urp = camGo.AddComponent<UniversalAdditionalCameraData>();
            urp.renderPostProcessing = true;
            urp.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            urp.antialiasingQuality = AntialiasingQuality.High;

            try
            {
                // Golden-hour dramatic key-art lighting + warm valley haze for crisp atmospheric depth
                if (sun != null)
                {
                    sun.transform.rotation = Quaternion.Euler(19f, -62f, 0f);
                    sun.color = new Color(1.0f, 0.80f, 0.54f);
                    sun.intensity = 1.65f;
                    sun.shadowStrength = 0.72f;
                }
                RenderSettings.ambientSkyColor = new Color(0.36f, 0.44f, 0.58f);
                RenderSettings.ambientEquatorColor = new Color(0.46f, 0.42f, 0.40f);
                RenderSettings.ambientGroundColor = new Color(0.22f, 0.24f, 0.30f);
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = new Color(0.68f, 0.56f, 0.44f);
                RenderSettings.fogDensity = 0.0062f;

                // Elevated oblique key-art vista framing Crownhold (圣冠堡), river bridge, lush groves & north snow peaks
                // (avoids flat blue horizon band and foreground fence props!)
                float cx = CampaignReliefMath.ToWorldX(1060f);
                float cz = CampaignReliefMath.ToWorldZ(440f);
                Vector3 target = new(cx - 2.6f, 0.6f, cz + 4.8f);
                Vector3 pos = new(cx - 5.2f, 16.5f, cz - 24.5f);
                cam.transform.position = pos;
                cam.transform.LookAt(target);

                Texture2D raw = RenderToTex(cam, w, h);
                // Apply subtle moody vignette & left-edge shadow fade so the 裂土封王 menu looks ultra editorial
                Color32[] pixels = raw.GetPixels32();
                for (int y = 0; y < h; y++)
                {
                    float vy = y / (float)(h - 1);
                    float botFade = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(vy / 0.26f));
                    float topFade = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((1f - vy) / 0.22f));
                    for (int x = 0; x < w; x++)
                    {
                        float ux = x / (float)(w - 1);
                        // Gentle darkening on the left 46% for clean white serif menu typography
                        float leftMul = Mathf.Lerp(0.30f, 1.0f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((ux - 0.14f) / 0.44f)));
                        float edgeMul = (0.72f + 0.28f * botFade) * (0.78f + 0.22f * topFade);
                        float mul = leftMul * edgeMul;

                        int idx = y * w + x;
                        Color32 p = pixels[idx];
                        // Subtle warm sunset highlight lift + cool shadow floor
                        float r = Mathf.Clamp01((p.r / 255f) * mul * 1.06f);
                        float g = Mathf.Clamp01((p.g / 255f) * mul * 0.99f);
                        float b = Mathf.Clamp01((p.b / 255f) * mul * 0.94f + (1f - leftMul) * 0.025f);
                        pixels[idx] = new Color32((byte)(r * 255f), (byte)(g * 255f), (byte)(b * 255f), 255);
                    }
                }
                raw.SetPixels32(pixels);
                raw.Apply(false, false);

                EnsureDir(TitleBgPath);
                File.WriteAllBytes(Path.GetFullPath(TitleBgPath), raw.EncodeToJPG(92));
                UnityEngine.Object.DestroyImmediate(raw);
                Debug.Log($"[WorldMapArtBaker] Saved {TitleBgPath} ({w}x{h})");
            }
            finally
            {
                if (sun != null)
                {
                    sun.transform.rotation = oldRot;
                    sun.color = oldCol;
                    sun.intensity = oldInt;
                    sun.shadowStrength = oldShad;
                }
                RenderSettings.ambientSkyColor = oldSky;
                RenderSettings.ambientEquatorColor = oldEq;
                RenderSettings.ambientGroundColor = oldGr;
                RenderSettings.fog = oldFog;
                RenderSettings.fogMode = oldFogMode;
                RenderSettings.fogColor = oldFogCol;
                RenderSettings.fogDensity = oldFogDens;
                if (preview != null) preview.SetActive(prevPrev);
                if (actors != null) actors.SetActive(prevAct);
                if (canvas != null) canvas.SetActive(prevCan);
                if (decor != null) decor.SetActive(prevDec);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static void BakeStrategicParchmentMap(CampaignState state)
        {
            const int w = 1600;
            const int h = 900;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            var px = new Color32[w * h];

            int minPxX = Mathf.RoundToInt(w * PaperPadX);
            int maxPxX = Mathf.RoundToInt(w * (1f - PaperPadX));
            int minPxY = Mathf.RoundToInt(h * PaperPadY);
            int maxPxY = Mathf.RoundToInt(h * (1f - PaperPadY));
            float mapAreaW = Mathf.Max(1f, maxPxX - minPxX);
            float mapAreaH = Mathf.Max(1f, maxPxY - minPxY);

            Color oceanDeep   = new(0.62f, 0.72f, 0.74f);
            Color oceanShal   = new(0.76f, 0.84f, 0.82f);
            Color parchment   = new(0.90f, 0.83f, 0.68f);
            Color inkDark     = new(0.24f, 0.18f, 0.12f);
            Color inkSoft     = new(0.42f, 0.33f, 0.22f);
            Color roadInk     = new(0.46f, 0.30f, 0.17f);
            Color snowWash    = new(0.84f, 0.86f, 0.86f);
            Color desertWash  = new(0.85f, 0.72f, 0.52f);
            Color eastWash    = new(0.74f, 0.72f, 0.56f);
            Color southWash   = new(0.75f, 0.79f, 0.58f);
            Color plainWash   = new(0.72f, 0.78f, 0.57f);
            Color ridgeTint   = new(0.56f, 0.46f, 0.34f);

            for (int y = 0; y < h; y++)
            {
                float nyImg = y / (float)(h - 1);
                float my = (1f - (y - minPxY) / mapAreaH) * CampaignConstants.MapHeight;
                float nyMap = my / CampaignConstants.MapHeight;

                for (int x = 0; x < w; x++)
                {
                    float nxImg = x / (float)(w - 1);
                    // Subtle parchment fiber grain
                    float grain = (Mathf.PerlinNoise(x * 0.032f + 4.1f, y * 0.032f + 9.2f) - 0.5f) * 0.06f
                                + (Mathf.PerlinNoise(x * 0.12f, y * 0.12f) - 0.5f) * 0.035f;

                    Color col;
                    bool inBorder = x >= minPxX && x <= maxPxX && y >= minPxY && y <= maxPxY;
                    if (!inBorder)
                    {
                        col = parchment * (0.94f + grain);
                        // Ornate double-ink frame around the continent scroll
                        int dx = Mathf.Min(Mathf.Abs(x - minPxX), Mathf.Abs(x - maxPxX));
                        int dy = Mathf.Min(Mathf.Abs(y - minPxY), Mathf.Abs(y - maxPxY));
                        bool onInner = (x >= minPxX - 2 && x <= maxPxX + 2 && y >= minPxY - 2 && y <= maxPxY + 2) && (dx <= 2 || dy <= 2);
                        bool onOuter = (x >= minPxX - 10 && x <= maxPxX + 10 && y >= minPxY - 10 && y <= maxPxY + 10) &&
                                       ((Mathf.Abs(x - (minPxX - 10)) <= 1 || Mathf.Abs(x - (maxPxX + 10)) <= 1 ||
                                         Mathf.Abs(y - (minPxY - 10)) <= 1 || Mathf.Abs(y - (maxPxY + 10)) <= 1));
                        if (onInner || onOuter) col = inkDark;
                    }
                    else
                    {
                        float mx = ((x - minPxX) / mapAreaW) * CampaignConstants.MapWidth;
                        float nxMap = mx / CampaignConstants.MapWidth;
                        float elev = CampaignReliefMath.Height(state, mx, my);
                        float wSdf = CampaignReliefMath.WaterSdf(mx, my);

                        if (wSdf < 0f || elev < 1.8f)
                        {
                            float depth = Mathf.Clamp01(-wSdf / 36f);
                            col = Color.Lerp(oceanShal, oceanDeep, depth);
                            // Delicate engraved coastal water contour ripples
                            float ripple = Mathf.Sin(wSdf * 0.85f);
                            if (wSdf < -3f && wSdf > -30f && ripple > 0.78f)
                                col = Color.Lerp(col, inkSoft, 0.20f);
                            // Crisp dark ink shoreline stroke
                            if (wSdf > -2.6f)
                                col = Color.Lerp(col, inkDark, 0.68f);
                        }
                        else
                        {
                            // Northwest cartographic hillshading
                            float hL = CampaignReliefMath.Height(state, mx - 14f, my);
                            float hR = CampaignReliefMath.Height(state, mx + 14f, my);
                            float hU = CampaignReliefMath.Height(state, mx, my - 14f);
                            float hD = CampaignReliefMath.Height(state, mx, my + 14f);
                            float slopeX = (hR - hL) / 28f;
                            float slopeY = (hD - hU) / 28f;
                            float shade = Mathf.Clamp(0.92f - slopeX * 0.55f - slopeY * 0.45f, 0.56f, 1.15f);

                            // Soft organically-warped biome watercolor washes (zero hard rectangular seams!)
                            float warp = (Mathf.PerlinNoise(nxMap * 6.5f + 2.3f, nyMap * 5.2f + 7.1f) - 0.5f) * 0.11f;
                            float snowW   = 1f - Smooth01(0.18f, 0.34f, nyMap + warp);
                            float desertW = (1f - Smooth01(0.28f, 0.44f, nxMap + warp * 0.8f)) * (1f - snowW * 0.85f);
                            float eastW   = Smooth01(0.54f, 0.72f, nxMap + warp * 0.7f) * Smooth01(0.40f, 0.58f, nyMap - warp * 0.5f);
                            float southW  = Smooth01(0.64f, 0.84f, nyMap + warp * 0.6f) * (1f - desertW * 0.7f);

                            col = plainWash;
                            col = Color.Lerp(col, southWash, southW * 0.75f);
                            col = Color.Lerp(col, eastWash, eastW * 0.85f);
                            col = Color.Lerp(col, desertWash, desertW * 0.92f);
                            col = Color.Lerp(col, snowWash, snowW * 0.95f);

                            col = Color.Lerp(parchment, col, 0.64f);

                            // Mountain elevation wash & soft ink hatching on ridges
                            if (elev > 16f)
                                col = Color.Lerp(col, ridgeTint, Mathf.Clamp01((elev - 16f) / 28f) * 0.55f);
                            if (elev > 30f && (slopeX + slopeY) > 0.14f)
                                col = Color.Lerp(col, inkSoft, 0.24f);

                            // Subtle contour line every 10 height units
                            float contour = Mathf.Abs(Mathf.Sin(elev * (Mathf.PI / 10f)));
                            if (elev > 10f && contour < 0.06f)
                                col = Color.Lerp(col, inkSoft, 0.18f);

                            // Crisp coastline border wash
                            if (wSdf < 2.2f)
                                col = Color.Lerp(inkDark, col, 0.38f);

                            col *= shade;
                        }

                        // Faint antique rhumb / lat-lon grid lines across ocean & land
                        float gx = Mathf.Abs((nxImg * 8f) - Mathf.Round(nxImg * 8f));
                        float gy = Mathf.Abs((nyImg * 5f) - Mathf.Round(nyImg * 5f));
                        if (gx < 0.003f || gy < 0.004f)
                            col = Color.Lerp(col, inkSoft, 0.11f);

                        col += new Color(grain, grain * 0.9f, grain * 0.75f);
                    }

                    // Warm aged vignette toward scroll edges
                    float dxV = (nxImg - 0.5f) * 2f;
                    float dyV = (nyImg - 0.5f) * 2f;
                    float vig = 1f - Mathf.Clamp01((dxV * dxV + dyV * dyV) * 0.22f);
                    col *= vig;

                    px[y * w + x] = new Color32(
                        (byte)(Mathf.Clamp01(col.r) * 255f),
                        (byte)(Mathf.Clamp01(col.g) * 255f),
                        (byte)(Mathf.Clamp01(col.b) * 255f),
                        255);
                }
            }

            // Overlay curved Bezier dashed antique trade roads + miniature settlement cartouche markers
            void DrawDot(int cx, int cy, int rad, Color c, float alpha)
            {
                for (int dy = -rad; dy <= rad; dy++)
                {
                    int py = cy + dy;
                    if (py < minPxY || py > maxPxY) continue;
                    for (int dx = -rad; dx <= rad; dx++)
                    {
                        int pxx = cx + dx;
                        if (pxx < minPxX || pxx > maxPxX) continue;
                        if (dx * dx + dy * dy <= rad * rad)
                        {
                            int idx = py * w + pxx;
                            Color32 bg = px[idx];
                            px[idx] = new Color32(
                                (byte)Mathf.Lerp(bg.r, c.r * 255f, alpha),
                                (byte)Mathf.Lerp(bg.g, c.g * 255f, alpha),
                                (byte)Mathf.Lerp(bg.b, c.b * 255f, alpha), 255);
                        }
                    }
                }
            }

            Vector2 MapToPx(Vector2 mp) => new(
                minPxX + (mp.x / CampaignConstants.MapWidth) * mapAreaW,
                minPxY + (1f - mp.y / CampaignConstants.MapHeight) * mapAreaH);

            int rCount = CampaignCatalog.Roads.GetLength(0);
            for (int r = 0; r < rCount; r++)
            {
                int i = CampaignCatalog.Roads[r, 0];
                int j = CampaignCatalog.Roads[r, 1];
                if (i >= state.cities.Count || j >= state.cities.Count) continue;
                Vector2 p0 = new(state.cities[i].x, state.cities[i].y);
                Vector2 p2 = new(state.cities[j].x, state.cities[j].y);
                Vector2 chord = p2 - p0;
                float dist = chord.magnitude;
                if (dist < 1f) continue;
                Vector2 perp = new(-chord.y / dist, chord.x / dist);
                float bendSign = ((r * 7 + i * 3 + j) % 2 == 0) ? 1f : -1f;
                float bendAmt = Mathf.Min(34f, dist * 0.14f) * bendSign;
                Vector2 p1 = (p0 + p2) * 0.5f + perp * bendAmt;
                int steps = Mathf.CeilToInt(dist * 0.65f);
                for (int k = 0; k <= steps; k++)
                {
                    if ((k % 10) >= 6) continue; // crisp antique dashed stroke
                    float t = k / (float)steps;
                    float u = 1f - t;
                    Vector2 mp = u * u * p0 + 2f * u * t * p1 + t * t * p2;
                    Vector2 pt = MapToPx(mp);
                    DrawDot(Mathf.RoundToInt(pt.x), Mathf.RoundToInt(pt.y), 1, roadInk, 0.78f);
                }
            }
            for (int ci = 0; ci < state.cities.Count; ci++)
            {
                CityData city = state.cities[ci];
                Vector2 pt = MapToPx(new Vector2(city.x, city.y));
                int cx = Mathf.RoundToInt(pt.x), cy = Mathf.RoundToInt(pt.y);
                int outerR = city.kind == SettlementKind.City ? 6 : (city.kind == SettlementKind.Castle ? 4 : 3);
                DrawDot(cx, cy, outerR, inkDark, 0.85f);
                DrawDot(cx, cy, Mathf.Max(1, outerR - 2), parchment, 0.92f);
            }

            tex.SetPixels32(px);
            tex.Apply(false, false);
            EnsureDir(StrategicPath);
            File.WriteAllBytes(Path.GetFullPath(StrategicPath), tex.EncodeToJPG(92));
            UnityEngine.Object.DestroyImmediate(tex);
            Debug.Log($"[WorldMapArtBaker] Saved {StrategicPath} ({w}x{h})");
        }

        private static Texture2D RenderToTex(Camera cam, int w, int h)
        {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            cam.targetTexture = rt;
            cam.Render();
            cam.Render();

            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply(false, false);

            cam.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
            return tex;
        }

        private static float Smooth01(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }

        private static GameObject FindByNameIncludingInactive(string name)
        {
            var roots = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i].name == name) return roots[i];
                var tr = roots[i].transform.Find(name);
                if (tr != null) return tr.gameObject;
            }
            return null;
        }

        private static void EnsureDir(string assetPath)
        {
            string dir = Path.GetDirectoryName(assetPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
        }
    }
}
