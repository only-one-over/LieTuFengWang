using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace RiverMarch.Editor
{
    internal static class BattleLabRegistration
    {
        const string Path = "Assets/Scenes/BattleLab.unity";

        [InitializeOnLoadMethod]
        static void Schedule() => EditorApplication.delayCall += Register;

        static void Register()
        {
            if (!AssetDatabase.LoadAssetAtPath<SceneAsset>(Path)) return;
            var scenes=EditorBuildSettings.scenes;
            if (scenes.Any(s=>s.path==Path)) return;
            EditorBuildSettings.scenes=scenes.Append(new EditorBuildSettingsScene(Path,true)).ToArray();
        }

        [MenuItem("RiverMarch/Battle lab/Open setup")]
        static void Open()
        {
            if (Application.isPlaying || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Register();
            EditorSceneManager.OpenScene(Path);
        }
    }
}
