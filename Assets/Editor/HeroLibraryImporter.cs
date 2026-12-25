using System.Linq;
using UnityEditor;

namespace RiverMarch.Editor
{
    // Quaternius Universal Animation Library Standard, non-root-motion Unity FBX (CC0).
    internal sealed class HeroLibraryImporter : AssetPostprocessor
    {
        internal const string Path = "Assets/ThirdParty/CuratedAnims/UAL1_Standard.fbx";

        void OnPreprocessModel()
        {
            if (assetPath != Path) return;
            var model = (ModelImporter)assetImporter;
            model.animationType = ModelImporterAnimationType.Human;
            model.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            model.importAnimation = true;
            model.materialImportMode = ModelImporterMaterialImportMode.None;
        }

        void OnPreprocessAnimation()
        {
            if (assetPath != Path) return;
            var model = (ModelImporter)assetImporter;
            var clips = model.defaultClipAnimations.Where(c => c.name is
                "Sword_Idle" or "Sword_Attack" or "Punch_Jab" or "Punch_Cross" or "Hit_Chest" or "Hit_Head").ToArray();
            foreach (var c in clips)
            {
                c.loopTime = c.loopPose = c.name == "Sword_Idle";
                c.lockRootRotation = c.lockRootHeightY = c.lockRootPositionXZ = true;
                c.keepOriginalOrientation = c.keepOriginalPositionY = true;
                c.keepOriginalPositionXZ = false;
            }
            if (clips.Length > 0) model.clipAnimations = clips;
        }
    }
}
