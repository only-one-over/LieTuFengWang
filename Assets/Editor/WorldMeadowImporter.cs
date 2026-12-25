using UnityEditor;

namespace RiverMarch.Editor
{
    internal sealed class WorldMeadowImporter : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Assets/ThirdParty/Synty/Resources/WorldMeadow/", System.StringComparison.Ordinal)) return;
            var texture = (TextureImporter)assetImporter;
            texture.maxTextureSize = 1024;
            texture.alphaSource = TextureImporterAlphaSource.FromInput;
            texture.alphaIsTransparency = true;
            texture.mipmapEnabled = true;
            texture.mipMapsPreserveCoverage = true;
            texture.alphaTestReferenceValue = .32f;
        }
    }
}
