using System;
using System.IO;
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

        /// <summary>
        /// Loads the cached portrait for the given slot if its saved recipe signature matches;
        /// otherwise renders a fresh 256x256 bust from CustomHero.prefab (or returns null on failure).
        /// Caller owns the returned Texture2D and should Destroy it when disposing UI.
        /// </summary>
        public static Texture2D LoadOrCapture(int slot = -1, ModularHeroRecipe recipeOverride = null)
        {
            if (slot < 0) slot = ModularHeroPresetLibrary.GetActiveSlot();
            slot = Mathf.Clamp(slot, 0, ModularHeroPresetLibrary.SlotCount - 1);

            ModularHeroRecipe recipe = recipeOverride;
            if (recipe == null)
            {
                var lib = ModularHeroPresetLibrary.Load();
                recipe = (lib.slots != null && slot < lib.slots.Length && lib.slots[slot] != null)
                    ? lib.slots[slot]
                    : ModularHeroRecipe.Load();
            }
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

            // Render fresh bust from CustomHero.prefab
            GameObject prefab = Resources.Load<GameObject>("ModularHero/CustomHero");
            if (prefab == null) return null;

            GameObject temp = UnityEngine.Object.Instantiate(prefab, StageOrigin, Quaternion.identity);
            try
            {
                var app = temp.GetComponent<ModularHeroAppearance>();
                if (app != null)
                {
                    app.Apply(recipe);
                    app.EnsureIdlePose();
                }
                return CaptureAndSave(app, slot, recipe);
            }
            finally
            {
                DestroySafe(temp);
            }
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
            var portraitRecipe = JsonUtility.FromJson<ModularHeroRecipe>(JsonUtility.ToJson(recipe)) ?? new ModularHeroRecipe();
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
            cam.backgroundColor = new Color(0.088f, 0.074f, 0.060f, 1f); // Smoked oak backdrop matching UiSkin 2.0
            cam.fieldOfView = 26f;
            cam.nearClipPlane = 0.08f;
            cam.farClipPlane = 20f;
            cam.allowHDR = false;
            float dist = (frameHeight * 0.5f) / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            Vector3 viewDir = Quaternion.Euler(4f, 20f, 0f) * fwd;
            cam.transform.position = target + viewDir * dist;
            cam.transform.LookAt(target);

            // Key light from front-left, cool rim from behind-right (relative to camera!)
            AddDirLight(stage.transform, new Color(1.0f, 0.93f, 0.80f), 1.55f, Quaternion.LookRotation(-(Quaternion.Euler(-22f, -32f, 0f) * fwd)));
            AddDirLight(stage.transform, new Color(0.55f, 0.78f, 0.88f), 0.90f, Quaternion.LookRotation(Quaternion.Euler(14f, 145f, 0f) * fwd));
            AddDirLight(stage.transform, new Color(0.85f, 0.78f, 0.68f), 0.35f, Quaternion.LookRotation(-fwd));

            var rt = RenderTexture.GetTemporary(PortraitSize, PortraitSize, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;

            var tex = new Texture2D(PortraitSize, PortraitSize, TextureFormat.RGBA32, false)
            {
                name = $"HeroPortrait_Slot{slot}",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            tex.ReadPixels(new Rect(0, 0, PortraitSize, PortraitSize), 0, 0);
            tex.Apply();

            cam.targetTexture = null;
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            DestroySafe(stage);

            try
            {
                Directory.CreateDirectory(DirPath);
                File.WriteAllBytes(PngPath(slot), tex.EncodeToPNG());
                File.WriteAllText(SigPath(slot), ComputeSignature(recipe));
            }
            catch (Exception)
            {
                // Non-fatal: still return live in-memory texture.
            }

            return tex;
        }

        private static string ComputeSignature(ModularHeroRecipe r) =>
            $"v2|{r.gender}|{r.headIndex}|{r.hairIndex}|{r.beardIndex}|{r.eyebrowIndex}|{r.helmetIndex}|" +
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

        private static void DestroySafe(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }
    }
}
