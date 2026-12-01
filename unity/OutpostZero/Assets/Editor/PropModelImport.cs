#if UNITY_EDITOR
using UnityEditor;

namespace OutpostZero.EditorTools
{
    /// <summary>Import settings for the static Meshy roadside props (Resources/Models/Props/&lt;name&gt;/&lt;name&gt;.fbx +
    /// _n / _ms textures, produced by tools/blender/glb_to_fbx.py). No animation; the runtime material (PropModel)
    /// always replaces the embedded one; `_n` imports as a normal map and `_ms` as linear metallic-smoothness.</summary>
    public class PropModelImport : AssetPostprocessor
    {
        static bool IsPropAsset(string path) => path.Replace('\\', '/').Contains("Resources/Models/Props/");

        void OnPreprocessModel()
        {
            if (!IsPropAsset(assetPath)) return;
            if (!(assetImporter is ModelImporter importer)) return;
            importer.animationType = ModelImporterAnimationType.None;
            importer.importAnimation = false;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.meshCompression = ModelImporterMeshCompression.Medium;
        }

        void OnPreprocessTexture()
        {
            if (!IsPropAsset(assetPath)) return;
            if (!(assetImporter is TextureImporter importer)) return;
            importer.maxTextureSize = 1024;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.mipmapEnabled = true;
            if (assetPath.EndsWith("_n.png")) importer.textureType = TextureImporterType.NormalMap;
            else if (assetPath.EndsWith("_ms.png")) importer.sRGBTexture = false;
        }
    }
}
#endif
