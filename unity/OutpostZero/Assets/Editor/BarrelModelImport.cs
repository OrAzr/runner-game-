#if UNITY_EDITOR
using UnityEditor;

namespace OutpostZero.EditorTools
{
    /// <summary>Import settings for the static Meshy barrel (same "runtime material always replaces the
    /// embedded one" convention as WeaponModelImport). No skeleton, so animation stays off; textures match
    /// the squad/enemy crowd's own 1024 ceiling since RewardBarrel.ApplyModel builds one shared material
    /// across every barrel instance regardless.</summary>
    public class BarrelModelImport : AssetPostprocessor
    {
        static bool IsBarrelAsset(string path) => path.Replace('\\', '/').Contains("Resources/Models/Barrel/");

        void OnPreprocessModel()
        {
            if (!IsBarrelAsset(assetPath)) return;
            if (!(assetImporter is ModelImporter importer)) return;
            importer.animationType = ModelImporterAnimationType.None;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.bakeAxisConversion = true;
        }

        void OnPreprocessTexture()
        {
            if (!IsBarrelAsset(assetPath)) return;
            if (!(assetImporter is TextureImporter importer)) return;

            importer.maxTextureSize = 1024;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.mipmapEnabled = true;
        }
    }
}
#endif
