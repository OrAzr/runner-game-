#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;

namespace OutpostZero.EditorTools
{
    /// <summary>Import settings for the static Meshy gift box (WeaponCrate's pickup visual) - same
    /// "runtime material always replaces the embedded one" convention as BarrelModelImport. No skeleton, so
    /// animation stays off; textures match the squad/enemy crowd's own 1024 ceiling, and giftbox_n.png is
    /// flagged as a normal map so the importer doesn't treat it as sRGB albedo data.</summary>
    public class GiftBoxModelImport : AssetPostprocessor
    {
        static bool IsGiftBoxAsset(string path) => path.Replace('\\', '/').Contains("Resources/Models/GiftBox/");

        void OnPreprocessModel()
        {
            if (!IsGiftBoxAsset(assetPath)) return;
            if (!(assetImporter is ModelImporter importer)) return;
            importer.animationType = ModelImporterAnimationType.None;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.bakeAxisConversion = true;
        }

        void OnPreprocessTexture()
        {
            if (!IsGiftBoxAsset(assetPath)) return;
            if (!(assetImporter is TextureImporter importer)) return;

            importer.maxTextureSize = 1024;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.mipmapEnabled = true;

            if (Path.GetFileNameWithoutExtension(assetPath).EndsWith("_n", StringComparison.OrdinalIgnoreCase))
                importer.textureType = TextureImporterType.NormalMap;
        }
    }
}
#endif
