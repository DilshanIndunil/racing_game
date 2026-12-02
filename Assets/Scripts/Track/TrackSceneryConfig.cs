using UnityEngine;

namespace RacingGame
{
    /// <summary>
    /// Holds scenery model references (trackside trees, horizon mountain range, and city skyline buildings)
    /// stored in Assets/Resources/TrackSceneryConfig.asset for Editor and Build support.
    /// </summary>
    [CreateAssetMenu(fileName = "TrackSceneryConfig", menuName = "Racing Game/Track Scenery Config")]
    public class TrackSceneryConfig : ScriptableObject
    {
        [Header("Trackside Trees")]
        public GameObject TreeModelPrefab;
        public GameObject ConiferTreePrefab;

        [Tooltip("Number of trees scattered outside the racing circuit.")]
        public int TreeCount = 115;

        [Tooltip("Minimum randomized tree height in meters.")]
        public float MinTreeHeight = 9.0f;

        [Tooltip("Maximum randomized tree height in meters.")]
        public float MaxTreeHeight = 15.5f;

        [Header("Drive-Through Track Bridge & Mountain Landmarks")]
        public GameObject TrackBridgePrefab;
        public GameObject HilltopCastlePrefab;

        [Header("Mountain Rocks, Cliffs, Roadside Grass & Signs")]
        public GameObject RocksAndStonesPackPrefab;
        public GameObject RocksCliffsPackPrefab;
        public GameObject StylizedRockPrefab;
        public GameObject GrassPackPrefab;
        public GameObject SnowdropPackPrefab;
        public GameObject RoadSignsPackPrefab;

        [Header("Background Mountains & City Skyline")]
        public GameObject MountainRangePrefab;
        public GameObject NewYorkBuildingsPrefab;
        public GameObject LowPolyBuildingsPrefab;

        [Tooltip("Number of mountain range segments encircling the horizon.")]
        public int MountainRingCount = 10;

        [Tooltip("Target height of background mountain peaks in meters.")]
        public float MountainTargetHeight = 155f;

        [Tooltip("Target height of city skyline skyscraper clusters in meters.")]
        public float BuildingClusterTargetHeight = 110f;

        [Header("Trackside Audience & Race Starter Girl")]
        public GameObject AudienceCrowdPrefab;
        public GameObject StarterGirlPrefab;

        [Tooltip("Target average height of the cheering audience crowd in meters.")]
        public float AudienceTargetHeight = 2.0f;

        [Tooltip("Extra Y rotation (degrees) for the audience crowd if needed.")]
        public float AudienceYawOffset = 0f;

        [Tooltip("Target height of the race starter girl in meters (human height ~1.80m).")]
        public float StarterGirlHeight = 1.82f;

        [Tooltip("Extra Y rotation (degrees) for the starter girl (set 180 if facing away from cars).")]
        public float StarterGirlYawOffset = 0f;

        /// <summary>
        /// Returns the Resources asset name for a specific track theme so Unity only loads
        /// the heavy 3D scenery prefabs actually used by the selected track.
        /// </summary>
        public static string GetResourceNameForTheme(TrackTheme theme)
        {
            return theme switch
            {
                TrackTheme.MountainValley => "TrackScenery_Mountain",
                TrackTheme.MetroCity => "TrackScenery_City",
                _ => "TrackScenery_Hybrid"
            };
        }
    }
}
