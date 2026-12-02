#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace RacingGame.Editor
{
    /// <summary>
    /// Automatically configures the imported Tree.fbx URP materials (leaf alpha cutout,
    /// double-sided foliage, bark albedo + normal map, GPU instancing) and links Tree.fbx
    /// to Assets/Resources/TrackSceneryConfig.asset.
    /// </summary>
    [InitializeOnLoad]
    public static class TrackScenerySync
    {
        private const string TreeFbxPath = "Assets/Models/Trees/Tree.fbx";
        private const string ConiferTreeGlbPath = "Assets/Models/Trees/conifer_tree_high-poly.glb";
        private const string BridgeGlbPath = "Assets/Models/Bridge/jaaninoja_bridge_in_turku_kurala_finland.glb";
        private const string CastleGlbPath = "Assets/Models/Landmarks/castle_of_loarre.glb";
        private const string RocksPackGlbPath = "Assets/Models/Rocks/rocks_and_stones_pack.glb";
        private const string RocksCliffsGlbPath = "Assets/Models/Rocks/rocks_set_3.glb";
        private const string StylizedRockGlbPath = "Assets/Models/Rocks/stylized_rocks.glb";
        private const string GrassPackGlbPath = "Assets/Models/Foliage/grass_pack_of_9_vars_lowpoly_game_ready.glb";
        private const string SnowdropPackGlbPath = "Assets/Models/Foliage/snowdrop_pack_lowpoly_gameready_lod.glb";
        private const string RoadSignsGlbPath = "Assets/Models/Props/road_sign_boards_and_grills.glb";
        private const string MountainGlbPath = "Assets/Models/Background/mountain_range_01.glb";
        private const string NewYorkGlbPath = "Assets/Models/Background/new_york_buildings.glb";
        private const string LowPolyCityGlbPath = "Assets/Models/Background/super_low-poly_background_buildings.glb";
        private const string AudienceGlbPath = "Assets/Models/Audience/audience_on_stage_people_whatching_concert.glb";
        private const string StarterGirlGlbPath = "Assets/Models/Gril/mai_shiranui__anime_hot_girl__street_fighter.glb";
        private const string LeavesMatPath = "Assets/Models/Trees/Leavs.mat";
        private const string TrunkMatPath = "Assets/Models/Trees/Trank.mat";
        private const string LeavesTexPath = "Assets/Models/Trees/textures/Leavs_BaseColor_Alpha.png";
        private const string TrunkTexPath = "Assets/Models/Trees/textures/Trank_basecolor.tga.png";
        private const string TrunkNormalPath = "Assets/Models/Trees/textures/Trank_normal.tga.png";
        private const string LegacyConfigAssetPath = "Assets/Resources/TrackSceneryConfig.asset";
        private const string MountainConfigPath = "Assets/Resources/TrackScenery_Mountain.asset";
        private const string CityConfigPath = "Assets/Resources/TrackScenery_City.asset";
        private const string HybridConfigPath = "Assets/Resources/TrackScenery_Hybrid.asset";

        static TrackScenerySync()
        {
            EditorApplication.delayCall += SyncTreeAssets;
        }

        [MenuItem("Racing Game/Sync Scenery Models (Trees, Mountains, Buildings)", priority = 11)]
        public static void SyncTreeAssets()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

            ConfigureTextureImporters();
            ConfigureTreeMaterials();
            EnsureSceneryConfig();
        }

        private static void ConfigureTextureImporters()
        {
            var leafImporter = AssetImporter.GetAtPath(LeavesTexPath) as TextureImporter;
            if (leafImporter != null && !leafImporter.alphaIsTransparency)
            {
                leafImporter.alphaIsTransparency = true;
                leafImporter.mipmapEnabled = true;
                leafImporter.SaveAndReimport();
            }

            var normalImporter = AssetImporter.GetAtPath(TrunkNormalPath) as TextureImporter;
            if (normalImporter != null && normalImporter.textureType != TextureImporterType.NormalMap)
            {
                normalImporter.textureType = TextureImporterType.NormalMap;
                normalImporter.SaveAndReimport();
            }
        }

        private static void ConfigureTreeMaterials()
        {
            bool dirty = false;

            var leavesMat = AssetDatabase.LoadAssetAtPath<Material>(LeavesMatPath);
            var leafTex = AssetDatabase.LoadAssetAtPath<Texture2D>(LeavesTexPath);
            if (leavesMat != null && leafTex != null)
            {
                bool needsUpdate =
                    leavesMat.GetTexture("_BaseMap") != leafTex ||
                    (leavesMat.HasProperty("_AlphaClip") && leavesMat.GetFloat("_AlphaClip") < 0.5f) ||
                    (leavesMat.HasProperty("_Cull") && leavesMat.GetFloat("_Cull") > 0.5f);

                if (needsUpdate)
                {
                    if (leavesMat.HasProperty("_BaseMap")) leavesMat.SetTexture("_BaseMap", leafTex);
                    if (leavesMat.HasProperty("_MainTex")) leavesMat.SetTexture("_MainTex", leafTex);
                    if (leavesMat.HasProperty("_BaseColor")) leavesMat.SetColor("_BaseColor", Color.white);
                    if (leavesMat.HasProperty("_Color")) leavesMat.SetColor("_Color", Color.white);
                    if (leavesMat.HasProperty("_AlphaClip")) leavesMat.SetFloat("_AlphaClip", 1f);
                    if (leavesMat.HasProperty("_Cutoff")) leavesMat.SetFloat("_Cutoff", 0.42f);
                    if (leavesMat.HasProperty("_Cull")) leavesMat.SetFloat("_Cull", 0f); // Double-sided foliage
                    if (leavesMat.HasProperty("_Smoothness")) leavesMat.SetFloat("_Smoothness", 0.16f);
                    if (leavesMat.HasProperty("_Metallic")) leavesMat.SetFloat("_Metallic", 0f);

                    leavesMat.EnableKeyword("_ALPHATEST_ON");
                    leavesMat.SetOverrideTag("RenderType", "TransparentCutout");
                    leavesMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
                    leavesMat.enableInstancing = true;

                    EditorUtility.SetDirty(leavesMat);
                    dirty = true;
                }
            }

            var trunkMat = AssetDatabase.LoadAssetAtPath<Material>(TrunkMatPath);
            var trunkTex = AssetDatabase.LoadAssetAtPath<Texture2D>(TrunkTexPath);
            var trunkNormal = AssetDatabase.LoadAssetAtPath<Texture2D>(TrunkNormalPath);
            if (trunkMat != null && trunkTex != null)
            {
                bool needsUpdate =
                    trunkMat.GetTexture("_BaseMap") != trunkTex ||
                    (trunkNormal != null && trunkMat.GetTexture("_BumpMap") != trunkNormal);

                if (needsUpdate)
                {
                    if (trunkMat.HasProperty("_BaseMap")) trunkMat.SetTexture("_BaseMap", trunkTex);
                    if (trunkMat.HasProperty("_MainTex")) trunkMat.SetTexture("_MainTex", trunkTex);
                    if (trunkMat.HasProperty("_BaseColor")) trunkMat.SetColor("_BaseColor", Color.white);
                    if (trunkMat.HasProperty("_Color")) trunkMat.SetColor("_Color", Color.white);
                    if (trunkNormal != null && trunkMat.HasProperty("_BumpMap"))
                    {
                        trunkMat.SetTexture("_BumpMap", trunkNormal);
                        trunkMat.EnableKeyword("_NORMALMAP");
                    }
                    if (trunkMat.HasProperty("_Smoothness")) trunkMat.SetFloat("_Smoothness", 0.14f);
                    if (trunkMat.HasProperty("_Metallic")) trunkMat.SetFloat("_Metallic", 0f);
                    trunkMat.enableInstancing = true;

                    EditorUtility.SetDirty(trunkMat);
                    dirty = true;
                }
            }

            if (dirty)
            {
                AssetDatabase.SaveAssets();
                Debug.Log("[Turbo Apex] Configured Tree.fbx URP leaf cutout and bark materials.");
            }
        }

        private static void EnsureSceneryConfig()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
            {
                AssetDatabase.CreateFolder("Assets", "Resources");
            }

            // Sync 3 per-track configs so Unity ONLY loads models used by the selected track!
            bool anyChanged = false;
            anyChanged |= SyncSingleTrackConfig(MountainConfigPath, includeTrees: true, includeMountains: true, includeBuildings: false, includeMountainExtras: true, includeCastle: true);
            anyChanged |= SyncSingleTrackConfig(CityConfigPath, includeTrees: false, includeMountains: false, includeBuildings: true, includeMountainExtras: false, includeCastle: false);
            anyChanged |= SyncSingleTrackConfig(HybridConfigPath, includeTrees: true, includeMountains: true, includeBuildings: true, includeMountainExtras: true, includeCastle: false);

            // Remove old monolithic config if present so all ~380MB of models are never loaded together
            if (AssetDatabase.LoadAssetAtPath<TrackSceneryConfig>(LegacyConfigAssetPath) != null)
            {
                AssetDatabase.DeleteAsset(LegacyConfigAssetPath);
                anyChanged = true;
            }

            if (anyChanged)
            {
                AssetDatabase.SaveAssets();
                Debug.Log("[Turbo Apex] Synced per-track on-demand scenery configs (Mountain, City, Hybrid).");
            }
        }

        private static bool SyncSingleTrackConfig(
            string assetPath,
            bool includeTrees,
            bool includeMountains,
            bool includeBuildings,
            bool includeMountainExtras,
            bool includeCastle)
        {
            var config = AssetDatabase.LoadAssetAtPath<TrackSceneryConfig>(assetPath);
            bool created = false;
            bool dirty = false;

            if (config == null)
            {
                config = ScriptableObject.CreateInstance<TrackSceneryConfig>();
                config.TreeCount = 115;
                config.MinTreeHeight = 9.0f;
                config.MaxTreeHeight = 15.5f;
                config.MountainRingCount = 10;
                config.MountainTargetHeight = 155f;
                config.BuildingClusterTargetHeight = 110f;
                config.AudienceTargetHeight = 2.0f;
                config.StarterGirlHeight = 1.82f;
                created = true;
            }

            if (config.MountainRingCount <= 0) { config.MountainRingCount = 10; dirty = true; }
            if (config.MountainTargetHeight < 10f) { config.MountainTargetHeight = 155f; dirty = true; }
            if (config.BuildingClusterTargetHeight < 10f) { config.BuildingClusterTargetHeight = 110f; dirty = true; }
            if (config.AudienceTargetHeight < 0.5f) { config.AudienceTargetHeight = 2.0f; dirty = true; }
            if (config.StarterGirlHeight < 0.5f) { config.StarterGirlHeight = 1.82f; dirty = true; }

            // Assign ONLY the prefabs used by this track; clear unused ones so they never load into memory!
            dirty |= SyncPrefabSlot(ref config.TreeModelPrefab, includeTrees ? TreeFbxPath : null);
            dirty |= SyncPrefabSlot(ref config.ConiferTreePrefab, includeTrees ? ConiferTreeGlbPath : null);
            dirty |= SyncPrefabSlot(ref config.TrackBridgePrefab, includeMountainExtras ? BridgeGlbPath : null);
            dirty |= SyncPrefabSlot(ref config.HilltopCastlePrefab, includeCastle ? CastleGlbPath : null);
            dirty |= SyncPrefabSlot(ref config.RocksAndStonesPackPrefab, includeMountainExtras ? RocksPackGlbPath : null);
            dirty |= SyncPrefabSlot(ref config.RocksCliffsPackPrefab, includeMountainExtras ? RocksCliffsGlbPath : null);
            dirty |= SyncPrefabSlot(ref config.StylizedRockPrefab, includeMountainExtras ? StylizedRockGlbPath : null);
            dirty |= SyncPrefabSlot(ref config.GrassPackPrefab, includeMountainExtras ? GrassPackGlbPath : null);
            dirty |= SyncPrefabSlot(ref config.SnowdropPackPrefab, includeMountainExtras ? SnowdropPackGlbPath : null);
            dirty |= SyncPrefabSlot(ref config.RoadSignsPackPrefab, RoadSignsGlbPath);
            dirty |= SyncPrefabSlot(ref config.MountainRangePrefab, includeMountains ? MountainGlbPath : null);
            dirty |= SyncPrefabSlot(ref config.NewYorkBuildingsPrefab, includeBuildings ? NewYorkGlbPath : null);
            dirty |= SyncPrefabSlot(ref config.LowPolyBuildingsPrefab, includeBuildings ? LowPolyCityGlbPath : null);
            dirty |= SyncPrefabSlot(ref config.AudienceCrowdPrefab, AudienceGlbPath);
            dirty |= SyncPrefabSlot(ref config.StarterGirlPrefab, StarterGirlGlbPath);

            if (created)
            {
                AssetDatabase.CreateAsset(config, assetPath);
                return true;
            }
            if (dirty)
            {
                EditorUtility.SetDirty(config);
                return true;
            }
            return false;
        }

        private static bool SyncPrefabSlot(ref GameObject slot, string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath))
            {
                if (slot != null) { slot = null; return true; }
                return false;
            }

            if (slot == null)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                if (prefab != null) { slot = prefab; return true; }
            }
            return false;
        }
    }
}
#endif
