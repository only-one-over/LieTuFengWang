using System;
using System.IO;
using Cysharp.Threading.Tasks;
using RiverMarch.Mobile;
using UnityEngine;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Renders and persists a 256x256 bust portrait of the player's actual customized 3D hero
    /// (ModularHeroAppearance + active ModularHeroRecipe) so WorldMap, Town Pack, LabMenu, and
    /// CharacterForge display the real sculpted character instead of static legacy portraits.
    /// Zero mutable static fields for Domain Reload safety.
    /// </summary>
    public static class HeroPortraitService
    {
        private const int PortraitSize = 256;
        private static readonly Vector3 StageOrigin = new(1820f, 740f, 1820f);

        private static string DirPath => Path.Combine(Application.persistentDataPath, "HeroPortraits");
        private static string PngPath(int slot) => Path.Combine(DirPath, $"hero_slot_{slot}.png");
        private static string SigPath(int slot) => Path.Combine(DirPath, $"hero_slot_{slot}.sig");
        private static string NpcPngPath(string key) => Path.Combine(DirPath, $"npc_{SanitizeKey(key)}.png");
        private static string NpcSigPath(string key) => Path.Combine(DirPath, $"npc_{SanitizeKey(key)}.sig");

        private static string SanitizeKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return "default";
            var chars = key.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                char ch = chars[i];
                if (!char.IsLetterOrDigit(ch) && ch != '_' && ch != '-') chars[i] = '_';
            }
            return new string(chars);
        }

        /// <summary>
        /// Loads the cached portrait for the given slot if its saved recipe signature matches;
        /// otherwise renders a fresh 256x256 bust from CustomHero.prefab (or returns null on failure).
        /// Caller owns the returned Texture2D and should Destroy it when disposing UI.
        /// </summary>
        public static Texture2D LoadOrCapture(int slot = -1, ModularHeroRecipe recipeOverride = null, ModularHeroAppearance sourceHero = null)
        {
            if (slot < 0) slot = ModularHeroPresetLibrary.GetActiveSlot();
            slot = Mathf.Clamp(slot, 0, ModularHeroPresetLibrary.SlotCount - 1);

            ModularHeroRecipe recipe = recipeOverride != null ? recipeOverride.Clone() : null;
            if (recipe == null)
            {
                var lib = ModularHeroPresetLibrary.Load();
                var loaded = (lib.slots != null && slot < lib.slots.Length && lib.slots[slot] != null)
                    ? lib.slots[slot]
                    : ModularHeroRecipe.Load();
                recipe = loaded != null ? loaded.Clone() : new ModularHeroRecipe();
            }
            LabGearVisualMap.FillMissingClothing(recipe, null);
            recipe.Clamp();
            string sig = ComputeSignature(recipe);

            string png = PngPath(slot);
            string sigFile = SigPath(slot);
            if (File.Exists(png) && File.Exists(sigFile))
            {
                try
                {
                    if (File.ReadAllText(sigFile).Trim() == sig)
                    {
                        byte[] bytes = File.ReadAllBytes(png);
                        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                        {
                            name = $"HeroPortrait_Slot{slot}",
                            filterMode = FilterMode.Bilinear,
                            wrapMode = TextureWrapMode.Clamp
                        };
                        if (tex.LoadImage(bytes, false))
                            return tex;
                        DestroySafe(tex);
                    }
                }
                catch (Exception)
                {
                    // Fall through and regenerate cleanly.
                }
            }

            // Render fresh bust directly from live hero or cached CustomHero prefab (single clone, never double-cloned!)
            ModularHeroAppearance template = sourceHero;
            if (template == null)
            {
                GameObject prefab = ResourceCache.Load<GameObject>("ModularHero/CustomHero");
                if (prefab == null) return null;
                template = prefab.GetComponent<ModularHeroAppearance>();
                if (template == null) return null;
            }
            return CaptureAndSave(template, slot, recipe);
        }

        /// <summary>
        /// Renders or loads a cached 256x256 3D bust wearing the specified Lab/Campaign Outfit
        /// (armor & boots) on top of baseRecipe WITHOUT modifying the saved CharacterForge preset.
        /// </summary>
        public static Texture2D LoadOrCaptureWithOutfit(int slot, ModularHeroRecipe baseRecipe, RiverMarch.Campaign.Outfit outfit)
        {
            ModularHeroRecipe effective = baseRecipe != null
                ? baseRecipe.Clone()
                : ModularHeroRecipe.Load();
            if (effective == null) effective = new ModularHeroRecipe();
            if (outfit != null) LabGearVisualMap.ApplyCombatKitToRecipe(effective, outfit);
            LabGearVisualMap.FillMissingClothing(effective, outfit);
            effective.Clamp();
            return LoadOrCapture(slot, effective);
        }

        /// <summary>
        /// Renders or loads a cached 256x256 3D bust portrait for any named Lord or Companion
        /// (angled slightly left at -20 deg so the NPC naturally faces the player in left/right dialogue).
        /// Caller owns the returned Texture2D and should Destroy it when disposing UI.
        /// </summary>
        public static Texture2D LoadOrCaptureNpc(string cacheKey, ModularHeroRecipe recipe)
        {
            if (string.IsNullOrEmpty(cacheKey) || recipe == null) return null;
            ModularHeroRecipe clamped = recipe.Clone();
            clamped.Clamp();
            string sig = ComputeSignature(clamped) + "|npc";

            string png = NpcPngPath(cacheKey);
            string sigFile = NpcSigPath(cacheKey);
            if (TryLoadCachedPng(png, sigFile, sig, $"NpcPortrait_{cacheKey}", out Texture2D cached))
                return cached;

            GameObject prefab = ResourceCache.Load<GameObject>("ModularHero/CustomHero");
            if (prefab == null) return null;
            ModularHeroAppearance template = prefab.GetComponent<ModularHeroAppearance>();
            if (template == null) return null;

            return CaptureBustInternal(template, clamped, png, sigFile, sig, $"NpcPortrait_{cacheKey}", yawAngle: -20f);
        }

        private static bool TryLoadCachedPng(string png, string sigFile, string expectedSig, string texName, out Texture2D tex)
        {
            tex = null;
            if (!File.Exists(png) || !File.Exists(sigFile)) return false;
            try
            {
                if (File.ReadAllText(sigFile).Trim() != expectedSig) return false;
                byte[] bytes = File.ReadAllBytes(png);
                var loaded = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                {
                    name = texName,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                if (loaded.LoadImage(bytes, false))
                {
                    tex = loaded;
                    return true;
                }
                DestroySafe(loaded);
            }
            catch (Exception)
            {
                // Fall through and regenerate cleanly.
            }
            return false;
        }

        /// <summary>
        /// Renders a fresh 256x256 3/4 bust portrait from a live ModularHeroAppearance (or its clone),
        /// writes PNG + signature to disk, and returns the new Texture2D (caller owns it).
        /// </summary>
        public static Texture2D CaptureAndSave(ModularHeroAppearance sourceHero, int slot, ModularHeroRecipe recipe)
        {
            if (sourceHero == null || recipe == null) return null;
            slot = Mathf.Clamp(slot, 0, ModularHeroPresetLibrary.SlotCount - 1);
            recipe.Clamp();
            return CaptureBustInternal(
                sourceHero,
                recipe,
                PngPath(slot),
                SigPath(slot),
                ComputeSignature(recipe),
                $"HeroPortrait_Slot{slot}",
                yawAngle: 20f);
        }

        private static Texture2D CaptureBustInternal(
            ModularHeroAppearance sourceHero,
            ModularHeroRecipe recipe,
            string pngPath,
            string sigPath,
            string sig,
            string texName,
            float yawAngle)
        {
            if (sourceHero == null || recipe == null) return null;
            recipe.Clamp();

            var stage = new GameObject("__HeroPortraitStage");
            stage.transform.position = StageOrigin;

            GameObject clone = UnityEngine.Object.Instantiate(sourceHero.gameObject, stage.transform, false);
            clone.SetActive(true);
            clone.transform.localPosition = Vector3.zero;
            clone.transform.localRotation = Quaternion.identity;

            // Disable any scripts on the clone that shouldn't tick or mutate state
            foreach (var mb in clone.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb is ModularHeroAppearance) continue;
                mb.enabled = false;
            }

            // Apply recipe unarmed so raised shields/swords never obscure the hero's face in bust portraits!
            var portraitRecipe = recipe.Clone();
            portraitRecipe.weaponIndex = 0;
            portraitRecipe.shieldIndex = 0;
            portraitRecipe.Clamp();

            var cloneApp = clone.GetComponent<ModularHeroAppearance>();
            if (cloneApp != null)
            {
                cloneApp.Apply(portraitRecipe);
                cloneApp.EnsureIdlePose();
            }

            var anim = clone.GetComponentInChildren<Animator>(true);
            if (anim != null)
            {
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                if (anim.HasState(0, Animator.StringToHash("unarmed_idle")))
                    anim.Play("unarmed_idle", 0, 0f);
                anim.Update(0.08f);
            }

            // Measure exact active head + helmet + hair + crown renderer bounds for dead-center heroic framing!
            Bounds headB = default;
            bool hasHeadB = false;
            Bounds fullB = default;
            bool hasFullB = false;
            foreach (var r in clone.GetComponentsInChildren<Renderer>(true))
            {
                if (!r.gameObject.activeInHierarchy || !r.enabled) continue;
                if (!hasFullB) { fullB = r.bounds; hasFullB = true; }
                else fullB.Encapsulate(r.bounds);

                string rn = r.name;
                bool isHeadPart = rn.Contains("Chr_Head_") || rn.Contains("Chr_Helmet_") || rn.Contains("Chr_Hair_")
                               || rn.Contains("Chr_HeadCoverings_") || rn.Contains("Chr_FacialHair_")
                               || rn.Contains("Helmet") || rn.Contains("Crown");
                if (isHeadPart)
                {
                    if (!hasHeadB) { headB = r.bounds; hasHeadB = true; }
                    else headB.Encapsulate(r.bounds);
                }
            }

            Vector3 target;
            float frameHeight;
            if (hasHeadB && headB.size.y > 0.08f)
            {
                // Shift target slightly below head center so upper chest & pauldrons anchor the bottom of the portrait
                target = new Vector3(headB.center.x, headB.center.y - headB.size.y * 0.24f, headB.center.z);
                frameHeight = Mathf.Clamp(headB.size.y * 2.05f, 0.56f, 1.05f);
            }
            else if (hasFullB)
            {
                target = new Vector3(fullB.center.x, fullB.max.y - fullB.size.y * 0.16f, fullB.center.z);
                frameHeight = Mathf.Clamp(fullB.size.y * 0.36f, 0.58f, 1.00f);
            }
            else
            {
                target = StageOrigin + new Vector3(0f, 1.56f, 0f);
                frameHeight = 0.68f;
            }

            // Place camera in front of clone.forward (+20 deg 3/4 heroic bust angle)
            Vector3 fwd = clone.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            fwd.Normalize();

            var camGo = new GameObject("PortraitCam");
            camGo.transform.SetParent(stage.transform, false);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.15f, 0.125f, 0.10f, 1f); // Warm smoked oak studio backdrop
            cam.fieldOfView = 26f;
            cam.nearClipPlane = 0.08f;
            cam.farClipPlane = 20f;
            cam.allowHDR = false;
            float dist = (frameHeight * 0.5f) / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            Vector3 viewDir = Quaternion.Euler(4f, yawAngle, 0f) * fwd;
            cam.transform.position = target + viewDir * dist;
            cam.transform.LookAt(target);

            // Temporarily mute existing scene directional lights so URP's single main directional light
            // is guaranteed to be our studio key light (prevents dark backlit silhouettes in WorldMap/Battle!).
            Light[] sceneLights = UnityEngine.Object.FindObjectsByType<Light>();
            var mutedLights = new System.Collections.Generic.List<Light>(4);
            for (int i = 0; i < sceneLights.Length; i++)
            {
                if (sceneLights[i] != null && sceneLights[i].enabled && sceneLights[i].type == LightType.Directional)
                {
                    sceneLights[i].enabled = false;
                    mutedLights.Add(sceneLights[i]);
                }
            }

            // Studio 3-point lighting: 1 dedicated Main Directional key from camera front-side + 2 Point fill/rim lights
            Vector3 camDir = (cam.transform.position - target).normalized;
            Vector3 keyFrom = Quaternion.Euler(-16f, yawAngle >= 0f ? -24f : 24f, 0f) * camDir;
            AddDirLight(stage.transform, new Color(1.00f, 0.95f, 0.86f), 2.15f, Quaternion.LookRotation(-keyFrom));
            Vector3 fillPos = target + (Quaternion.Euler(6f, yawAngle >= 0f ? 42f : -42f, 0f) * camDir) * 2.0f;
            AddPointLight(stage.transform, fillPos, new Color(0.86f, 0.90f, 0.98f), 7.5f, 8f);
            Vector3 rimPos = target - camDir * 1.6f + Vector3.up * 0.65f;
            AddPointLight(stage.transform, rimPos, new Color(1.00f, 0.86f, 0.62f), 8.0f, 8f);

            var rt = RenderTexture.GetTemporary(PortraitSize, PortraitSize, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            var tex = new Texture2D(PortraitSize, PortraitSize, TextureFormat.RGBA32, false)
            {
                name = texName,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, PortraitSize, PortraitSize), 0, 0);
                tex.Apply();
            }
            finally
            {
                cam.targetTexture = null;
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                for (int i = 0; i < mutedLights.Count; i++)
                    if (mutedLights[i] != null) mutedLights[i].enabled = true;
                DestroySafe(stage);
            }

            try
            {
                string dir = DirPath;
                byte[] pngBytes = tex.EncodeToPNG();

                if (Application.isPlaying)
                {
                    WritePortraitCacheAsync(dir, pngPath, sigPath, pngBytes, sig).Forget();
                }
                else
                {
                    Directory.CreateDirectory(dir);
                    File.WriteAllBytes(pngPath, pngBytes);
                    File.WriteAllText(sigPath, sig);
                }
            }
            catch (Exception)
            {
                // Non-fatal: still return live in-memory texture.
            }

            return tex;
        }

        private static async UniTaskVoid WritePortraitCacheAsync(string dir, string pngPath, string sigPath, byte[] pngBytes, string sig)
        {
            try
            {
                await UniTask.RunOnThreadPool(() =>
                {
                    Directory.CreateDirectory(dir);
                    File.WriteAllBytes(pngPath, pngBytes);
                    File.WriteAllText(sigPath, sig);
                });
            }
            catch (Exception)
            {
                // Non-fatal cache write failure
            }
        }

        private static string ComputeSignature(ModularHeroRecipe r) =>
            $"v3|{r.gender}|{r.headIndex}|{r.hairIndex}|{r.beardIndex}|{r.eyebrowIndex}|{r.helmetIndex}|" +
            $"{r.extraHelmIndex}|{r.torsoIndex}|{r.shoulderIndex}|{r.backIndex}|{r.paletteIndex}|" +
            $"{r.tintIndex}|{r.capeTintIndex}|{(r.heightScale):F2}|{(r.widthScale):F2}";

        private static void AddDirLight(Transform parent, Color col, float intensity, Quaternion rot)
        {
            var go = new GameObject("Light");
            go.transform.SetParent(parent, false);
            var l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = col;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            go.transform.rotation = rot;
        }

        private static void AddPointLight(Transform parent, Vector3 pos, Color col, float intensity, float range)
        {
            var go = new GameObject("PointLight");
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = col;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
        }

        private static void DestroySafe(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }
    }
}
