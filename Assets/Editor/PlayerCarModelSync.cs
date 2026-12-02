#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace RacingGame.Editor
{
    /// <summary>
    /// Automatically creates and keeps Assets/Resources/PlayerCarModelConfig.asset linked
    /// to the Player's BMW M4 CSL and the 3 AI Rival BMW models under Assets/Models/Cars/,
    /// and restores authentic URP PBR colors for BMW M4 CSL materials.
    /// </summary>
    [InitializeOnLoad]
    public static class PlayerCarModelSync
    {
        private const string PlayerModelPath = "Assets/Models/Cars/BMW_M4CSL/bmwm8CarSave001.fbx";
        private const string ConfigAssetPath = "Assets/Resources/PlayerCarModelConfig.asset";

        private static readonly (string name, string path, Color color, bool animateWheels, bool enhanceMaterials)[] DefaultRivals =
        {
            ("M4 GT3 EVO",  "Assets/Models/Cars/BMW_M4_GT3_EVO/BMW_M4_GT3_EVO.fbx",              new Color(0.04f, 0.72f, 0.68f), true,  true),
            ("M2 ZACOE",    "Assets/Models/Cars/BMW_M2_G87_ZACOE/BMW_M2_G87_ZACOE.fbx",          new Color(0.62f, 0.24f, 0.96f), true,  true),
            ("E34 STANCE",  "Assets/Models/Cars/BMW_E34_Stance/BMW_E34_Stance.fbx",              new Color(0.95f, 0.76f, 0.16f), true,  true),
            ("720S SPIDER", "Assets/Models/Cars/McLaren_720S_Spider/mclaren_720s_spider.glb",    new Color(1.00f, 0.44f, 0.08f), false, false),
        };

        static PlayerCarModelSync()
        {
            EditorApplication.delayCall += SyncAll;
        }

        private static void SyncAll()
        {
            EnsureConfigExists();
            ApplyAuthenticBMWMaterialsIfUnfixed();
        }

        [MenuItem("Racing Game/Sync All Car Models (Player + Rivals)", priority = 10)]
        public static void EnsureConfigExists()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
            {
                AssetDatabase.CreateFolder("Assets", "Resources");
            }

            var config = AssetDatabase.LoadAssetAtPath<PlayerCarModelConfig>(ConfigAssetPath);
            bool created = false;
            bool dirty = false;

            if (config == null)
            {
                config = ScriptableObject.CreateInstance<PlayerCarModelConfig>();
                config.TargetLength = 4.55f;
                config.ExtraYawOffset = 0f;
                config.VerticalOffset = 0f;
                config.AnimateDetectedWheels = true;
                config.EnhanceImportedMaterials = true;
                config.BodyPaintColor = new Color(0.43f, 0.46f, 0.50f, 1f);
                created = true;
            }

            if (config.CarModelPrefab == null)
            {
                var playerFbx = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerModelPath);
                if (playerFbx != null)
                {
                    config.CarModelPrefab = playerFbx;
                    dirty = true;
                }
            }

            if (config.BodyPaintColor.a < 0.01f)
            {
                config.BodyPaintColor = new Color(0.43f, 0.46f, 0.50f, 1f);
                dirty = true;
            }

            // Ensure all 3 AI Rival car slots are populated
            if (config.RivalCars == null || config.RivalCars.Length < DefaultRivals.Length)
            {
                var newArr = new RivalCarModelEntry[DefaultRivals.Length];
                for (int i = 0; i < DefaultRivals.Length; i++)
                {
                    if (config.RivalCars != null && i < config.RivalCars.Length && config.RivalCars[i] != null)
                        newArr[i] = config.RivalCars[i];
                    else
                        newArr[i] = new RivalCarModelEntry();
                }
                config.RivalCars = newArr;
                dirty = true;
            }

            for (int i = 0; i < DefaultRivals.Length; i++)
            {
                var entry = config.RivalCars[i];
                if (entry.CarModelPrefab == null)
                {
                    var rivalModel = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultRivals[i].path);
                    if (rivalModel != null)
                    {
                        entry.RacerName = DefaultRivals[i].name;
                        entry.CarModelPrefab = rivalModel;
                        entry.MinimapColor = DefaultRivals[i].color;
                        entry.TargetLength = 4.55f;
                        entry.AnimateDetectedWheels = DefaultRivals[i].animateWheels;
                        entry.EnhanceImportedMaterials = DefaultRivals[i].enhanceMaterials;
                        dirty = true;
                    }
                }
                else if (DefaultRivals[i].enhanceMaterials == false && entry.EnhanceImportedMaterials)
                {
                    // Never alter original provided colors on newly provided models!
                    entry.EnhanceImportedMaterials = false;
                    entry.AnimateDetectedWheels = DefaultRivals[i].animateWheels;
                    dirty = true;
                }
            }

            if (created)
            {
                AssetDatabase.CreateAsset(config, ConfigAssetPath);
                AssetDatabase.SaveAssets();
                Debug.Log($"[Turbo Apex] Created {ConfigAssetPath} with Player + 3 AI Rival BMW models.");
            }
            else if (dirty)
            {
                EditorUtility.SetDirty(config);
                AssetDatabase.SaveAssets();
                Debug.Log($"[Turbo Apex] Synced Player + 3 AI Rival BMW models in {ConfigAssetPath}.");
            }
        }

        [MenuItem("Racing Game/Restore Authentic BMW M4 CSL Materials", priority = 12)]
        public static void ForceApplyAuthenticBMWMaterials()
        {
            ApplyBMWMaterialsToFolder(true);
        }

        private static void ApplyAuthenticBMWMaterialsIfUnfixed()
        {
            var plasticMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Models/Cars/BMW_M4CSL/Car plastic dark.mat");
            if (plasticMat == null) return;
            Color c = plasticMat.HasProperty("_BaseColor") ? plasticMat.GetColor("_BaseColor") : Color.black;
            if (c.r > 0.8f && c.g > 0.8f && c.b > 0.8f)
            {
                ApplyBMWMaterialsToFolder(false);
            }
        }

        private static void ApplyBMWMaterialsToFolder(bool logAlways)
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

            var cfg = AssetDatabase.LoadAssetAtPath<PlayerCarModelConfig>(ConfigAssetPath);
            Color paintColor = (cfg != null && cfg.BodyPaintColor.a > 0.01f)
                ? cfg.BodyPaintColor
                : new Color(0.43f, 0.46f, 0.50f, 1f);

            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { "Assets/Models/Cars/BMW_M4CSL" });
            int updatedCount = 0;

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null) continue;

                if (CustomCarModelBuilder.ApplyAuthenticBMWMaterial(mat, mat.name, paintColor, out _))
                {
                    EditorUtility.SetDirty(mat);
                    updatedCount++;
                }
            }

            if (updatedCount > 0)
            {
                AssetDatabase.SaveAssets();
                if (logAlways || updatedCount > 0)
                    Debug.Log($"[Turbo Apex] Restored authentic BMW M4 CSL PBR colors on {updatedCount} materials.");
            }
        }
    }
}
#endif
