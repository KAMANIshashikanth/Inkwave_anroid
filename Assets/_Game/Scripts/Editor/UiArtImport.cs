// Import settings for the baked UI art (Task 12, Tools/bake/pages/ui-art.js → Resources/UI): no mip maps (drawn at about
// their own size by uGUI), clamped, bilinear, default compression (block-compressed on Android).
using UnityEditor;

namespace Inkwave.EditorTools
{
    public class UiArtImport : AssetPostprocessor
    {
        public override uint GetVersion() => 1;   // bump to reimport the folder after a settings change

        void OnPreprocessTexture()
        {
            string p = assetPath.Replace('\\', '/');
            if (!p.StartsWith("Assets/_Game/Resources/UI/")) return;
            var imp = (TextureImporter)assetImporter;
            imp.textureType = TextureImporterType.Default;
            imp.mipmapEnabled = false;
            imp.wrapMode = UnityEngine.TextureWrapMode.Clamp;
            imp.filterMode = UnityEngine.FilterMode.Bilinear;
            imp.alphaIsTransparency = true;
            imp.npotScale = TextureImporterNPOTScale.None;
            imp.textureCompression = TextureImporterCompression.Compressed;
        }
    }
}
