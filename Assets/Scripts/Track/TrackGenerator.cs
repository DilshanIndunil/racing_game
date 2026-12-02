using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace RacingGame
{
    /// <summary>
    /// Procedurally constructs the entire 3D racing circuit, guardrails, curbs, start gantry,
    /// boost pads, corner chevrons, grandstands, trees, and horizon mountains from a TrackSpline.
    /// Loads ONLY the active track's scenery models on demand and frees previous track assets on switch.
    /// </summary>
    [RequireComponent(typeof(TrackSpline))]
    public class TrackGenerator : MonoBehaviour
    {
        public const int DefaultNearLayer = 8;
        public const int DefaultTreeLayer = 9;
        public const int DefaultBuildingLayer = 10;

        public TrackSpline Spline { get; private set; }
        public Renderer[] StartLightRenderers { get; private set; }
        public RaceStarterGirlController StarterGirl { get; private set; }
        public TrackVisibilityCuller VisibilityCuller { get; private set; }
        public TrackTheme CurrentTheme { get => _builtTheme; private set => _builtTheme = value; }

        [SerializeField] private TrackTheme _builtTheme = TrackTheme.MountainValley;
        [SerializeField] private bool _hasBuiltTrack;

        private enum SceneryKind { Grandstand, Building, Skyline, Mountain, Tree }

        private struct OccupiedFootprint
        {
            public Vector2 Center;
            public float Radius;
            public SceneryKind Kind;
        }

        private Material _lightOffMat;
        private Material _lightRedMat;
        private Material _lightGreenMat;
        private Material _trackLampMat;
        private readonly List<Light> _trackLampLights = new List<Light>();
        private readonly List<GameObject> _audienceCrowdRoots = new List<GameObject>();
        private readonly List<OccupiedFootprint> _occupiedFootprints = new List<OccupiedFootprint>();
        private readonly Dictionary<GameObject, Bounds> _boundsCache = new Dictionary<GameObject, Bounds>();
        private TrackSceneryConfig _activeSceneryConfig;
        private Coroutine _unloadRoutine;
        private float _currentLampBlend;

        // 2D spatial hash grid over strided spline samples (60m cells) -> ~15x faster BuildGroundPlane & IsNearTrack!
        private const float SpatialCellSize = 60f;
        private const float InvSpatialCellSize = 1f / SpatialCellSize;
        private TrackSpline _spatialGridSpline;
        private int _spatialGridSampleCount;
        private Vector3[] _spatialSamplePts;
        private int[][] _spatialCells;
        private int _spatialGridW;
        private int _spatialGridH;
        private float _spatialMinX;
        private float _spatialMinZ;
        private float _spatialMaxX;
        private float _spatialMaxZ;

        private void RegisterFootprint(Vector3 worldPos, float radius, SceneryKind kind)
        {
            _occupiedFootprints.Add(new OccupiedFootprint
            {
                Center = new Vector2(worldPos.x, worldPos.z),
                Radius = Mathf.Max(0.5f, radius),
                Kind = kind
            });
        }

        private bool OverlapsAnyFootprint(Vector3 worldPos, float radius, float extraPadding = 0f)
        {
            Vector2 p = new Vector2(worldPos.x, worldPos.z);
            for (int i = 0; i < _occupiedFootprints.Count; i++)
            {
                var occ = _occupiedFootprints[i];
                float minDist = occ.Radius + radius + extraPadding;
                Vector2 d = p - occ.Center;
                if (d.sqrMagnitude < minDist * minDist)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Clean geographic zoning for Track 3 (Hybrid GP):
        /// North / Main Straight sector = City Skyscrapers, South / Back-Straight Alpine Pass = Mountains & Pine Forest.
        /// Prevents buildings, trees, and mountains from stacking on the exact same road segments!
        /// </summary>
        private static bool IsHybridCitySector(float normalizedT)
        {
            return normalizedT < 0.40f || normalizedT > 0.88f;
        }

        public static int ResolveSceneryLayer(string layerName, int fallbackLayer)
        {
            int idx = LayerMask.NameToLayer(layerName);
            return (idx >= 0 && idx < 32) ? idx : fallbackLayer;
        }

        private static void SetLayerRecursively(GameObject root, int layer)
        {
            if (root == null || layer < 0 || layer >= 32) return;
            root.layer = layer;
            Transform t = root.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                SetLayerRecursively(t.GetChild(i).gameObject, layer);
            }
        }

        private static void EnableInstancingOnPrefab(GameObject prefab)
        {
            if (prefab == null) return;
            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var mats = renderers[i].sharedMaterials;
                if (mats == null) continue;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] != null && !mats[m].enableInstancing)
                    {
                        mats[m].enableInstancing = true;
                    }
                }
            }
        }

        /// <summary>
        /// Returns true if a valid track matching the requested theme is already built in the scene
        /// (allowing startup to reuse a pre-built scene track with zero duplicate generation!).
        /// </summary>
        public bool IsTrackReadyForTheme(TrackTheme theme)
        {
            if (!_hasBuiltTrack || _builtTheme != theme) return false;
            var roadObj = transform.Find("RoadSurface");
            var roadMf = roadObj != null ? roadObj.GetComponent<MeshFilter>() : null;
            return transform.childCount > 0 && roadMf != null && roadMf.sharedMesh != null;
        }

        public void EnsureRuntimeBindings()
        {
            if (Spline == null) Spline = GetComponent<TrackSpline>();
            if (Spline == null) Spline = gameObject.AddComponent<TrackSpline>();
            if (Spline.Samples == null || Spline.Samples.Length == 0)
                Spline.BuildSamples();

            var roadObj = transform.Find("RoadSurface");
            var roadMf = roadObj != null ? roadObj.GetComponent<MeshFilter>() : null;
            if (transform.childCount == 0 || roadMf == null || roadMf.sharedMesh == null)
            {
                GenerateTrack();
                return;
            }

            _hasBuiltTrack = true;

            var scenery = transform.Find("Scenery");
            if (_trackLampLights.Count == 0 && scenery != null)
            {
                foreach (var l in scenery.GetComponentsInChildren<Light>(true))
                {
                    if (l.transform.parent != null && l.transform.parent.name.StartsWith("TrackLamp_"))
                        _trackLampLights.Add(l);
                }
            }

            if (_audienceCrowdRoots.Count == 0 && scenery != null)
            {
                foreach (var tr in scenery.GetComponentsInChildren<Transform>(true))
                {
                    if (tr.name == "AnimatedCheeringCrowd")
                        _audienceCrowdRoots.Add(tr.gameObject);
                }
            }

            if (_lightOffMat == null)
                _lightOffMat = MaterialLibrary.CreateLit(new Color(0.15f, 0.15f, 0.15f), 0.1f, 0.5f);
            if (_lightRedMat == null)
                _lightRedMat = MaterialLibrary.CreateEmissive(new Color(1f, 0.15f, 0.1f), new Color(3f, 0.2f, 0.1f), 0.8f);
            if (_lightGreenMat == null)
                _lightGreenMat = MaterialLibrary.CreateEmissive(new Color(0.15f, 1f, 0.3f), new Color(0.2f, 3f, 0.4f), 0.8f);

            if (StartLightRenderers == null || StartLightRenderers.Length == 0)
            {
                var found = new Renderer[3];
                var gantry = transform.Find("StartFinishGantry");
                if (gantry != null)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        var bulb = gantry.Find($"StartLight_{i}");
                        if (bulb != null) found[i] = bulb.GetComponent<Renderer>();
                    }
                }
                StartLightRenderers = found;
            }

            if (StarterGirl == null)
            {
                StarterGirl = GetComponentInChildren<RaceStarterGirlController>(true);
            }

            EnsureVisibilityCuller();
            VisibilityCuller.RebuildFromHierarchy(transform);
        }

        private void EnsureVisibilityCuller()
        {
            if (VisibilityCuller == null) VisibilityCuller = GetComponent<TrackVisibilityCuller>();
            if (VisibilityCuller == null) VisibilityCuller = gameObject.AddComponent<TrackVisibilityCuller>();
        }

        private static Transform GetOrCreateSpatialChunk(
            Transform parent, Vector3 worldPos, Dictionary<Vector2Int, Transform> chunks, float cellSize = 140f)
        {
            Vector2Int key = new Vector2Int(
                Mathf.FloorToInt(worldPos.x / cellSize),
                Mathf.FloorToInt(worldPos.z / cellSize));

            if (!chunks.TryGetValue(key, out Transform chunk))
            {
                var chunkGo = new GameObject($"Chunk_{key.x}_{key.y}");
                chunkGo.transform.SetParent(parent, false);
                chunk = chunkGo.transform;
                chunks[key] = chunk;
            }
            return chunk;
        }

        private static void CombineSpatialChunksAtRuntime(Dictionary<Vector2Int, Transform> chunks)
        {
            if (!Application.isPlaying) return;
            foreach (var kv in chunks)
            {
                if (kv.Value != null)
                    StaticBatchingUtility.Combine(kv.Value.gameObject);
            }
        }

        public void GenerateTrack(TrackPreset preset)
        {
            Spline = GetComponent<TrackSpline>();
            if (Spline == null) Spline = gameObject.AddComponent<TrackSpline>();

            if (preset != null)
            {
                CurrentTheme = preset.Theme;
                Spline.ApplyPreset(preset);
            }
            GenerateTrack(CurrentTheme);
        }

        public void GenerateTrack()
        {
            GenerateTrack(CurrentTheme);
        }

        public void GenerateTrack(TrackTheme theme)
        {
            bool hadPreviousTrack = transform.childCount > 0;
            CurrentTheme = theme;
            Spline = GetComponent<TrackSpline>();
            if (Spline == null) Spline = gameObject.AddComponent<TrackSpline>();
            Spline.BuildSamples();

            // Clear & detach previous generated children immediately so transform.Find & colliders never touch old objects
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var child = transform.GetChild(i).gameObject;
                if (Application.isPlaying)
                {
                    child.SetActive(false);
                    child.transform.SetParent(null, false);
                    Destroy(child);
                }
                else
                {
                    DestroyImmediate(child);
                }
            }
            StartLightRenderers = null;
            StarterGirl = null;
            _trackLampLights.Clear();
            _audienceCrowdRoots.Clear();
            _occupiedFootprints.Clear();
            _boundsCache.Clear();
            _activeSceneryConfig = null;
            _trackLampMat = null;
            _spatialCells = null;
            _spatialGridSpline = null;
            BuildSplineSpatialGrid();

            PhysicsMaterial roadPhysMat = new PhysicsMaterial("RoadPhysics")
            {
                dynamicFriction = 0.05f,
                staticFriction = 0.05f,
                bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounceCombine = PhysicsMaterialCombine.Minimum
            };

            PhysicsMaterial wallPhysMat = new PhysicsMaterial("WallPhysics")
            {
                dynamicFriction = 0.02f,
                staticFriction = 0.02f,
                bounciness = 0.12f,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounceCombine = PhysicsMaterialCombine.Average
            };

            // Load ONLY the selected track's scenery config (never all 380MB of models at once!)
            _activeSceneryConfig = LoadThemeSceneryConfig(CurrentTheme);

            BuildGroundPlane();
            BuildRoadAndCurbs(roadPhysMat);
            BuildEmbankments();
            BuildGuardrails(wallPhysMat);
            BuildStartFinishGantry();
            BuildBoostPads();
            BuildCornerChevrons();
            BuildScenery();

            // Drop temporary references so previous track prefabs can be cleanly unloaded from RAM/VRAM
            _activeSceneryConfig = null;
            _boundsCache.Clear();
            _occupiedFootprints.Clear();
            _hasBuiltTrack = true;

            // Index all purely-visual scenery chunks & landmarks for live driving frustum/distance culling!
            EnsureVisibilityCuller();
            VisibilityCuller.RebuildFromHierarchy(transform);

            if (Application.isPlaying && hadPreviousTrack)
            {
                if (_unloadRoutine != null) StopCoroutine(_unloadRoutine);
                _unloadRoutine = StartCoroutine(UnloadUnusedTrackAssetsNextFrame());
            }
        }

        private static TrackSceneryConfig LoadThemeSceneryConfig(TrackTheme theme)
        {
            string resName = TrackSceneryConfig.GetResourceNameForTheme(theme);
            var cfg = Resources.Load<TrackSceneryConfig>(resName);
            if (cfg == null)
            {
                // Graceful fallback if legacy monolithic asset still exists
                cfg = Resources.Load<TrackSceneryConfig>("TrackSceneryConfig");
            }
            return cfg;
        }

        private IEnumerator UnloadUnusedTrackAssetsNextFrame()
        {
            // Wait one frame for Destroy()'d previous track GameObjects to flush before releasing VRAM/RAM
            yield return null;
            yield return Resources.UnloadUnusedAssets();
            _unloadRoutine = null;
        }

        private void BuildGroundPlane()
        {
            ComputeTrackXZBounds(out Vector3 center, out float maxHalfExtent, out _, out _);

            // Build a high-resolution contoured terrain mesh that climbs with hills & drops into pallam valleys.
            // Two strict safeguards guarantee ZERO green grass can EVER poke onto the asphalt in concave valleys:
            //  1) Terrain quads directly underneath the road surface are omitted (cleanly covered by high-res embankments).
            //  2) All terrain vertices within 32m of the road sit strictly BELOW the lowest nearby road sample (minNearbyRoadY - 2.6m),
            //     so even wide diagonal terrain triangle chords stay completely beneath concave dips & curves!
            float halfSpan = maxHalfExtent + 820f;
            int grid = 152;
            int vertsPerSide = grid + 1;
            var verts = new Vector3[vertsPerSide * vertsPerSide];
            var uvs = new Vector2[vertsPerSide * vertsPerSide];
            var distsToRoad = new float[vertsPerSide * vertsPerSide];
            var trisList = new List<int>(grid * grid * 6);

            float uvTile = 28f;
            float minY = 0f;

            for (int gz = 0; gz < vertsPerSide; gz++)
            {
                float vz = gz / (float)grid;
                float wz = center.z + Mathf.Lerp(-halfSpan, halfSpan, vz);
                int row = gz * vertsPerSide;

                for (int gx = 0; gx < vertsPerSide; gx++)
                {
                    float vx = gx / (float)grid;
                    float wx = center.x + Mathf.Lerp(-halfSpan, halfSpan, vx);
                    float wy = GetTerrainHeightWithRoadDist(wx, wz, true, out float distToRoad);
                    if (wy < minY) minY = wy;

                    int idx = row + gx;
                    verts[idx] = new Vector3(wx, wy, wz);
                    uvs[idx] = new Vector2((wx - center.x) / uvTile, (wz - center.z) / uvTile);
                    distsToRoad[idx] = distToRoad;
                }
            }

            float roadCutoutDist = Spline.RoadWidth * 0.5f + Spline.CurbWidth + 1.5f;
            for (int gz = 0; gz < grid; gz++)
            {
                int row = gz * vertsPerSide;
                int nextRow = (gz + 1) * vertsPerSide;
                for (int gx = 0; gx < grid; gx++)
                {
                    int bl = row + gx;
                    int br = bl + 1;
                    int tl = nextRow + gx;
                    int tr = tl + 1;

                    // Cut out any terrain quad whose center or corner sits directly under the asphalt road surface
                    float qCenterX = (verts[bl].x + verts[tr].x) * 0.5f;
                    float qCenterZ = (verts[bl].z + verts[tr].z) * 0.5f;
                    float minCornerDist = Mathf.Min(
                        Mathf.Min(distsToRoad[bl], distsToRoad[br]),
                        Mathf.Min(distsToRoad[tl], distsToRoad[tr]));
                    if (minCornerDist < roadCutoutDist || IsNearTrack(new Vector3(qCenterX, 0f, qCenterZ), roadCutoutDist))
                    {
                        continue;
                    }

                    trisList.Add(bl); trisList.Add(tl); trisList.Add(tr);
                    trisList.Add(bl); trisList.Add(tr); trisList.Add(br);
                }
            }

            Material groundMat = (CurrentTheme == TrackTheme.MetroCity)
                ? MaterialLibrary.CreateCityGroundMaterial()
                : MaterialLibrary.CreateGrassMaterial();

            var groundGo = CreateMeshObject("GroundTerrain", verts, uvs, trisList.ToArray(), groundMat, false, null);
            var mr = groundGo.GetComponent<Renderer>();
            if (mr != null) mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Far distant horizon apron far below valleys so camera never sees empty sky beneath distant horizon mountains
            var skirt = GameObject.CreatePrimitive(PrimitiveType.Plane);
            skirt.name = "FarHorizonApron";
            skirt.transform.SetParent(transform, false);
            skirt.transform.position = new Vector3(center.x, minY - 26f, center.z);
            skirt.transform.localScale = new Vector3(720f, 1f, 720f);
            var smr = skirt.GetComponent<Renderer>();
            smr.sharedMaterial = groundMat;
            smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            DestroyCollider(skirt);
        }

        /// <summary>
        /// Computes smooth contoured terrain elevation (Y) matching every uphill climb and downhill pallam drop.
        /// Used by the terrain mesh, road embankments, trees, buildings, and mountains so nothing floats or clips!
        /// </summary>
        public float GetTerrainHeight(float wx, float wz, bool applyRoadClearanceDip = false)
        {
            return GetTerrainHeightWithRoadDist(wx, wz, applyRoadClearanceDip, out _);
        }

        private void EnsureSplineSpatialGrid()
        {
            if (Spline == null || Spline.Samples == null || Spline.Samples.Length == 0)
            {
                _spatialCells = null;
                return;
            }
            if (_spatialCells != null &&
                _spatialGridSpline == Spline &&
                _spatialGridSampleCount == Spline.Samples.Length)
            {
                return;
            }
            BuildSplineSpatialGrid();
        }

        private void BuildSplineSpatialGrid()
        {
            var samples = Spline != null ? Spline.Samples : null;
            if (samples == null || samples.Length == 0)
            {
                _spatialCells = null;
                _spatialSamplePts = null;
                _spatialGridSpline = null;
                _spatialGridSampleCount = 0;
                return;
            }

            int stride = samples.Length >= 400 ? 2 : 1;
            int count = (samples.Length + stride - 1) / stride;
            _spatialSamplePts = new Vector3[count];

            float minX = float.MaxValue, maxX = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            int write = 0;
            for (int i = 0; i < samples.Length; i += stride)
            {
                Vector3 p = samples[i].Position;
                _spatialSamplePts[write++] = p;
                if (p.x < minX) minX = p.x;
                if (p.x > maxX) maxX = p.x;
                if (p.z < minZ) minZ = p.z;
                if (p.z > maxZ) maxZ = p.z;
            }

            _spatialMinX = minX;
            _spatialMaxX = maxX;
            _spatialMinZ = minZ;
            _spatialMaxZ = maxZ;

            _spatialGridW = Mathf.Max(1, Mathf.FloorToInt((maxX - minX) * InvSpatialCellSize) + 1);
            _spatialGridH = Mathf.Max(1, Mathf.FloorToInt((maxZ - minZ) * InvSpatialCellSize) + 1);

            int totalCells = _spatialGridW * _spatialGridH;
            var counts = new int[totalCells];
            for (int i = 0; i < count; i++)
            {
                Vector3 p = _spatialSamplePts[i];
                int cx = Mathf.Clamp(Mathf.FloorToInt((p.x - minX) * InvSpatialCellSize), 0, _spatialGridW - 1);
                int cz = Mathf.Clamp(Mathf.FloorToInt((p.z - minZ) * InvSpatialCellSize), 0, _spatialGridH - 1);
                counts[cz * _spatialGridW + cx]++;
            }

            _spatialCells = new int[totalCells][];
            var cursors = new int[totalCells];
            for (int c = 0; c < totalCells; c++)
            {
                if (counts[c] > 0)
                    _spatialCells[c] = new int[counts[c]];
            }

            for (int i = 0; i < count; i++)
            {
                Vector3 p = _spatialSamplePts[i];
                int cx = Mathf.Clamp(Mathf.FloorToInt((p.x - minX) * InvSpatialCellSize), 0, _spatialGridW - 1);
                int cz = Mathf.Clamp(Mathf.FloorToInt((p.z - minZ) * InvSpatialCellSize), 0, _spatialGridH - 1);
                int cellIdx = cz * _spatialGridW + cx;
                _spatialCells[cellIdx][cursors[cellIdx]++] = i;
            }

            _spatialGridSpline = Spline;
            _spatialGridSampleCount = samples.Length;
        }

        private float GetTerrainHeightWithRoadDist(float wx, float wz, bool applyRoadClearanceDip, out float nearestDist)
        {
            EnsureSplineSpatialGrid();
            if (_spatialCells == null || _spatialSamplePts == null || _spatialSamplePts.Length == 0)
            {
                nearestDist = 999f;
                return -0.05f;
            }

            float ambientY = (CurrentTheme == TrackTheme.MetroCity)
                ? -0.25f
                : (Mathf.Sin(wx * 0.0055f) * Mathf.Cos(wz * 0.0048f) * 6.5f +
                   Mathf.Sin((wx + wz) * 0.0028f) * 4.5f - 1.5f);

            // Fast O(1) reject for ~70% of far countryside vertices (>300m outside track AABB: trackInfluence == 0!)
            const float maxInfluenceRadius = 300f;
            if (wx < _spatialMinX - maxInfluenceRadius || wx > _spatialMaxX + maxInfluenceRadius ||
                wz < _spatialMinZ - maxInfluenceRadius || wz > _spatialMaxZ + maxInfluenceRadius)
            {
                nearestDist = 999f;
                return ambientY;
            }

            float bestSqr = float.MaxValue;
            float nearestRoadY = 0f;
            float minLocalRoadY = float.MaxValue;
            float weightedY = 0f;
            float weightSum = 0f;

            // 42m radius catches every road sample that a 20m terrain triangle chord could span over a concave valley!
            const float localGuardSqr = 42f * 42f;
            const float maxInfluenceSqr = 90000f; // 300m^2

            int cellRadius = Mathf.CeilToInt(maxInfluenceRadius * InvSpatialCellSize); // 5 cells = exact 300m coverage
            int centerCx = Mathf.FloorToInt((wx - _spatialMinX) * InvSpatialCellSize);
            int centerCz = Mathf.FloorToInt((wz - _spatialMinZ) * InvSpatialCellSize);
            int minCx = Mathf.Max(0, centerCx - cellRadius);
            int maxCx = Mathf.Min(_spatialGridW - 1, centerCx + cellRadius);
            int minCz = Mathf.Max(0, centerCz - cellRadius);
            int maxCz = Mathf.Min(_spatialGridH - 1, centerCz + cellRadius);

            for (int cz = minCz; cz <= maxCz; cz++)
            {
                int rowOffset = cz * _spatialGridW;
                for (int cx = minCx; cx <= maxCx; cx++)
                {
                    int[] bucket = _spatialCells[rowOffset + cx];
                    if (bucket == null) continue;

                    for (int k = 0; k < bucket.Length; k++)
                    {
                        Vector3 p = _spatialSamplePts[bucket[k]];
                        float dx = p.x - wx;
                        float dz = p.z - wz;
                        float sqr = dx * dx + dz * dz;

                        if (sqr < bestSqr)
                        {
                            bestSqr = sqr;
                            nearestRoadY = p.y;
                        }

                        if (sqr < localGuardSqr && p.y < minLocalRoadY)
                        {
                            minLocalRoadY = p.y;
                        }

                        if (sqr < maxInfluenceSqr)
                        {
                            float w = 1f / (sqr + 480f);
                            weightedY += p.y * w;
                            weightSum += w;
                        }
                    }
                }
            }

            if (bestSqr >= maxInfluenceSqr)
            {
                nearestDist = 999f;
                return ambientY;
            }

            nearestDist = Mathf.Sqrt(bestSqr);
            float avgRoadY = weightSum > 0.00001f ? (weightedY / weightSum) : nearestRoadY;

            // Exact road height near track -> smooth blended height mid-range -> gentle natural base countryside far away
            float nearExactBlend = 1f - SmoothStep01(18f, 90f, nearestDist);
            float trackInfluence = 1f - SmoothStep01(24f, 280f, nearestDist);
            float roadContouredY = Mathf.Lerp(avgRoadY, nearestRoadY, nearExactBlend);

            float y = Mathf.Lerp(ambientY, roadContouredY, trackInfluence);

            if (applyRoadClearanceDip && minLocalRoadY < float.MaxValue * 0.5f)
            {
                // Guarantee EVERY terrain vertex near the road stays strictly below the lowest nearby road sample
                // so diagonal triangle chords NEVER cut up through concave pallam valleys or steep crests!
                float guardBlend = 1f - SmoothStep01(16f, 40f, nearestDist);
                float maxAllowedY = minLocalRoadY - Mathf.Lerp(0.4f, 2.8f, guardBlend);
                if (y > maxAllowedY) y = maxAllowedY;
            }

            return y;
        }

        private static float SmoothStep01(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / Mathf.Max(0.0001f, edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        public void ComputeTrackXZBounds(out Vector3 center, out float maxHalfExtent, out Vector2 minXZ, out Vector2 maxXZ)
        {
            var samples = Spline != null ? Spline.Samples : null;
            if (samples == null || samples.Length == 0)
            {
                center = new Vector3(260f, 0f, 40f);
                maxHalfExtent = 450f;
                minXZ = new Vector2(-20f, -400f);
                maxXZ = new Vector2(540f, 480f);
                return;
            }

            float minX = float.MaxValue, maxX = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            for (int i = 0; i < samples.Length; i++)
            {
                Vector3 p = samples[i].Position;
                if (p.x < minX) minX = p.x;
                if (p.x > maxX) maxX = p.x;
                if (p.z < minZ) minZ = p.z;
                if (p.z > maxZ) maxZ = p.z;
            }

            minXZ = new Vector2(minX, minZ);
            maxXZ = new Vector2(maxX, maxZ);
            center = new Vector3((minX + maxX) * 0.5f, 0f, (minZ + maxZ) * 0.5f);
            maxHalfExtent = Mathf.Max((maxX - minX) * 0.5f, (maxZ - minZ) * 0.5f);
        }

        public void SetTrackLampsBrightness(float nightOrDuskBlend)
        {
            float b = Mathf.Clamp01(nightOrDuskBlend);
            _currentLampBlend = b;
            if (_trackLampMat != null && _trackLampMat.HasProperty("_EmissionColor"))
            {
                Color em = Color.Lerp(new Color(0.55f, 0.52f, 0.45f), new Color(3.6f, 3.0f, 2.0f), b);
                _trackLampMat.SetColor("_EmissionColor", em);
            }

            bool active = b > 0.08f;
            float intensity = Mathf.Lerp(0f, 34f, b);
            for (int i = 0; i < _trackLampLights.Count; i++)
            {
                var l = _trackLampLights[i];
                if (l == null) continue;
                if (!active)
                {
                    l.enabled = false;
                }
                else
                {
                    l.intensity = intensity;
                }
            }
        }

        /// <summary>
        /// Proximity-culls streetlamp PointLights at Sunset/Night so only lamps near Player 1 / Player 2
        /// cost GPU shading — preventing frame drops across dual-monitor cameras while keeping full road lighting!
        /// </summary>
        public void UpdateNearbyTrackLamps(Vector3 p1Pos, Vector3 p2Pos, bool hasP2, float cullRadius = 155f)
        {
            bool lampsOn = _currentLampBlend > 0.08f;
            float rSqr = cullRadius * cullRadius;
            float intensity = Mathf.Lerp(0f, 34f, _currentLampBlend);

            for (int i = 0; i < _trackLampLights.Count; i++)
            {
                var l = _trackLampLights[i];
                if (l == null) continue;

                if (!lampsOn)
                {
                    if (l.enabled) l.enabled = false;
                    continue;
                }

                Vector3 lp = l.transform.position;
                Vector3 d1 = lp - p1Pos; d1.y = 0f;
                bool near = d1.sqrMagnitude <= rSqr;
                if (!near && hasP2)
                {
                    Vector3 d2 = lp - p2Pos; d2.y = 0f;
                    near = d2.sqrMagnitude <= rSqr;
                }

                if (l.enabled != near) l.enabled = near;
                if (near) l.intensity = intensity;
            }
        }

        /// <summary>
        /// Proximity-culls the 178 animated grandstand fans (SkinnedMeshRenderers) whenever both players
        /// are far from the starting straight, eliminating expensive offscreen skeletal skinning every frame!
        /// </summary>
        public void UpdateNearbyAudienceCrowds(Vector3 p1Pos, Vector3 p2Pos, bool hasP2, float cullRadius = 185f)
        {
            if (_audienceCrowdRoots.Count == 0) return;
            float rSqr = cullRadius * cullRadius;

            for (int i = 0; i < _audienceCrowdRoots.Count; i++)
            {
                GameObject crowd = _audienceCrowdRoots[i];
                if (crowd == null) continue;

                Vector3 cp = crowd.transform.position;
                Vector3 d1 = cp - p1Pos; d1.y = 0f;
                bool near = d1.sqrMagnitude <= rSqr;
                if (!near && hasP2)
                {
                    Vector3 d2 = cp - p2Pos; d2.y = 0f;
                    near = d2.sqrMagnitude <= rSqr;
                }

                if (crowd.activeSelf != near)
                {
                    crowd.SetActive(near);
                    if (near && Application.isPlaying)
                    {
                        foreach (var anim in crowd.GetComponentsInChildren<Animation>(true))
                        {
                            if (!anim.isPlaying) anim.Play();
                        }
                    }
                }
            }
        }

        private void BuildRoadAndCurbs(PhysicsMaterial roadPhysMat)
        {
            var samples = Spline.Samples;
            int n = samples.Length;
            float halfRoad = Spline.RoadWidth * 0.5f;
            float curbW = Spline.CurbWidth;

            // --- Asphalt Road Mesh ---
            var roadVerts = new Vector3[(n + 1) * 2];
            var roadUVs = new Vector2[(n + 1) * 2];
            var roadTris = new int[n * 6];

            float uvTileLen = 12f;
            for (int i = 0; i <= n; i++)
            {
                TrackSample s = samples[i % n];
                float dist = (i == n) ? Spline.TotalLength : s.Distance;
                int vIdx = i * 2;
                roadVerts[vIdx] = s.Position - s.Right * halfRoad;
                roadVerts[vIdx + 1] = s.Position + s.Right * halfRoad;
                roadUVs[vIdx] = new Vector2(0f, dist / uvTileLen);
                roadUVs[vIdx + 1] = new Vector2(1f, dist / uvTileLen);
            }

            for (int i = 0; i < n; i++)
            {
                int v = i * 2;
                int t = i * 6;
                roadTris[t] = v;
                roadTris[t + 1] = v + 2;
                roadTris[t + 2] = v + 1;

                roadTris[t + 3] = v + 1;
                roadTris[t + 4] = v + 2;
                roadTris[t + 5] = v + 3;
            }

            CreateMeshObject("RoadSurface", roadVerts, roadUVs, roadTris,
                MaterialLibrary.CreateRoadMaterial(), true, roadPhysMat);

            // --- Left & Right Road Borders ---
            // Show red-and-white GP racing curbs ONLY on Track 3 (HybridCircuit).
            // Track 1 (Mountain) & Track 2 (City) use clean natural/urban shoulder edges with NO red curbs!
            if (CurrentTheme == TrackTheme.HybridCircuit)
            {
                Material curbMat = MaterialLibrary.CreateCurbMaterial();
                BuildRibbon("LeftCurb", -(halfRoad + curbW), -halfRoad, 0.04f, 0.015f, 4.5f, curbMat, true, roadPhysMat);
                BuildRibbon("RightCurb", halfRoad, halfRoad + curbW, 0.015f, 0.04f, 4.5f, curbMat, true, roadPhysMat);
            }
            else
            {
                Material cleanEdgeMat = (CurrentTheme == TrackTheme.MetroCity)
                    ? MaterialLibrary.CreateLit(new Color(0.36f, 0.38f, 0.41f), 0.02f, 0.20f)
                    : MaterialLibrary.CreateLit(new Color(0.24f, 0.26f, 0.24f), 0.0f, 0.14f);
                BuildRibbon("LeftShoulderEdge", -(halfRoad + curbW), -halfRoad, 0.02f, 0.008f, 6.0f, cleanEdgeMat, true, roadPhysMat);
                BuildRibbon("RightShoulderEdge", halfRoad, halfRoad + curbW, 0.008f, 0.02f, 6.0f, cleanEdgeMat, true, roadPhysMat);
            }
        }

        private void BuildEmbankments()
        {
            var samples = Spline.Samples;
            int n = samples.Length;
            float innerOff = Spline.RoadWidth * 0.5f + Spline.CurbWidth;
            // Two-tier high-resolution shoulder + grassy slope skirt bridging cleanly past the terrain cutout rim (out to ~36m)!
            float midOff = innerOff + Spline.ShoulderWidth + 3.5f;
            float outerOff = innerOff + 26.0f;

            Material shoulderMat = (CurrentTheme == TrackTheme.MetroCity)
                ? MaterialLibrary.CreateLit(new Color(0.24f, 0.26f, 0.29f), 0.04f, 0.22f)
                : MaterialLibrary.CreateGravelShoulderMaterial();
            Material slopeGroundMat = (CurrentTheme == TrackTheme.MetroCity)
                ? MaterialLibrary.CreateCityGroundMaterial()
                : MaterialLibrary.CreateGrassMaterial();

            for (int side = -1; side <= 1; side += 2)
            {
                // Tier 1: Crisp narrow shoulder directly outside the curb/road edge
                var shVerts = new Vector3[(n + 1) * 2];
                var shUvs = new Vector2[(n + 1) * 2];
                var shTris = new int[n * 6];

                // Tier 2: Wide high-resolution grass/concrete skirt seamlessly covering the terrain cutout seam!
                var skVerts = new Vector3[(n + 1) * 2];
                var skUvs = new Vector2[(n + 1) * 2];
                var skTris = new int[n * 6];

                for (int i = 0; i <= n; i++)
                {
                    TrackSample s = samples[i % n];
                    float dist = (i == n) ? Spline.TotalLength : s.Distance;

                    Vector3 pInner = s.Position + s.Right * (side * innerOff) - Vector3.up * 0.02f;
                    Vector3 pMid = s.Position + s.Right * (side * midOff) - Vector3.up * 0.35f;
                    Vector3 pOuter = s.Position + s.Right * (side * outerOff);
                    // Tuck outer edge cleanly beneath the contoured hillside terrain so there is NEVER a visible gap!
                    pOuter.y = GetTerrainHeight(pOuter.x, pOuter.z, true) - 0.85f;

                    int vIdx = i * 2;
                    if (side < 0)
                    {
                        shVerts[vIdx] = pMid;
                        shVerts[vIdx + 1] = pInner;
                        skVerts[vIdx] = pOuter;
                        skVerts[vIdx + 1] = pMid;
                    }
                    else
                    {
                        shVerts[vIdx] = pInner;
                        shVerts[vIdx + 1] = pMid;
                        skVerts[vIdx] = pMid;
                        skVerts[vIdx + 1] = pOuter;
                    }
                    shUvs[vIdx] = new Vector2(0f, dist * 0.1f);
                    shUvs[vIdx + 1] = new Vector2(1f, dist * 0.1f);
                    skUvs[vIdx] = new Vector2(0f, dist / 28f);
                    skUvs[vIdx + 1] = new Vector2(1f, dist / 28f);
                }

                for (int i = 0; i < n; i++)
                {
                    int v = i * 2;
                    int t = i * 6;
                    shTris[t] = v; shTris[t + 1] = v + 2; shTris[t + 2] = v + 1;
                    shTris[t + 3] = v + 1; shTris[t + 4] = v + 2; shTris[t + 5] = v + 3;

                    skTris[t] = v; skTris[t + 1] = v + 2; skTris[t + 2] = v + 1;
                    skTris[t + 3] = v + 1; skTris[t + 4] = v + 2; skTris[t + 5] = v + 3;
                }

                var shGo = CreateMeshObject(side < 0 ? "LeftEmbankment" : "RightEmbankment",
                    shVerts, shUvs, shTris, shoulderMat, true, null);
                var shMr = shGo.GetComponent<Renderer>();
                if (shMr != null) shMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                var skGo = CreateMeshObject(side < 0 ? "LeftTerrainSkirt" : "RightTerrainSkirt",
                    skVerts, skUvs, skTris, slopeGroundMat, false, null);
                var skMr = skGo.GetComponent<Renderer>();
                if (skMr != null) skMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        private void BuildGuardrails(PhysicsMaterial wallPhysMat)
        {
            var samples = Spline.Samples;
            int n = samples.Length;
            float railOffset = Spline.RoadWidth * 0.5f + Spline.CurbWidth + 1.35f;
            float railThickness = 0.55f;
            float railHeight = 1.45f;

            Material railMat = MaterialLibrary.CreateLit(new Color(0.76f, 0.78f, 0.82f), 0.45f, 0.55f);
            Material accentStripeMat = MaterialLibrary.CreateEmissive(
                new Color(0.95f, 0.22f, 0.18f), new Color(0.35f, 0.05f, 0.04f), 0.4f);

            // Show visible GP barrier wall + red top safety line ONLY on Track 3 (HybridCircuit).
            // Track 1 (Mountain) & Track 2 (City) keep invisible physics walls so cars stay on-track cleanly!
            bool showVisibleBarrierAndRedLine = (CurrentTheme == TrackTheme.HybridCircuit);

            for (int side = -1; side <= 1; side += 2)
            {
                // Solid extruded box profile along spline (3 visible faces: inner, top, outer)
                var verts = new List<Vector3>();
                var uvs = new List<Vector2>();
                var tris = new List<int>();

                float innerR = side * railOffset;
                float outerR = side * (railOffset + railThickness);

                // Keep consistent left-to-right ordering of (a, b) where a is left-most and b is right-most
                float leftOff = Mathf.Min(innerR, outerR);
                float rightOff = Mathf.Max(innerR, outerR);

                for (int i = 0; i < n; i++)
                {
                    TrackSample s0 = samples[i];
                    TrackSample s1 = samples[(i + 1) % n];

                    Vector3 bl0 = s0.Position + s0.Right * leftOff + Vector3.down * 0.4f;
                    Vector3 br0 = s0.Position + s0.Right * rightOff + Vector3.down * 0.4f;
                    Vector3 tl0 = s0.Position + s0.Right * leftOff + Vector3.up * railHeight;
                    Vector3 tr0 = s0.Position + s0.Right * rightOff + Vector3.up * railHeight;

                    Vector3 bl1 = s1.Position + s1.Right * leftOff + Vector3.down * 0.4f;
                    Vector3 br1 = s1.Position + s1.Right * rightOff + Vector3.down * 0.4f;
                    Vector3 tl1 = s1.Position + s1.Right * leftOff + Vector3.up * railHeight;
                    Vector3 tr1 = s1.Position + s1.Right * rightOff + Vector3.up * railHeight;

                    // Top face (+Y)
                    AddQuad(verts, uvs, tris, tl0, tl1, tr1, tr0);
                    // Right face (+Right)
                    AddQuad(verts, uvs, tris, tr0, tr1, br1, br0);
                    // Left face (-Right)
                    AddQuad(verts, uvs, tris, bl0, bl1, tl1, tl0);
                }

                if (showVisibleBarrierAndRedLine)
                {
                    CreateMeshObject(side < 0 ? "LeftGuardrail" : "RightGuardrail",
                        verts.ToArray(), uvs.ToArray(), tris.ToArray(), railMat, true, wallPhysMat);

                    // Top red safety trim bar (Track 3 Hybrid GP only!)
                    BuildRibbon(side < 0 ? "LeftRailTrim" : "RightRailTrim",
                        leftOff, rightOff, railHeight + 0.03f, railHeight + 0.03f, 8f, accentStripeMat, false, null);
                }
                else
                {
                    // Invisible boundary collider so cars stay safely inside the road without red barrier lines
                    CreateColliderOnlyMeshObject(side < 0 ? "LeftTrackBoundary" : "RightTrackBoundary",
                        verts.ToArray(), tris.ToArray(), wallPhysMat);
                }
            }
        }

        private void CreateColliderOnlyMeshObject(string objName, Vector3[] verts, int[] tris, PhysicsMaterial physMat)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(transform, false);

            var mesh = new Mesh { name = objName + "_ColliderMesh" };
            if (verts.Length > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = mesh;
            if (physMat != null) mc.sharedMaterial = physMat;
        }

        private void AddQuad(List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int idx = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
            uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(0, 1));
            uvs.Add(new Vector2(1, 1)); uvs.Add(new Vector2(1, 0));

            tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
            tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
        }

        private void BuildRibbon(string objName, float leftOffset, float rightOffset,
            float leftYOffset, float rightYOffset, float uvTileLen, Material mat,
            bool addCollider, PhysicsMaterial physMat)
        {
            var samples = Spline.Samples;
            int n = samples.Length;

            var verts = new Vector3[(n + 1) * 2];
            var uvs = new Vector2[(n + 1) * 2];
            var tris = new int[n * 6];

            for (int i = 0; i <= n; i++)
            {
                TrackSample s = samples[i % n];
                float dist = (i == n) ? Spline.TotalLength : s.Distance;
                int vIdx = i * 2;
                verts[vIdx] = s.Position + s.Right * leftOffset + Vector3.up * leftYOffset;
                verts[vIdx + 1] = s.Position + s.Right * rightOffset + Vector3.up * rightYOffset;
                uvs[vIdx] = new Vector2(0f, dist / uvTileLen);
                uvs[vIdx + 1] = new Vector2(1f, dist / uvTileLen);
            }

            for (int i = 0; i < n; i++)
            {
                int v = i * 2;
                int t = i * 6;
                tris[t] = v;
                tris[t + 1] = v + 2;
                tris[t + 2] = v + 1;
                tris[t + 3] = v + 1;
                tris[t + 4] = v + 2;
                tris[t + 5] = v + 3;
            }

            CreateMeshObject(objName, verts, uvs, tris, mat, addCollider, physMat);
        }

        private GameObject CreateMeshObject(string objName, Vector3[] verts, Vector2[] uvs, int[] tris,
            Material mat, bool addCollider, PhysicsMaterial physMat)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(transform, false);

            var mesh = new Mesh { name = objName + "_Mesh" };
            if (verts.Length > 65000)
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;

            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;

            if (addCollider)
            {
                var mc = go.AddComponent<MeshCollider>();
                mc.sharedMesh = mesh;
                if (physMat != null) mc.sharedMaterial = physMat;
            }

            return go;
        }

        private void BuildStartFinishGantry()
        {
            TrackSample start = Spline.GetSampleAtDistance(0f);
            var gantryRoot = new GameObject("StartFinishGantry");
            gantryRoot.transform.SetParent(transform, false);
            gantryRoot.transform.position = start.Position;
            gantryRoot.transform.rotation = Quaternion.LookRotation(start.Forward, Vector3.up);

            float span = Spline.RoadWidth + Spline.CurbWidth * 2f + 2.4f;
            float height = 8.2f;

            Material darkSteel = MaterialLibrary.CreateLit(new Color(0.14f, 0.16f, 0.2f), 0.6f, 0.5f);
            Material checkerMat = MaterialLibrary.CreateCheckerMaterial(16, 2);

            // Checkered ground strip on road
            var strip = GameObject.CreatePrimitive(PrimitiveType.Quad);
            strip.name = "FinishLineStrip";
            strip.transform.SetParent(gantryRoot.transform, false);
            strip.transform.localPosition = new Vector3(0f, 0.035f, 0f);
            strip.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            strip.transform.localScale = new Vector3(Spline.RoadWidth, 2.8f, 1f);
            DestroyCollider(strip);
            strip.GetComponent<Renderer>().sharedMaterial = checkerMat;

            // Left & Right Pillars
            for (int side = -1; side <= 1; side += 2)
            {
                var pillar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                pillar.name = side < 0 ? "LeftPillar" : "RightPillar";
                pillar.transform.SetParent(gantryRoot.transform, false);
                pillar.transform.localPosition = new Vector3(side * (span * 0.5f), height * 0.5f, 0f);
                pillar.transform.localScale = new Vector3(1.1f, height, 1.4f);
                pillar.GetComponent<Renderer>().sharedMaterial = darkSteel;
            }

            // Overhead Banner
            var banner = GameObject.CreatePrimitive(PrimitiveType.Cube);
            banner.name = "GantryBanner";
            banner.transform.SetParent(gantryRoot.transform, false);
            banner.transform.localPosition = new Vector3(0f, height - 0.6f, 0f);
            banner.transform.localScale = new Vector3(span + 1.2f, 2.2f, 1.0f);
            banner.GetComponent<Renderer>().sharedMaterial = checkerMat;

            // Light Housing Box
            var lightBox = GameObject.CreatePrimitive(PrimitiveType.Cube);
            lightBox.name = "StartLightHousing";
            lightBox.transform.SetParent(gantryRoot.transform, false);
            lightBox.transform.localPosition = new Vector3(0f, height - 2.3f, -0.45f);
            lightBox.transform.localScale = new Vector3(6.2f, 1.3f, 0.5f);
            lightBox.GetComponent<Renderer>().sharedMaterial = darkSteel;
            DestroyCollider(lightBox);

            // 3 Race Start Lights
            _lightOffMat = MaterialLibrary.CreateLit(new Color(0.15f, 0.15f, 0.15f), 0.1f, 0.5f);
            _lightRedMat = MaterialLibrary.CreateEmissive(new Color(1f, 0.15f, 0.1f), new Color(3f, 0.2f, 0.1f), 0.8f);
            _lightGreenMat = MaterialLibrary.CreateEmissive(new Color(0.15f, 1f, 0.3f), new Color(0.2f, 3f, 0.4f), 0.8f);

            StartLightRenderers = new Renderer[3];
            for (int i = 0; i < 3; i++)
            {
                var bulb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                bulb.name = $"StartLight_{i}";
                bulb.transform.SetParent(gantryRoot.transform, false);
                bulb.transform.localPosition = new Vector3((i - 1) * 1.85f, height - 2.3f, -0.78f);
                bulb.transform.localScale = Vector3.one * 0.85f;
                DestroyCollider(bulb);
                var r = bulb.GetComponent<Renderer>();
                r.sharedMaterial = _lightOffMat;
                StartLightRenderers[i] = r;
            }
        }

        public void SetStartLights(int litRedCount, bool allGreen)
        {
            if (StartLightRenderers == null) return;
            for (int i = 0; i < StartLightRenderers.Length; i++)
            {
                if (StartLightRenderers[i] == null) continue;
                if (allGreen)
                    StartLightRenderers[i].sharedMaterial = _lightGreenMat;
                else if (i < litRedCount)
                    StartLightRenderers[i].sharedMaterial = _lightRedMat;
                else
                    StartLightRenderers[i].sharedMaterial = _lightOffMat;
            }
        }

        private void BuildBoostPads()
        {
            var parent = new GameObject("BoostPads");
            parent.transform.SetParent(transform, false);

            Material arrowMat = MaterialLibrary.CreateBoostArrowMaterial();
            Mesh arrowMesh = MaterialLibrary.ChevronArrowMesh;
            float[] normalizedPositions = { 0.05f, 0.15f, 0.25f, 0.35f, 0.45f, 0.55f, 0.65f, 0.75f, 0.85f, 0.94f };
            float[] lateralOffsets = { 0f, -2.4f, 2.4f, -2.0f, 0f, 2.5f, -2.2f, 2.0f, -2.2f, 0f };
            float[] arrowOffsetsZ = { -2.475f, -0.825f, 0.825f, 2.475f };

            for (int i = 0; i < normalizedPositions.Length; i++)
            {
                TrackSample s = Spline.GetSampleAtNormalizedT(normalizedPositions[i]);
                var pad = new GameObject($"BoostPad_{i}");
                pad.transform.SetParent(parent.transform, false);
                pad.transform.position = s.Position + s.Right * lateralOffsets[i] + s.Up * 0.07f;
                pad.transform.rotation = Quaternion.LookRotation(s.Forward, s.Up);

                // 4 razor-sharp 3D chevron arrow meshes floating directly over the asphalt (zero background box!)
                for (int a = 0; a < arrowOffsetsZ.Length; a++)
                {
                    var arrow = new GameObject($"Arrow_{a}");
                    arrow.transform.SetParent(pad.transform, false);
                    arrow.transform.localPosition = new Vector3(0f, 0f, arrowOffsetsZ[a]);
                    arrow.transform.localRotation = Quaternion.identity;
                    arrow.transform.localScale = Vector3.one;

                    var mf = arrow.AddComponent<MeshFilter>();
                    mf.sharedMesh = arrowMesh;
                    var mr = arrow.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = arrowMat;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }

                var trigger = pad.AddComponent<BoxCollider>();
                trigger.isTrigger = true;
                trigger.size = new Vector3(4.4f, 2.2f, 8.5f);
                trigger.center = new Vector3(0f, 1.0f, 0f);

                pad.AddComponent<BoostPad>();
            }
        }

        private void BuildCornerChevrons()
        {
            var parent = new GameObject("CornerChevrons");
            parent.transform.SetParent(transform, false);

            Material boardMat = MaterialLibrary.CreateEmissive(
                new Color(1f, 0.78f, 0.05f), new Color(1.1f, 0.75f, 0.02f), 0.4f);
            Material postMat = MaterialLibrary.CreateLit(new Color(0.2f, 0.22f, 0.25f), 0.5f, 0.4f);

            float outsideOffset = Spline.RoadWidth * 0.5f + Spline.CurbWidth + 2.6f;
            var chunks = new Dictionary<Vector2Int, Transform>();

            for (int i = 0; i < Spline.SampleCount; i += 5)
            {
                TrackSample s = Spline.Samples[i];
                if (Mathf.Abs(s.Curvature) < 0.0082f) continue;

                // Place chevron on the OUTSIDE of the bend
                float side = s.Curvature > 0f ? -1f : 1f;
                Vector3 pos = s.Position + s.Right * (side * outsideOffset);

                Transform chunk = GetOrCreateSpatialChunk(parent.transform, pos, chunks, 140f);
                var sign = new GameObject($"Chevron_{i}");
                sign.transform.SetParent(chunk, false);
                sign.transform.position = pos;
                sign.transform.rotation = Quaternion.LookRotation(-s.Forward, Vector3.up);

                var post = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                post.transform.SetParent(sign.transform, false);
                post.transform.localPosition = new Vector3(0f, 1.4f, 0f);
                post.transform.localScale = new Vector3(0.2f, 1.4f, 0.2f);
                var postMr = post.GetComponent<Renderer>();
                postMr.sharedMaterial = postMat;
                postMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                DestroyCollider(post);

                var panel = GameObject.CreatePrimitive(PrimitiveType.Cube);
                panel.transform.SetParent(sign.transform, false);
                panel.transform.localPosition = new Vector3(0f, 2.5f, 0f);
                panel.transform.localScale = new Vector3(2.2f, 1.15f, 0.18f);
                var panelMr = panel.GetComponent<Renderer>();
                panelMr.sharedMaterial = boardMat;
                panelMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                DestroyCollider(panel);
            }

            // Real Motorsport Landmarks: 200m / 100m / 50m Braking Distance Boards + Red/White Tire Barrier Stacks!
            BuildBrakingBoardsAndTireBarriers(parent.transform, chunks, postMat);

            SetLayerRecursively(parent, ResolveSceneryLayer("SceneryNear", DefaultNearLayer));
            CombineSpatialChunksAtRuntime(chunks);
        }

        private void BuildBrakingBoardsAndTireBarriers(Transform parent, Dictionary<Vector2Int, Transform> chunks, Material postMat)
        {
            Material whiteBoardMat = MaterialLibrary.CreateLit(new Color(0.95f, 0.96f, 0.98f), 0.05f, 0.35f);
            Material stripeRedMat = MaterialLibrary.CreateLit(new Color(0.86f, 0.10f, 0.12f), 0.08f, 0.32f);
            Material tireDarkMat = MaterialLibrary.CreateLit(new Color(0.08f, 0.085f, 0.095f), 0.04f, 0.22f);
            Material tireWhiteMat = MaterialLibrary.CreateLit(new Color(0.92f, 0.93f, 0.94f), 0.04f, 0.28f);

            float boardOffset = Spline.RoadWidth * 0.5f + Spline.CurbWidth + 2.35f;
            float tireOffset = Spline.RoadWidth * 0.5f + Spline.CurbWidth + 1.55f;
            float stepDist = Spline.TotalLength / Spline.SampleCount;

            int cooldownSamples = 0;
            for (int i = 0; i < Spline.SampleCount; i++)
            {
                if (cooldownSamples > 0)
                {
                    cooldownSamples--;
                    continue;
                }

                // Detect significant braking corner entry (curvature peak ahead)
                float curv = Spline.Samples[i].Curvature;
                if (Mathf.Abs(curv) < 0.0115f) continue;

                // Keep start/finish straight clean
                float entryDist = Spline.Samples[i].Distance;
                if (entryDist < 220f || entryDist > Spline.TotalLength - 120f) continue;

                float outsideSide = curv > 0f ? -1f : 1f;

                // Place 150m (3 red bars), 100m (2 red bars), and 50m (1 red bar) FIA-style braking boards on approach!
                float[] markerDists = { 150f, 100f, 50f };
                int[] barCounts = { 3, 2, 1 };
                for (int m = 0; m < markerDists.Length; m++)
                {
                    TrackSample ms = Spline.GetSampleAtDistance(entryDist - markerDists[m]);
                    Vector3 bPos = ms.Position + ms.Right * (outsideSide * boardOffset);
                    Transform chunk = GetOrCreateSpatialChunk(parent, bPos, chunks, 140f);

                    var boardRoot = new GameObject($"BrakeBoard_{i}_{barCounts[m]}");
                    boardRoot.transform.SetParent(chunk, false);
                    boardRoot.transform.position = bPos;
                    boardRoot.transform.rotation = Quaternion.LookRotation(-ms.Forward, Vector3.up);

                    // Metal support legs
                    for (int leg = -1; leg <= 1; leg += 2)
                    {
                        var post = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                        post.transform.SetParent(boardRoot.transform, false);
                        post.transform.localPosition = new Vector3(leg * 0.55f, 0.72f, 0f);
                        post.transform.localScale = new Vector3(0.08f, 0.72f, 0.08f);
                        var pmr = post.GetComponent<Renderer>();
                        pmr.sharedMaterial = postMat;
                        pmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        DestroyCollider(post);
                    }

                    // Crisp white reflective board
                    var face = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    face.transform.SetParent(boardRoot.transform, false);
                    face.transform.localPosition = new Vector3(0f, 1.48f, 0f);
                    face.transform.localScale = new Vector3(1.45f, 0.92f, 0.08f);
                    var fmr = face.GetComponent<Renderer>();
                    fmr.sharedMaterial = whiteBoardMat;
                    fmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    DestroyCollider(face);

                    // 3 / 2 / 1 bold diagonal-style crimson FIA braking indicator bars facing approaching driver (+Z local)
                    int bars = barCounts[m];
                    float startY = 1.48f + (bars - 1) * 0.12f;
                    for (int b = 0; b < bars; b++)
                    {
                        var stripe = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        stripe.transform.SetParent(boardRoot.transform, false);
                        stripe.transform.localPosition = new Vector3(0f, startY - b * 0.24f, 0.05f);
                        stripe.transform.localScale = new Vector3(1.18f, 0.13f, 0.02f);
                        var smr = stripe.GetComponent<Renderer>();
                        smr.sharedMaterial = stripeRedMat;
                        smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        DestroyCollider(stripe);
                    }
                }

                // Place alternating Red / White / Black FIA Tire Barrier Stacks along the outer apex guardrail
                for (int t = -2; t <= 4; t += 2)
                {
                    TrackSample ts = Spline.GetSampleAtDistance(entryDist + t * stepDist * 2.2f);
                    Vector3 tPos = ts.Position + ts.Right * (outsideSide * tireOffset);
                    Transform tChunk = GetOrCreateSpatialChunk(parent, tPos, chunks, 140f);

                    Material stackMat = ((t + 4) % 4 == 0) ? stripeRedMat : (Mathf.Abs(t) == 2 ? tireWhiteMat : tireDarkMat);
                    var stack = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    stack.name = $"TireStack_{i}_{t}";
                    stack.transform.SetParent(tChunk, false);
                    stack.transform.position = tPos + Vector3.up * 0.58f;
                    stack.transform.localScale = new Vector3(1.18f, 0.58f, 1.18f);
                    var tmr = stack.GetComponent<Renderer>();
                    tmr.sharedMaterial = stackMat;
                    tmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    DestroyCollider(stack);
                }

                // Skip next ~38 samples (~160m) before searching for the next major corner braking zone
                cooldownSamples = 38;
            }
        }

        private void BuildScenery()
        {
            _occupiedFootprints.Clear();

            var sceneryRoot = new GameObject("Scenery");
            sceneryRoot.transform.SetParent(transform, false);

            // Reserve drive-through bridge span FIRST on alpine tracks so no streetlamps, trees, or rocks clip into the bridge!
            if (CurrentTheme == TrackTheme.MountainValley || CurrentTheme == TrackTheme.HybridCircuit)
            {
                BuildTrackBridge(sceneryRoot.transform);
            }

            BuildTracksideLights(sceneryRoot.transform);
            bool builtRealisticAudience = BuildTracksideAudience(sceneryRoot.transform);
            if (!builtRealisticAudience)
            {
                BuildGrandstands(sceneryRoot.transform);
            }
            BuildRaceStarterGirl(sceneryRoot.transform);

            if (CurrentTheme == TrackTheme.MountainValley)
            {
                // TRACK 1: Castle & peaks -> cliffs & rocks -> trees -> roadside grass/signs!
                BuildHilltopCastle(sceneryRoot.transform);
                BuildNearTrackMountains(sceneryRoot.transform);
                BuildHorizonMountains(sceneryRoot.transform);
                BuildMountainRocksAndCliffs(sceneryRoot.transform);
                BuildTrees(sceneryRoot.transform);
                BuildRoadsideFoliageAndFlowers(sceneryRoot.transform);
                BuildRoadSignProps(sceneryRoot.transform);
            }
            else if (CurrentTheme == TrackTheme.MetroCity)
            {
                // TRACK 2: Place clean non-overlapping roadside skyscrapers FIRST -> outer downtown skyline -> road signs!
                BuildRoadsideCityBuildings(sceneryRoot.transform);
                BuildBackgroundCitySkyline(sceneryRoot.transform);
                BuildRoadSignProps(sceneryRoot.transform);
            }
            else
            {
                // TRACK 3 (Hybrid GP): Geographic two-zone layout (City North/Start vs Alpine South/East)
                // Place buildings FIRST -> alpine cliffs/rocks/mountains -> horizon -> trees & foliage LAST!
                BuildRoadsideCityBuildings(sceneryRoot.transform);
                BuildBackgroundCitySkyline(sceneryRoot.transform);
                BuildNearTrackMountains(sceneryRoot.transform);
                BuildHorizonMountains(sceneryRoot.transform);
                BuildMountainRocksAndCliffs(sceneryRoot.transform);
                BuildTrees(sceneryRoot.transform);
                BuildRoadsideFoliageAndFlowers(sceneryRoot.transform);
                BuildRoadSignProps(sceneryRoot.transform);
            }
        }

        private void BuildGrandstands(Transform parent)
        {
            Material concreteMat = MaterialLibrary.CreateLit(new Color(0.68f, 0.70f, 0.74f), 0.05f, 0.25f);
            Material roofMat = MaterialLibrary.CreateLit(new Color(0.88f, 0.18f, 0.2f), 0.2f, 0.45f);
            Material seatMat = MaterialLibrary.CreateLit(new Color(0.16f, 0.32f, 0.65f), 0.1f, 0.35f);

            TrackSample start = Spline.GetSampleAtDistance(0f);
            float distFromCenter = Spline.RoadWidth * 0.5f + 24.5f;

            for (int idx = 0; idx < 2; idx++)
            {
                float zOff = (idx == 0) ? -14f : 34f;
                var stand = new GameObject($"Grandstand_{idx}");
                stand.transform.SetParent(parent, false);
                stand.transform.position = start.Position - start.Right * distFromCenter + start.Forward * zOff;
                stand.transform.rotation = Quaternion.LookRotation(start.Right, Vector3.up);
                RegisterFootprint(stand.transform.position, 24f, SceneryKind.Grandstand);

                // Tiered bleachers
                for (int tier = 0; tier < 4; tier++)
                {
                    var row = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    row.transform.SetParent(stand.transform, false);
                    row.transform.localPosition = new Vector3(0f, 1.0f + tier * 1.15f, -tier * 1.6f);
                    row.transform.localScale = new Vector3(36f, 1.1f, 1.8f);
                    row.GetComponent<Renderer>().sharedMaterial = (tier % 2 == 0) ? seatMat : concreteMat;
                }

                // Canopy roof
                var roof = GameObject.CreatePrimitive(PrimitiveType.Cube);
                roof.transform.SetParent(stand.transform, false);
                roof.transform.localPosition = new Vector3(0f, 8.2f, -2.5f);
                roof.transform.localRotation = Quaternion.Euler(8f, 0f, 0f);
                roof.transform.localScale = new Vector3(38f, 0.45f, 8.5f);
                roof.GetComponent<Renderer>().sharedMaterial = roofMat;
                DestroyCollider(roof);
            }
        }

        private void BuildTracksideLights(Transform parent)
        {
            var lampsRoot = new GameObject("TrackLamps");
            lampsRoot.transform.SetParent(parent, false);

            Material poleMat = MaterialLibrary.CreateLit(new Color(0.32f, 0.35f, 0.40f), 0.6f, 0.5f);
            _trackLampMat = MaterialLibrary.CreateEmissive(Color.white, new Color(1.8f, 1.7f, 1.4f), 0.9f);
            float offset = Spline.RoadWidth * 0.5f + Spline.CurbWidth + 3.2f;
            var chunks = new Dictionary<Vector2Int, Transform>();

            for (int i = 0; i < Spline.SampleCount; i += 20)
            {
                TrackSample s = Spline.Samples[i];
                float side = ((i / 20) % 2 == 0) ? 1f : -1f;
                Vector3 polePos = s.Position + s.Right * (side * offset);
                if (OverlapsAnyFootprint(polePos, 4.5f)) continue;
                Transform chunk = GetOrCreateSpatialChunk(lampsRoot.transform, polePos, chunks, 140f);

                var pole = new GameObject($"TrackLamp_{i}");
                pole.transform.SetParent(chunk, false);
                pole.transform.position = polePos;
                pole.transform.rotation = Quaternion.LookRotation(-s.Right * side, Vector3.up);

                var shaft = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                shaft.transform.SetParent(pole.transform, false);
                shaft.transform.localPosition = new Vector3(0f, 5f, 0f);
                shaft.transform.localScale = new Vector3(0.24f, 5f, 0.24f);
                var shaftMr = shaft.GetComponent<Renderer>();
                shaftMr.sharedMaterial = poleMat;
                shaftMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                DestroyCollider(shaft);

                var arm = GameObject.CreatePrimitive(PrimitiveType.Cube);
                arm.transform.SetParent(pole.transform, false);
                arm.transform.localPosition = new Vector3(0f, 9.8f, 1.4f);
                arm.transform.localScale = new Vector3(0.25f, 0.25f, 3.0f);
                var armMr = arm.GetComponent<Renderer>();
                armMr.sharedMaterial = poleMat;
                armMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                DestroyCollider(arm);

                var bulb = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bulb.transform.SetParent(pole.transform, false);
                bulb.transform.localPosition = new Vector3(0f, 9.6f, 2.7f);
                bulb.transform.localScale = new Vector3(0.9f, 0.2f, 0.6f);
                var bulbMr = bulb.GetComponent<Renderer>();
                bulbMr.sharedMaterial = _trackLampMat;
                bulbMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                DestroyCollider(bulb);

                // Warm streetlamp light cone for automatic Sunset & Night illumination along road
                var lampGo = new GameObject("StreetLampPointLight");
                lampGo.transform.SetParent(pole.transform, false);
                lampGo.transform.localPosition = new Vector3(0f, 8.6f, 2.7f);
                var ptLight = lampGo.AddComponent<Light>();
                ptLight.type = LightType.Point;
                ptLight.color = new Color(1.0f, 0.86f, 0.64f);
                ptLight.range = 42f;
                ptLight.intensity = 0f;
                ptLight.enabled = false;
                ptLight.shadows = LightShadows.None;
                _trackLampLights.Add(ptLight);
            }

            SetLayerRecursively(lampsRoot, ResolveSceneryLayer("SceneryNear", DefaultNearLayer));
            CombineSpatialChunksAtRuntime(chunks);
        }

        private void BuildTrees(Transform parent)
        {
            var treesRoot = new GameObject("Trees").transform;
            treesRoot.SetParent(parent, false);

            int targetCount = 115;
            float minHeight = 9.0f;
            float maxHeight = 15.5f;
            GameObject treePrefab = LoadTreePrefab(ref targetCount, ref minHeight, ref maxHeight);

            if (treePrefab != null)
            {
                BuildRealisticTrees(treesRoot, treePrefab, targetCount, minHeight, maxHeight);
                return;
            }

            // Fallback procedural trees if no custom model is present
            Material trunkMat = MaterialLibrary.CreateLit(new Color(0.36f, 0.22f, 0.12f), 0f, 0.15f);
            Material foliageA = MaterialLibrary.CreateLit(new Color(0.12f, 0.38f, 0.16f), 0f, 0.18f);
            Material foliageB = MaterialLibrary.CreateLit(new Color(0.18f, 0.48f, 0.19f), 0f, 0.2f);

            var rng = new System.Random(777);
            int placed = 0;
            int attempts = 0;

            while (placed < 110 && attempts < 700)
            {
                attempts++;
                float x = Mathf.Lerp(-120f, 340f, (float)rng.NextDouble());
                float z = Mathf.Lerp(-270f, 310f, (float)rng.NextDouble());
                Vector3 candidate = new Vector3(x, 0f, z);

                // Keep clear of track + grandstands
                if (IsNearTrack(candidate, 24f)) continue;
                if (x > -42f && x < -10f && z > -40f && z < 65f) continue;

                float scale = 0.85f + (float)rng.NextDouble() * 0.9f;
                var tree = new GameObject($"Tree_{placed}");
                tree.transform.SetParent(treesRoot, false);
                tree.transform.position = candidate;
                tree.transform.localScale = Vector3.one * scale;

                var trunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                trunk.transform.SetParent(tree.transform, false);
                trunk.transform.localPosition = new Vector3(0f, 2.1f, 0f);
                trunk.transform.localScale = new Vector3(0.65f, 2.1f, 0.65f);
                trunk.GetComponent<Renderer>().sharedMaterial = trunkMat;
                DestroyCollider(trunk);

                var mat = (placed % 2 == 0) ? foliageA : foliageB;
                for (int layer = 0; layer < 2; layer++)
                {
                    var crown = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    crown.transform.SetParent(tree.transform, false);
                    crown.transform.localPosition = new Vector3(0f, 4.8f + layer * 2.1f, 0f);
                    float r = (layer == 0) ? 3.5f : 2.5f;
                    crown.transform.localScale = new Vector3(r, r * 1.15f, r);
                    crown.GetComponent<Renderer>().sharedMaterial = mat;
                    DestroyCollider(crown);
                }

                placed++;
            }
        }

        private GameObject LoadTreePrefab(ref int targetCount, ref float minHeight, ref float maxHeight)
        {
            var cfg = _activeSceneryConfig;
            if (cfg != null && cfg.TreeModelPrefab != null)
            {
                targetCount = Mathf.Max(1, cfg.TreeCount);
                minHeight = Mathf.Max(2f, cfg.MinTreeHeight);
                maxHeight = Mathf.Max(minHeight, cfg.MaxTreeHeight);
                return cfg.TreeModelPrefab;
            }

#if UNITY_EDITOR
            var fallback = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Trees/Tree.fbx");
            if (fallback != null) return fallback;
#endif
            return null;
        }

        private GameObject LoadConiferTreePrefab()
        {
            var cfg = _activeSceneryConfig;
            if (cfg != null && cfg.ConiferTreePrefab != null)
                return cfg.ConiferTreePrefab;

#if UNITY_EDITOR
            return UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Trees/conifer_tree_high-poly.glb");
#else
            return null;
#endif
        }

        private void BuildRealisticTrees(Transform treesRoot, GameObject treePrefab, int targetCount, float minHeight, float maxHeight)
        {
            EnableInstancingOnPrefab(treePrefab);
            Bounds rawBounds = MeasurePrefabBounds(treePrefab);
            float rawHeight = Mathf.Max(0.1f, rawBounds.size.y);
            float rawMinY = rawBounds.min.y;
            float rawHorizR = 0.5f * Mathf.Sqrt(rawBounds.size.x * rawBounds.size.x + rawBounds.size.z * rawBounds.size.z);

            // Mix newly provided realistic alpine conifer trees cleanly alongside existing pines (original colors preserved!)
            GameObject coniferPrefab = LoadConiferTreePrefab();
            float confRawHeight = rawHeight, confRawMinY = rawMinY, confRawHorizR = rawHorizR;
            if (coniferPrefab != null)
            {
                EnableInstancingOnPrefab(coniferPrefab);
                Bounds cb = MeasurePrefabBounds(coniferPrefab);
                confRawHeight = Mathf.Max(0.1f, cb.size.y);
                confRawMinY = cb.min.y;
                confRawHorizR = 0.5f * Mathf.Sqrt(cb.size.x * cb.size.x + cb.size.z * cb.size.z);
            }

            int treeLayer = ResolveSceneryLayer("SceneryTrees", DefaultTreeLayer);
            bool isHybrid = (CurrentTheme == TrackTheme.HybridCircuit);

            var rng = new System.Random(777);
            var chunks = new Dictionary<Vector2Int, Transform>();
            int placed = 0;

            // 1. Clean pine + conifer tree avenue lining BOTH sides of the alpine road (strictly non-overlapping!)
            float railOuter = Spline.RoadWidth * 0.5f + Spline.CurbWidth + 2.4f;
            float stepMeters = isHybrid ? 30f : 27f;
            for (float d = 0f; d < Spline.TotalLength; d += stepMeters)
            {
                TrackSample s = Spline.GetSampleAtDistance(d);
                // On Hybrid GP, keep trees in the Alpine Pass sector (do NOT stack trees inside City skyscrapers!)
                if (isHybrid && IsHybridCitySector(s.NormalizedT)) continue;

                for (int side = -1; side <= 1; side += 2)
                {
                    float offset = railOuter + 6.0f + (float)rng.NextDouble() * 8.5f;
                    Vector3 candidate = s.Position + s.Right * (side * offset);
                    candidate.y = 0f;

                    bool useConifer = coniferPrefab != null && (placed % 2 == 1);
                    GameObject chosenPrefab = useConifer ? coniferPrefab : treePrefab;
                    float rH = useConifer ? confRawHeight : rawHeight;
                    float rMinY = useConifer ? confRawMinY : rawMinY;
                    float rHoriz = useConifer ? confRawHorizR : rawHorizR;

                    float desiredHeight = Mathf.Lerp(minHeight, maxHeight, (float)rng.NextDouble());
                    float uniformScale = desiredHeight / rH;
                    float treeRadius = Mathf.Clamp(rHoriz * uniformScale * 0.85f, 4.2f, 8.5f);

                    if (IsInStartingGrandstandZone(candidate)) continue;
                    if (IsNearTrack(candidate, railOuter + treeRadius * 0.65f + 1.8f)) continue;
                    if (OverlapsAnyFootprint(candidate, treeRadius, extraPadding: 3.0f)) continue;

                    // Cast shadows only on alternating close roadside trees to slash shadow-pass draw calls
                    bool castShadows = (placed & 1) == 0;
                    Transform chunk = GetOrCreateSpatialChunk(treesRoot, candidate, chunks, 140f);
                    float groundY = GetTerrainHeight(candidate.x, candidate.z);
                    SpawnSingleTree(chunk, chosenPrefab, candidate, groundY, desiredHeight, rH, rMinY, rng, placed++, castShadows, treeLayer, preserveOriginalColor: useConifer);
                    RegisterFootprint(candidate, treeRadius, SceneryKind.Tree);
                }
            }

            // 2. Natural scattered meadow trees ONLY within driving sightline (28m..108m of road) — zero unseen back-of-map waste!
            ComputeTrackXZBounds(out _, out _, out Vector2 minXZ, out Vector2 maxXZ);
            int scatterTarget = isHybrid ? 60 : Mathf.Clamp(targetCount, 85, 110);
            int scattered = 0;
            int attempts = 0;
            int maxAttempts = scatterTarget * 22;

            while (scattered < scatterTarget && attempts < maxAttempts)
            {
                attempts++;
                float x = Mathf.Lerp(minXZ.x - 110f, maxXZ.x + 110f, (float)rng.NextDouble());
                float z = Mathf.Lerp(minXZ.y - 110f, maxXZ.y + 110f, (float)rng.NextDouble());
                Vector3 candidate = new Vector3(x, 0f, z);

                bool useConifer = coniferPrefab != null && (scattered % 2 == 0);
                GameObject chosenPrefab = useConifer ? coniferPrefab : treePrefab;
                float rH = useConifer ? confRawHeight : rawHeight;
                float rMinY = useConifer ? confRawMinY : rawMinY;
                float rHoriz = useConifer ? confRawHorizR : rawHorizR;

                float desiredHeight = Mathf.Lerp(minHeight * 0.95f, maxHeight * 1.12f, (float)rng.NextDouble());
                float uniformScale = desiredHeight / rH;
                float treeRadius = Mathf.Clamp(rHoriz * uniformScale * 0.85f, 5.0f, 9.5f);

                // Must be visible from the road (<= 108m away) and safely off the shoulder (>= 28m away)!
                if (IsNearTrack(candidate, 28f)) continue;
                if (!IsNearTrack(candidate, 108f)) continue;
                if (IsInStartingGrandstandZone(candidate)) continue;
                if (OverlapsAnyFootprint(candidate, treeRadius, extraPadding: 6.5f)) continue;

                // Distant scattered trees never cast directional shadows (huge GPU win on dual monitors!)
                Transform chunk = GetOrCreateSpatialChunk(treesRoot, candidate, chunks, 140f);
                float groundY = GetTerrainHeight(candidate.x, candidate.z);
                SpawnSingleTree(chunk, chosenPrefab, candidate, groundY, desiredHeight, rH, rMinY, rng, placed++, false, treeLayer, preserveOriginalColor: useConifer);
                RegisterFootprint(candidate, treeRadius, SceneryKind.Tree);
                scattered++;
            }
        }

        private bool IsInStartingGrandstandZone(Vector3 worldPos)
        {
            // Keep starting-grid F1 grandstands (computed dynamically around Spline start line) clear of trees/buildings/mountains
            TrackSample start = Spline.GetSampleAtDistance(0f);
            Vector3 rel = worldPos - start.Position;
            float fwdDist = Vector3.Dot(rel, start.Forward);
            float rightDist = Mathf.Abs(Vector3.Dot(rel, start.Right));
            return rightDist < 54f && fwdDist > -54f && fwdDist < 42f;
        }

        private static void SpawnSingleTree(
            Transform treesRoot, GameObject treePrefab, Vector3 pos, float groundY,
            float desiredHeight, float rawHeight, float rawMinY, System.Random rng, int index,
            bool castShadows, int treeLayer, bool preserveOriginalColor = false)
        {
            float uniformScale = desiredHeight / rawHeight;

            // Wrap prefab inside a clean pivot so glTFast's native Sketchfab_model -90 deg X rotation & scale stay 100% intact!
            var pivot = new GameObject($"Tree_{index}");
            pivot.transform.SetParent(treesRoot, false);

            var tree = Instantiate(treePrefab, pivot.transform, false);
            tree.transform.localPosition = new Vector3(0f, -rawMinY, 0f);

            foreach (var col in tree.GetComponentsInChildren<Collider>(true))
            {
                if (Application.isPlaying) Destroy(col); else DestroyImmediate(col);
            }
            foreach (var anim in tree.GetComponentsInChildren<Animator>(true))
            {
                if (Application.isPlaying) Destroy(anim); else DestroyImmediate(anim);
            }

            // Keep 100% original provided colors on newly added conifers; subtle tint only on legacy Tree.fbx
            MaterialPropertyBlock mpb = null;
            if (!preserveOriginalColor)
            {
                mpb = new MaterialPropertyBlock();
                float shade = Mathf.Lerp(0.76f, 1.14f, (float)rng.NextDouble());
                float warmth = ((float)rng.NextDouble() - 0.5f) * 0.14f;
                Color leafTint = new Color(
                    Mathf.Clamp01(shade + warmth * 0.8f),
                    Mathf.Clamp01(shade + 0.04f - Mathf.Abs(warmth) * 0.25f),
                    Mathf.Clamp01(shade * 0.88f - warmth * 0.5f),
                    1f);
                mpb.SetColor("_BaseColor", leafTint);
                mpb.SetColor("_Color", leafTint);
            }

            foreach (var r in tree.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = castShadows
                    ? UnityEngine.Rendering.ShadowCastingMode.On
                    : UnityEngine.Rendering.ShadowCastingMode.Off;
                // Keep alpha-blended conifer foliage free of dark self-shadow artifacts so original emerald pine green stays crisp!
                r.receiveShadows = preserveOriginalColor ? false : castShadows;
                if (mpb != null)
                {
                    var sm = r.sharedMaterial;
                    if (sm != null && (sm.name.ToLowerInvariant().Contains("leav") || sm.name.ToLowerInvariant().Contains("foliage")))
                    {
                        r.SetPropertyBlock(mpb);
                    }
                }
            }
            SetLayerRecursively(pivot, treeLayer);

            float yaw = (float)rng.NextDouble() * 360f;
            float tiltX = ((float)rng.NextDouble() - 0.5f) * 4f;
            float tiltZ = ((float)rng.NextDouble() - 0.5f) * 4f;
            float widthJitter = Mathf.Lerp(0.90f, 1.12f, (float)rng.NextDouble());

            float yPos = groundY - 0.45f;
            pivot.transform.position = new Vector3(pos.x, yPos, pos.z);
            pivot.transform.rotation = Quaternion.Euler(tiltX, yaw, tiltZ);
            pivot.transform.localScale = new Vector3(uniformScale * widthJitter, uniformScale, uniformScale * widthJitter);
        }

        // ==================== DRIVE-THROUGH TRACK BRIDGE & NEW MOUNTAIN SCENERY ====================

        /// <summary>
        /// Places the provided Jaaninoja Arch Bridge directly ON the straightest alpine valley section so
        /// all racing cars drive cleanly THROUGH the bridge arch (inner truss gap = 23.5m > 21.2m road+curbs,
        /// overhead arch = +8.6m clearance, deck flush beneath smooth road collider, original colors untouched!).
        /// </summary>
        private void BuildTrackBridge(Transform parent)
        {
            var cfg = _activeSceneryConfig;
            GameObject bridgePrefab = cfg != null ? cfg.TrackBridgePrefab : null;
#if UNITY_EDITOR
            if (bridgePrefab == null)
                bridgePrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Bridge/jaaninoja_bridge_in_turku_kurala_finland.glb");
#endif
            if (bridgePrefab == null) return;
            EnableInstancingOnPrefab(bridgePrefab);

            bool isHybrid = (CurrentTheme == TrackTheme.HybridCircuit);
            int n = Spline.SampleCount;
            int bestIdx = -1;
            float bestScore = float.MaxValue;

            // Search for the straightest & most evenly graded ~72m span away from the start/finish grandstands
            for (int i = 0; i < n; i++)
            {
                float t = Spline.Samples[i].NormalizedT;
                if (t < 0.14f || t > 0.86f) continue;
                if (isHybrid && IsHybridCitySector(t)) continue;

                float curvSum = 0f;
                float pitchVar = 0f;
                float midSlope = Spline.Samples[i].Forward.y;
                for (int k = -9; k <= 9; k++)
                {
                    var s = Spline.Samples[(i + k + n) % n];
                    curvSum += Mathf.Abs(s.Curvature);
                    pitchVar += Mathf.Abs(s.Forward.y - midSlope);
                }

                // Prefer moderate/flat grade so bridge ends align seamlessly with the road deck
                float score = curvSum * 120f + pitchVar * 16f + Mathf.Abs(midSlope) * 6f;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestIdx = i;
                }
            }

            if (bestIdx < 0) return;

            float centerDist = Spline.Samples[bestIdx].Distance;
            TrackSample centerS = Spline.GetSampleAtDistance(centerDist);
            TrackSample entryS = Spline.GetSampleAtDistance(centerDist - 36f);
            TrackSample exitS = Spline.GetSampleAtDistance(centerDist + 36f);

            Vector3 bridgeFwd = (exitS.Position - entryS.Position).normalized;
            Vector3 bridgeRight = Vector3.Cross(Vector3.up, bridgeFwd).normalized;
            Vector3 bridgeUp = Vector3.Cross(bridgeFwd, bridgeRight).normalized;

            // Measured Jaaninoja Bridge GLB geometry (604k verts WITH Sketchfab_model -90 deg X rotation preserved!):
            // - Natural structure aspect ratio: width 2.45m (inner clear 1.20m), arch height 1.59m above deck, length 6.97m
            // - Deck = local Y 1.19..1.31m (exit tuft peak 1.516m at Z=+3..+4), Side railing peak = 1.659m, Arch beam = 2.694..2.843m
            // - Proportional scaling (19.2 x 8.8 x 10.6) keeps chunky natural A-frame trusses & sturdy railings (not squashed flat!)
            const float deckClearY = 1.52f; // Clears even the 1.516m exit tuft so asphalt road stays 100% smooth & clean!
            const float scaleX = 19.2f;     // Inner railing clearance = 23.04m (+/-11.52m outside +/-10.6m road+curbs!)
            const float scaleY = 8.8f;      // Sturdy +1.08m side timber railings & bold +10.2m overhead crossbeam!
            const float scaleZ = 10.6f;     // ~74m dramatic proportional drive-through bridge span

            var bridgeContainer = new GameObject("TrackBridge");
            bridgeContainer.transform.SetParent(parent, false);

            var bridgeRoot = new GameObject("JaaninojaArchBridge");
            bridgeRoot.transform.SetParent(bridgeContainer.transform, false);
            float refRoadY = Mathf.Min(centerS.Position.y, 0.5f * (entryS.Position.y + exitS.Position.y));
            Vector3 bridgeCenter = new Vector3(centerS.Position.x, refRoadY, centerS.Position.z);
            bridgeRoot.transform.position = bridgeCenter - bridgeUp * (deckClearY * scaleY + 0.14f);
            bridgeRoot.transform.rotation = Quaternion.LookRotation(bridgeFwd, bridgeUp);
            bridgeRoot.transform.localScale = new Vector3(scaleX, scaleY, scaleZ);

            // CRITICAL: DO NOT reset inst.transform.localRotation or localScale — keep Sketchfab_model's -90 deg X upright transform!
            var inst = Instantiate(bridgePrefab, bridgeRoot.transform, false);
            inst.transform.localPosition = Vector3.zero;

            // Strip any mesh colliders from bridge visuals (cars glide smoothly on RoadSurface collider!)
            // Keep 100% original provided bridge materials & colors untouched!
            foreach (var col in inst.GetComponentsInChildren<Collider>(true))
            {
                if (Application.isPlaying) Destroy(col); else DestroyImmediate(col);
            }
            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                r.receiveShadows = true;
            }

            // Build a glistening alpine river channel passing cleanly beneath both outer sides of the bridge (never on asphalt!)
            BuildBridgeAlpineRiver(bridgeContainer.transform, bridgeCenter, bridgeRight, bridgeFwd);

            SetLayerRecursively(bridgeContainer, ResolveSceneryLayer("SceneryBuildings", DefaultBuildingLayer));

            // Reserve bridge & river corridor so no streetlamps, trees, rocks, or cliffs ever clip into the bridge
            RegisterFootprint(centerS.Position, 34f, SceneryKind.Building);
            RegisterFootprint(entryS.Position, 26f, SceneryKind.Building);
            RegisterFootprint(exitS.Position, 26f, SceneryKind.Building);
        }

        /// <summary>
        /// Builds a smooth reflective alpine mountain stream running underneath both outer flanks of the bridge
        /// (strictly outside +/-12.8m road/curb corridor) hugging natural terrain contours with zero floating edges.
        /// </summary>
        private void BuildBridgeAlpineRiver(Transform parent, Vector3 bridgeCenter, Vector3 bridgeRight, Vector3 bridgeFwd)
        {
            Material waterMat = MaterialLibrary.CreateLit(new Color(0.11f, 0.36f, 0.50f, 1f), 0.12f, 0.94f);
            Material bankMat = MaterialLibrary.CreateLit(new Color(0.36f, 0.34f, 0.30f, 1f), 0.0f, 0.22f);

            var riverRoot = new GameObject("BridgeAlpineRiver");
            riverRoot.transform.SetParent(parent, false);

            const int segs = 10;
            const float startDist = 12.6f;
            const float maxEndDist = 86f;
            const float halfStreamW = 13.5f;

            for (int side = -1; side <= 1; side += 2)
            {
                // Clamp river length on this side so it never crosses another loop of the track!
                float endDist = startDist + 16f;
                for (float dProbe = startDist + 20f; dProbe <= maxEndDist; dProbe += 6f)
                {
                    Vector3 probe = bridgeCenter + bridgeRight * (side * dProbe);
                    if (IsNearTrack(probe, Spline.RoadWidth * 0.5f + 14f)) break;
                    endDist = dProbe;
                }

                var verts = new List<Vector3>();
                var uvs = new List<Vector2>();
                var tris = new List<int>();

                // 4 across-stream columns: outer bank (-1.35w), water left (-w), water right (+w), outer bank (+1.35w)
                float[] wOffsets = { -halfStreamW * 1.25f, -halfStreamW, halfStreamW, halfStreamW * 1.25f };
                float[] yOffsets = { -0.55f, 0.14f, 0.14f, -0.55f };

                for (int i = 0; i <= segs; i++)
                {
                    float frac = i / (float)segs;
                    float lat = Mathf.Lerp(startDist, endDist, frac);
                    float meander = Mathf.Sin(frac * Mathf.PI * 1.6f) * 6.5f * side;

                    for (int c = 0; c < 4; c++)
                    {
                        Vector3 wp = bridgeCenter
                                   + bridgeRight * (side * lat)
                                   + bridgeFwd * (wOffsets[c] + meander);
                        float ty = GetTerrainHeight(wp.x, wp.z);
                        // Feather water softly beneath road shoulder right at startDist so zero gap or asphalt overlap occurs
                        float edgeBlend = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((lat - startDist) / 4.5f));
                        float yOff = Mathf.Lerp(-0.35f, yOffsets[c], edgeBlend);
                        verts.Add(new Vector3(wp.x, ty + yOff, wp.z));
                        uvs.Add(new Vector2(c / 3f, frac * 5f));
                    }
                }

                for (int i = 0; i < segs; i++)
                {
                    int r0 = i * 4;
                    int r1 = (i + 1) * 4;
                    for (int c = 0; c < 3; c++)
                    {
                        int a = r0 + c;
                        int b = r0 + c + 1;
                        int d = r1 + c;
                        int e = r1 + c + 1;
                        if (side > 0)
                        {
                            tris.Add(a); tris.Add(b); tris.Add(d);
                            tris.Add(b); tris.Add(e); tris.Add(d);
                        }
                        else
                        {
                            tris.Add(a); tris.Add(d); tris.Add(b);
                            tris.Add(b); tris.Add(d); tris.Add(e);
                        }
                    }
                }

                var mesh = new Mesh { name = $"BridgeRiverMesh_{(side > 0 ? "R" : "L")}" };
                mesh.SetVertices(verts);
                mesh.SetUVs(0, uvs);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();

                var go = new GameObject($"RiverChannel_{(side > 0 ? "R" : "L")}");
                go.transform.SetParent(riverRoot.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = waterMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = true;

                // Subtle concrete/stone bridge abutment blocks framing each side of the road under the trusses
                var abut = GameObject.CreatePrimitive(PrimitiveType.Cube);
                abut.name = $"BridgeAbutment_{(side > 0 ? "R" : "L")}";
                abut.transform.SetParent(riverRoot.transform, false);
                Vector3 abutPos = bridgeCenter + bridgeRight * (side * 12.1f);
                abutPos.y = GetTerrainHeight(abutPos.x, abutPos.z) - 0.6f;
                abut.transform.position = abutPos;
                abut.transform.rotation = Quaternion.LookRotation(bridgeFwd, Vector3.up);
                abut.transform.localScale = new Vector3(1.8f, 2.2f, 24f);
                var amr = abut.GetComponent<Renderer>();
                amr.sharedMaterial = bankMat;
                amr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                amr.receiveShadows = true;
                DestroyCollider(abut);
            }
        }

        /// <summary>
        /// Places the provided Castle of Loarre landmark prominently RIGHT BESIDE the Mountain Valley race road
        /// (para aine) on a clear scenic roadside ridge where drivers sweep right past its stone walls & towers.
        /// Keeps 100% original stone colors untouched!
        /// </summary>
        private void BuildHilltopCastle(Transform parent)
        {
            var cfg = _activeSceneryConfig;
            GameObject castlePrefab = cfg != null ? cfg.HilltopCastlePrefab : null;
#if UNITY_EDITOR
            if (castlePrefab == null)
                castlePrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Landmarks/castle_of_loarre.glb");
#endif
            if (castlePrefab == null) return;
            EnableInstancingOnPrefab(castlePrefab);

            Bounds rawB = MeasurePrefabBounds(castlePrefab);
            float rawH = Mathf.Max(1f, rawB.size.y);
            float railOuter = Spline.RoadWidth * 0.5f + Spline.CurbWidth + 2.4f;

            // Try roadside placement at heroic scale (42m -> 36m -> 30m fallback) so the castle is GUARANTEED
            // to sit prominently right beside the Mountain Valley road with zero road/bridge/grandstand clipping!
            float[] heightTries = { 42f, 36f, 30f };
            float chosenScale = 0f;
            float chosenRadius = 0f;
            Vector3 chosenPos = Vector3.zero;
            TrackSample chosenSample = default;
            bool found = false;

            for (int hi = 0; hi < heightTries.Length && !found; hi++)
            {
                float targetH = heightTries[hi];
                float sc = targetH / rawH;
                float halfW = rawB.extents.x * sc;
                float halfD = rawB.extents.z * sc;
                float castleRadius = Mathf.Sqrt(halfW * halfW + halfD * halfD) * 0.88f;

                float bestScore = float.MinValue;
                // Scan the entire scenic track (skipping start/finish grandstands) on BOTH left and right roadsides
                for (int i = 0; i < Spline.SampleCount; i += 6)
                {
                    var s = Spline.Samples[i];
                    if (s.NormalizedT < 0.14f || s.NormalizedT > 0.84f) continue;

                    for (int side = -1; side <= 1; side += 2)
                    {
                        // Place right beside the road verge (~8m clearance from outer curb/rail to castle skirt!)
                        float latDist = railOuter + castleRadius + 8f;
                        Vector3 cand = s.Position + s.Right * (side * latDist);
                        cand.y = 0f;

                        if (IsInStartingGrandstandZone(cand)) continue;
                        if (IsNearTrack(cand, railOuter + castleRadius + 3.5f)) continue;
                        if (OverlapsAnyFootprint(cand, castleRadius, extraPadding: 10f)) continue;

                        // Prefer early-to-mid scenic elevated hillside (t ~ 0.22..0.55) so players see it clearly every lap!
                        float elev = GetTerrainHeight(cand.x, cand.z);
                        float visibilityBonus = (s.NormalizedT >= 0.18f && s.NormalizedT <= 0.58f) ? 25f : 0f;
                        // Bonus if castle sits on the outside of a sweeping bend (directly in front of driver sightline!)
                        float outsideBendBonus = (Mathf.Sign(s.Curvature) == -side && Mathf.Abs(s.Curvature) > 0.004f) ? 18f : 0f;
                        float score = elev + visibilityBonus + outsideBendBonus;

                        if (score > bestScore)
                        {
                            bestScore = score;
                            chosenPos = cand;
                            chosenSample = s;
                            chosenScale = sc;
                            chosenRadius = castleRadius;
                            found = true;
                        }
                    }
                }
            }

            if (!found) return;

            var root = new GameObject("HilltopCastle");
            root.transform.SetParent(parent, false);

            // CRITICAL: Wrap castle in a parent pivot so Sketchfab_model's -90 deg X & 0.023 native scale stay 100% intact!
            // Note: 95% of castle_of_loarre's base starts at rawB.min.y + 0.22*rawH (only a narrow corner cliff dips to rawB.min.y),
            // so anchoring at minY + 0.24*rawH plants the entire fortress base solidly into the hillside with ZERO floating edges!
            var castlePivot = new GameObject("CastleOfLoarre");
            castlePivot.transform.SetParent(root.transform, false);

            var inst = Instantiate(castlePrefab, castlePivot.transform, false);
            float solidBaseY = rawB.min.y + rawH * 0.24f;
            inst.transform.localPosition = new Vector3(-rawB.center.x, -solidBaseY, -rawB.center.z);

            foreach (var col in inst.GetComponentsInChildren<Collider>(true))
            {
                if (Application.isPlaying) Destroy(col); else DestroyImmediate(col);
            }
            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = true;
            }

            float centerGroundY = GetTerrainHeight(chosenPos.x, chosenPos.z);
            float minGroundY = GetMinTerrainHeightInFootprint(chosenPos, chosenRadius * 0.70f, chosenRadius * 0.70f);
            float yPos = Mathf.Max(minGroundY - 2.5f, centerGroundY - 8.5f);
            castlePivot.transform.position = new Vector3(chosenPos.x, yPos, chosenPos.z);
            Vector3 lookToRoad = (chosenSample.Position - chosenPos);
            lookToRoad.y = 0f;
            castlePivot.transform.rotation = Quaternion.LookRotation(lookToRoad.sqrMagnitude > 1f ? lookToRoad.normalized : Vector3.forward, Vector3.up);
            castlePivot.transform.localScale = Vector3.one * chosenScale;

            SetLayerRecursively(root, ResolveSceneryLayer("SceneryBuildings", DefaultBuildingLayer));
            // Reserve footprint BEFORE mountains, cliffs, and trees so nothing overlaps or blocks the roadside castle!
            RegisterFootprint(chosenPos, chosenRadius + 6f, SceneryKind.Building);
        }

        private List<BuildingMeshTemplate> ExtractSubMeshTemplates(
            GameObject prefab,
            System.Func<string, Bounds, bool> predicate)
        {
            var templates = new List<BuildingMeshTemplate>();
            if (prefab == null) return templates;
            EnableInstancingOnPrefab(prefab);

            var probeRoot = new GameObject("_SceneryExtractProbe");
            probeRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            probeRoot.transform.localScale = Vector3.one;
            // Preserve prefab's native root rotation & scale!
            var probeInst = Instantiate(prefab, probeRoot.transform, false);
            probeInst.transform.localPosition = Vector3.zero;

            var filters = probeInst.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                var mf = filters[i];
                var mr = mf.GetComponent<MeshRenderer>();
                if (mf.sharedMesh == null || mr == null || mr.sharedMaterials == null || mr.sharedMaterials.Length == 0)
                    continue;

                // Compute EXACT world bounds via 8-corner localToWorldMatrix (never rely on lazy Frame-0 mr.bounds!)
                Bounds wb = new Bounds(Vector3.zero, Vector3.zero);
                bool hasB = false;
                EncapsulateMeshBounds(mf.sharedMesh.bounds, mf.transform.localToWorldMatrix, ref wb, ref hasB);
                if (!hasB || wb.size.sqrMagnitude < 0.0001f) continue;

                string nodeName = mf.gameObject.name;
                if (predicate != null && !predicate(nodeName, wb)) continue;

                templates.Add(new BuildingMeshTemplate
                {
                    Mesh = mf.sharedMesh,
                    Materials = mr.sharedMaterials,
                    WorldPosition = mf.transform.position,
                    WorldRotation = mf.transform.rotation,
                    WorldScale = mf.transform.lossyScale,
                    WorldBounds = wb
                });
            }

            if (Application.isPlaying) Destroy(probeRoot);
            else DestroyImmediate(probeRoot);
            return templates;
        }

        private static GameObject SpawnTemplatePart(
            BuildingMeshTemplate tpl,
            Transform parent,
            string objName,
            Vector3 targetBasePos,
            float uniformScale,
            float yawDeg,
            bool castShadows,
            bool receiveShadows)
        {
            var pivot = new GameObject(objName);
            pivot.transform.SetParent(parent, false);
            pivot.transform.position = Vector3.zero;
            pivot.transform.rotation = Quaternion.identity;
            pivot.transform.localScale = Vector3.one;

            var meshGo = new GameObject("Mesh");
            meshGo.transform.SetParent(pivot.transform, false);
            meshGo.transform.localPosition = tpl.WorldPosition;
            meshGo.transform.localRotation = tpl.WorldRotation;
            meshGo.transform.localScale = tpl.WorldScale;

            var mf = meshGo.AddComponent<MeshFilter>();
            mf.sharedMesh = tpl.Mesh;
            var mr = meshGo.AddComponent<MeshRenderer>();
            // Preserve 100% of original imported materials & colors!
            mr.sharedMaterials = tpl.Materials;
            mr.shadowCastingMode = castShadows
                ? UnityEngine.Rendering.ShadowCastingMode.On
                : UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = receiveShadows;

            // Measure exact grounded bounds in pure pivot-local space (immune to parent chunk transforms) and center XZ + flush bottom Y = 0!
            Matrix4x4 localMat = Matrix4x4.TRS(tpl.WorldPosition, tpl.WorldRotation, tpl.WorldScale);
            Bounds exactB = new Bounds(Vector3.zero, Vector3.zero);
            bool hasB = false;
            EncapsulateMeshBounds(tpl.Mesh.bounds, localMat, ref exactB, ref hasB);
            if (hasB)
            {
                meshGo.transform.localPosition = tpl.WorldPosition - new Vector3(exactB.center.x, exactB.min.y, exactB.center.z);
            }

            pivot.transform.position = targetBasePos;
            pivot.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
            pivot.transform.localScale = Vector3.one * uniformScale;
            return pivot;
        }

        /// <summary>
        /// Places individual alpine boulders (rocks_and_stones_pack + stylized_rocks + detailrocks) and
        /// dramatic cliff faces / rock pillars (rocks_set_3) along Mountain Valley & Hybrid Alpine sectors,
        /// strictly preserving 100% of original provided rock colors!
        /// </summary>
        private void BuildMountainRocksAndCliffs(Transform parent)
        {
            var cfg = _activeSceneryConfig;
            GameObject rocksPack = cfg != null ? cfg.RocksAndStonesPackPrefab : null;
            GameObject cliffsPack = cfg != null ? cfg.RocksCliffsPackPrefab : null;
            GameObject stylizedRock = cfg != null ? cfg.StylizedRockPrefab : null;
#if UNITY_EDITOR
            if (rocksPack == null)
                rocksPack = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Rocks/rocks_and_stones_pack.glb");
            if (cliffsPack == null)
                cliffsPack = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Rocks/rocks_set_3.glb");
            if (stylizedRock == null)
                stylizedRock = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Rocks/stylized_rocks.glb");
#endif

            var boulderTemplates = new List<BuildingMeshTemplate>();
            var cliffTemplates = new List<BuildingMeshTemplate>();

            boulderTemplates.AddRange(ExtractSubMeshTemplates(rocksPack, (_, b) => b.size.y > 0.5f));
            boulderTemplates.AddRange(ExtractSubMeshTemplates(stylizedRock, (_, b) => b.size.y > 0.2f));

            if (cliffsPack != null)
            {
                // Skip flat 1500m floor_rockground_0; route detailrocks to boulders and cliffs/pillars/arch to cliffs!
                boulderTemplates.AddRange(ExtractSubMeshTemplates(cliffsPack, (nm, _) =>
                    nm.ToLowerInvariant().Contains("detailrock")));
                cliffTemplates.AddRange(ExtractSubMeshTemplates(cliffsPack, (nm, _) =>
                {
                    string ln = nm.ToLowerInvariant();
                    return !ln.Contains("floor") && (ln.Contains("cliff") || ln.Contains("pilar") || ln.Contains("arch"));
                }));
            }

            bool isHybrid = (CurrentTheme == TrackTheme.HybridCircuit);
            var rng = new System.Random(2401);
            int nearLayer = ResolveSceneryLayer("SceneryNear", DefaultNearLayer);
            int bldgLayer = ResolveSceneryLayer("SceneryBuildings", DefaultBuildingLayer);

            // 1. Towering Alpine Cliffs & Rock Pillars framing dramatic hillsides
            if (cliffTemplates.Count > 0)
            {
                var cliffsRoot = new GameObject("MountainCliffs");
                cliffsRoot.transform.SetParent(parent, false);
                var cliffChunks = new Dictionary<Vector2Int, Transform>();
                int placedCliffs = 0;
                int targetCliffs = isHybrid ? 7 : 14;
                float step = Spline.TotalLength / Mathf.Max(1, targetCliffs + 2);

                for (float d = 160f; d < Spline.TotalLength - 120f && placedCliffs < targetCliffs; d += step)
                {
                    TrackSample s = Spline.GetSampleAtDistance(d);
                    if (isHybrid && IsHybridCitySector(s.NormalizedT)) continue;

                    float side = (placedCliffs % 2 == 0) ? 1f : -1f;
                    var tpl = cliffTemplates[placedCliffs % cliffTemplates.Count];
                    float rawH = Mathf.Max(1f, tpl.WorldBounds.size.y);
                    float targetH = Mathf.Lerp(26f, 46f, (float)rng.NextDouble());
                    float sc = targetH / rawH;
                    float rawHorizR = Mathf.Max(tpl.WorldBounds.extents.x, tpl.WorldBounds.extents.z);
                    if (rawHorizR * sc > 30f)
                    {
                        sc = 30f / Mathf.Max(0.1f, rawHorizR);
                        targetH = rawH * sc;
                    }
                    float horizR = Mathf.Max(10f, rawHorizR * sc);

                    float lateralOff = Spline.RoadWidth * 0.5f + horizR + Mathf.Lerp(26f, 52f, (float)rng.NextDouble());
                    Vector3 cand = s.Position + s.Right * (side * lateralOff);
                    cand.y = 0f;

                    if (IsInStartingGrandstandZone(cand)) continue;
                    if (IsNearTrack(cand, horizR + 18f)) continue;
                    if (OverlapsAnyFootprint(cand, horizR, extraPadding: 6f)) continue;

                    float centerGy = GetTerrainHeight(cand.x, cand.z);
                    float minEdgeGy = GetMinTerrainHeightInFootprint(cand, horizR * 0.78f, horizR * 0.78f);
                    float gy = Mathf.Max(minEdgeGy - targetH * 0.14f, centerGy - targetH * 0.42f);
                    Transform chunk = GetOrCreateSpatialChunk(cliffsRoot.transform, cand, cliffChunks, 160f);
                    SpawnTemplatePart(tpl, chunk, $"Cliff_{placedCliffs}", new Vector3(cand.x, gy, cand.z),
                        sc, (float)rng.NextDouble() * 360f, castShadows: false, receiveShadows: true);
                    RegisterFootprint(cand, horizR, SceneryKind.Mountain);
                    placedCliffs++;
                }

                SetLayerRecursively(cliffsRoot, bldgLayer);
                CombineSpatialChunksAtRuntime(cliffChunks);
            }

            // 2. Natural Roadside & Hillside Boulders / Rock Outcrops
            if (boulderTemplates.Count > 0)
            {
                var rocksRoot = new GameObject("MountainRocks");
                rocksRoot.transform.SetParent(parent, false);
                var rockChunks = new Dictionary<Vector2Int, Transform>();
                int placedRocks = 0;
                float railOuter = Spline.RoadWidth * 0.5f + Spline.CurbWidth + 2.6f;
                float stepM = isHybrid ? 44f : 34f;

                for (float d = 75f; d < Spline.TotalLength - 65f; d += stepM)
                {
                    TrackSample s = Spline.GetSampleAtDistance(d);
                    if (isHybrid && IsHybridCitySector(s.NormalizedT)) continue;

                    for (int side = -1; side <= 1; side += 2)
                    {
                        if (rng.NextDouble() > 0.68) continue;

                        var tpl = boulderTemplates[rng.Next(boulderTemplates.Count)];
                        float rawH = Mathf.Max(0.2f, tpl.WorldBounds.size.y);
                        float targetH = Mathf.Lerp(2.4f, 6.8f, (float)rng.NextDouble());
                        float sc = targetH / rawH;
                        float rawRockR = Mathf.Max(tpl.WorldBounds.extents.x, tpl.WorldBounds.extents.z);
                        if (rawRockR * sc > 6.5f)
                        {
                            sc = 6.5f / Mathf.Max(0.1f, rawRockR);
                            targetH = rawH * sc;
                        }
                        float rockR = Mathf.Max(1.6f, rawRockR * sc);

                        float offset = railOuter + rockR + Mathf.Lerp(3.5f, 24f, (float)rng.NextDouble());
                        Vector3 cand = s.Position + s.Right * (side * offset);
                        cand.y = 0f;

                        if (IsInStartingGrandstandZone(cand)) continue;
                        if (IsNearTrack(cand, railOuter + rockR + 1.4f)) continue;
                        if (OverlapsAnyFootprint(cand, rockR, extraPadding: 2.2f)) continue;

                        float centerGy = GetTerrainHeight(cand.x, cand.z);
                        float minEdgeGy = GetMinTerrainHeightInFootprint(cand, rockR * 0.78f, rockR * 0.78f);
                        float gy = Mathf.Max(minEdgeGy - targetH * 0.22f, centerGy - targetH * 0.45f);
                        Transform chunk = GetOrCreateSpatialChunk(rocksRoot.transform, cand, rockChunks, 140f);
                        SpawnTemplatePart(tpl, chunk, $"Rock_{placedRocks}", new Vector3(cand.x, gy, cand.z),
                            sc, (float)rng.NextDouble() * 360f, castShadows: false, receiveShadows: true);
                        RegisterFootprint(cand, rockR, SceneryKind.Tree);
                        placedRocks++;
                    }
                }

                SetLayerRecursively(rocksRoot, nearLayer);
                CombineSpatialChunksAtRuntime(rockChunks);
            }
        }

        /// <summary>
        /// Scatters individual 3D grass clumps (all 9 variants) and alpine snowdrop wildflowers (LOD0 only,
        /// strictly skipping Texture holder preview squares & LOD1!) cleanly along off-track verges.
        /// Keeps 100% original provided colors untouched!
        /// </summary>
        private void BuildRoadsideFoliageAndFlowers(Transform parent)
        {
            var cfg = _activeSceneryConfig;
            GameObject grassPack = cfg != null ? cfg.GrassPackPrefab : null;
            GameObject snowdropPack = cfg != null ? cfg.SnowdropPackPrefab : null;
#if UNITY_EDITOR
            if (grassPack == null)
                grassPack = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Foliage/grass_pack_of_9_vars_lowpoly_game_ready.glb");
            if (snowdropPack == null)
                snowdropPack = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Foliage/snowdrop_pack_lowpoly_gameready_lod.glb");
#endif

            var grassTemplates = ExtractSubMeshTemplates(grassPack, (nm, b) =>
                !nm.ToLowerInvariant().Contains("holder") && b.size.y > 0.05f);
            var flowerTemplates = ExtractSubMeshTemplates(snowdropPack, (nm, b) =>
            {
                string ln = nm.ToLowerInvariant();
                return !ln.Contains("holder") && !ln.Contains("lod1") && ln.Contains("snowdrop") && b.size.y > 0.02f;
            });

            if (grassTemplates.Count == 0 && flowerTemplates.Count == 0) return;

            var foliageRoot = new GameObject("RoadsideFoliage");
            foliageRoot.transform.SetParent(parent, false);
            var chunks = new Dictionary<Vector2Int, Transform>();
            bool isHybrid = (CurrentTheme == TrackTheme.HybridCircuit);
            var rng = new System.Random(5151);

            float railOuter = Spline.RoadWidth * 0.5f + Spline.CurbWidth + 2.2f;
            float stepM = isHybrid ? 24f : 16f;
            int idx = 0;

            for (float d = 48f; d < Spline.TotalLength - 48f; d += stepM)
            {
                TrackSample s = Spline.GetSampleAtDistance(d);
                if (isHybrid && IsHybridCitySector(s.NormalizedT)) continue;

                for (int side = -1; side <= 1; side += 2)
                {
                    // Place 1-2 grass clumps or snowdrop clusters cleanly along the natural verge (NEVER on asphalt!)
                    int tuftCount = (CurrentTheme == TrackTheme.MountainValley) ? 2 : 1;
                    for (int k = 0; k < tuftCount; k++)
                    {
                        float offset = railOuter + 1.2f + (float)rng.NextDouble() * 11.5f;
                        float jitterF = ((float)rng.NextDouble() - 0.5f) * 8f;
                        Vector3 cand = s.Position + s.Right * (side * offset) + s.Forward * jitterF;
                        cand.y = 0f;

                        if (IsNearTrack(cand, railOuter + 0.8f)) continue;
                        if (IsInStartingGrandstandZone(cand)) continue;

                        bool placeFlower = flowerTemplates.Count > 0 && (grassTemplates.Count == 0 || rng.NextDouble() < 0.28);
                        var tpl = placeFlower
                            ? flowerTemplates[rng.Next(flowerTemplates.Count)]
                            : grassTemplates[rng.Next(grassTemplates.Count)];

                        float rawH = Mathf.Max(0.03f, tpl.WorldBounds.size.y);
                        float targetH = placeFlower
                            ? Mathf.Lerp(0.36f, 0.62f, (float)rng.NextDouble())
                            : Mathf.Lerp(0.55f, 1.12f, (float)rng.NextDouble());
                        float sc = targetH / rawH;

                        float gy = GetTerrainHeight(cand.x, cand.z) - 0.05f;
                        Transform chunk = GetOrCreateSpatialChunk(foliageRoot.transform, cand, chunks, 120f);
                        SpawnTemplatePart(tpl, chunk, $"Foliage_{idx++}", new Vector3(cand.x, gy, cand.z),
                            sc, (float)rng.NextDouble() * 360f, castShadows: false, receiveShadows: false);
                    }
                }
            }

            SetLayerRecursively(foliageRoot, ResolveSceneryLayer("SceneryNear", DefaultNearLayer));
            CombineSpatialChunksAtRuntime(chunks);
        }

        /// <summary>
        /// Extracts grouped road signs & roadside barrier grills from road_sign_boards_and_grills.glb
        /// (keeping each post paired cleanly with its own sign board!) and places them along approaches & curves.
        /// Keeps 100% original textures & colors untouched!
        /// </summary>
        private void BuildRoadSignProps(Transform parent)
        {
            var cfg = _activeSceneryConfig;
            GameObject signsPack = cfg != null ? cfg.RoadSignsPackPrefab : null;
#if UNITY_EDITOR
            if (signsPack == null)
                signsPack = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Props/road_sign_boards_and_grills.glb");
#endif
            if (signsPack == null) return;

            var allParts = ExtractSubMeshTemplates(signsPack, (_, b) => b.size.y > 0.12f);
            if (allParts.Count == 0) return;

            // Cluster parts whose horizontal XZ centers are within 0.38m so sign poles stay paired with their sign faces!
            var groups = new List<List<BuildingMeshTemplate>>();
            var groupCenters = new List<Vector2>();
            for (int i = 0; i < allParts.Count; i++)
            {
                Vector2 c = new Vector2(allParts[i].WorldBounds.center.x, allParts[i].WorldBounds.center.z);
                int match = -1;
                for (int g = 0; g < groups.Count; g++)
                {
                    if ((groupCenters[g] - c).sqrMagnitude < 0.38f * 0.38f)
                    {
                        match = g;
                        break;
                    }
                }
                if (match >= 0)
                {
                    groups[match].Add(allParts[i]);
                }
                else
                {
                    groups.Add(new List<BuildingMeshTemplate> { allParts[i] });
                    groupCenters.Add(c);
                }
            }

            var signsRoot = new GameObject("MountainSigns");
            signsRoot.transform.SetParent(parent, false);
            var chunks = new Dictionary<Vector2Int, Transform>();
            float signOffset = Spline.RoadWidth * 0.5f + Spline.CurbWidth + 1.55f;
            int placed = 0;
            int cooldown = 0;

            for (int i = 0; i < Spline.SampleCount; i += 4)
            {
                if (cooldown > 0) { cooldown--; continue; }
                TrackSample s = Spline.Samples[i];
                if (s.NormalizedT < 0.08f || s.NormalizedT > 0.92f) continue;
                if (Mathf.Abs(s.Curvature) < 0.0068f) continue;

                float side = s.Curvature > 0f ? -1f : 1f; // Outside of bend
                Vector3 pos = s.Position + s.Right * (side * signOffset);
                if (OverlapsAnyFootprint(pos, 2.5f)) continue;
                pos.y = Mathf.Min(pos.y, GetTerrainHeight(pos.x, pos.z)) - 0.08f;

                var grp = groups[placed % groups.Count];
                Bounds grpBounds = grp[0].WorldBounds;
                for (int p = 1; p < grp.Count; p++) grpBounds.Encapsulate(grp[p].WorldBounds);

                float rawH = Mathf.Max(0.25f, grpBounds.size.y);
                float targetH = (grpBounds.size.z > grpBounds.size.y * 1.15f) ? 1.45f : 2.65f; // Grill vs tall sign pole
                float sc = targetH / rawH;
                Vector3 grpAnchor = new Vector3(grpBounds.center.x, grpBounds.min.y, grpBounds.center.z);

                Transform chunk = GetOrCreateSpatialChunk(signsRoot.transform, pos, chunks, 140f);
                var signGo = new GameObject($"RoadSignProp_{placed}");
                signGo.transform.SetParent(chunk, false);
                signGo.transform.position = pos;
                signGo.transform.rotation = Quaternion.LookRotation(-s.Forward, Vector3.up);
                signGo.transform.localScale = Vector3.one * sc;

                for (int p = 0; p < grp.Count; p++)
                {
                    var part = grp[p];
                    var partGo = new GameObject($"Part_{p}");
                    partGo.transform.SetParent(signGo.transform, false);
                    partGo.transform.localPosition = part.WorldPosition - grpAnchor;
                    partGo.transform.localRotation = part.WorldRotation;
                    partGo.transform.localScale = part.WorldScale;
                    partGo.AddComponent<MeshFilter>().sharedMesh = part.Mesh;
                    var mr = partGo.AddComponent<MeshRenderer>();
                    mr.sharedMaterials = part.Materials;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = true;
                }

                placed++;
                cooldown = 10;
            }

            SetLayerRecursively(signsRoot, ResolveSceneryLayer("SceneryNear", DefaultNearLayer));
            CombineSpatialChunksAtRuntime(chunks);
        }

        private struct BuildingMeshTemplate
        {
            public Mesh Mesh;
            public Material[] Materials;
            public Vector3 WorldPosition;
            public Quaternion WorldRotation;
            public Vector3 WorldScale;
            public Bounds WorldBounds;
        }

        /// <summary>
        /// TRACK 2 (Metro City): Extracts individual New York skyscrapers from new_york_buildings.glb
        /// and lines BOTH sides right along every avenue & corner of the street circuit!
        /// </summary>
        private void BuildRoadsideCityBuildings(Transform parent)
        {
            var cfg = _activeSceneryConfig;
            GameObject nyPrefab = cfg != null ? cfg.NewYorkBuildingsPrefab : null;

#if UNITY_EDITOR
            if (nyPrefab == null)
                nyPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Background/new_york_buildings.glb");
#endif
            if (nyPrefab == null) return;
            EnableInstancingOnPrefab(nyPrefab);

            // Probe prefab preserving its native glTFast Y-up root transform to extract individual skyscraper meshes
            var probeRoot = new GameObject("_BuildingExtractProbe");
            probeRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var probeInst = Instantiate(nyPrefab, probeRoot.transform, false);
            probeInst.transform.localPosition = Vector3.zero;

            var templates = new List<BuildingMeshTemplate>();
            var filters = probeInst.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                var mf = filters[i];
                var mr = mf.GetComponent<MeshRenderer>();
                if (mf.sharedMesh == null || mr == null || mf.sharedMesh.vertexCount < 16) continue;

                Bounds wb = new Bounds();
                bool hasB = false;
                EncapsulateMeshBounds(mf.sharedMesh.bounds, mf.transform.localToWorldMatrix, ref wb, ref hasB);
                if (!hasB || wb.size.y < 0.25f) continue;

                templates.Add(new BuildingMeshTemplate
                {
                    Mesh = mf.sharedMesh,
                    Materials = mr.sharedMaterials,
                    WorldPosition = mf.transform.position,
                    WorldRotation = mf.transform.rotation,
                    WorldScale = mf.transform.lossyScale,
                    WorldBounds = wb
                });
            }

            if (Application.isPlaying) Destroy(probeRoot);
            else DestroyImmediate(probeRoot);

            if (templates.Count == 0) return;

            var streetRoot = new GameObject("RoadsideCityBuildings").transform;
            streetRoot.SetParent(parent, false);

            bool isHybrid = (CurrentTheme == TrackTheme.HybridCircuit);
            var rng = new System.Random(2027);
            var chunks = new Dictionary<Vector2Int, Transform>();
            float railOuter = Spline.RoadWidth * 0.5f + Spline.CurbWidth + 2.5f; // ~13.1m
            float stepMeters = isHybrid ? 34f : 32f;
            int placed = 0;

            for (float d = 0f; d < Spline.TotalLength; d += stepMeters)
            {
                TrackSample s = Spline.GetSampleAtDistance(d);
                // On Hybrid GP, keep roadside skyscrapers inside the City sector so the Alpine Pass stays clean!
                if (isHybrid && !IsHybridCitySector(s.NormalizedT)) continue;

                for (int side = -1; side <= 1; side += 2)
                {
                    var tpl = templates[rng.Next(templates.Count)];
                    float desiredH = Mathf.Lerp(34f, 84f, (float)rng.NextDouble());
                    float uniformScale = desiredH / Mathf.Max(0.1f, tpl.WorldBounds.size.y);

                    // Keep footprint clean (max 22m wide/deep) so skyscrapers sit neatly along the sidewalk
                    float horizMax = Mathf.Max(tpl.WorldBounds.size.x, tpl.WorldBounds.size.z) * uniformScale;
                    if (horizMax > 22f)
                    {
                        uniformScale *= (22f / horizMax);
                    }

                    float actualW = tpl.WorldBounds.size.x * uniformScale;
                    float actualD = tpl.WorldBounds.size.z * uniformScale;
                    float circumR = 0.5f * Mathf.Sqrt(actualW * actualW + actualD * actualD);
                    float sideOffset = railOuter + circumR + 3.0f + (float)rng.NextDouble() * 4.0f;

                    Vector3 pos = s.Position + s.Right * (side * sideOffset);
                    pos.y = 0f;

                    if (IsInStartingGrandstandZone(pos)) continue;
                    // Keep clear of every part of the track loop AND every previously placed building/grandstand!
                    if (IsNearTrack(pos, railOuter + circumR + 1.5f)) continue;
                    if (OverlapsAnyFootprint(pos, circumR, extraPadding: 4.5f)) continue;

                    Vector3 faceRoad = -s.Right * side;
                    int quarterTurn = rng.Next(4) * 90;
                    Quaternion rot = Quaternion.LookRotation(faceRoad, Vector3.up) * Quaternion.Euler(0f, quarterTurn, 0f);

                    Transform chunk = GetOrCreateSpatialChunk(streetRoot, pos, chunks, 140f);
                    var pivot = new GameObject($"StreetSkyscraper_{placed++}");
                    pivot.transform.SetParent(chunk, false);
                    float groundY = GetTerrainHeight(pos.x, pos.z) - 1.4f;
                    pivot.transform.SetPositionAndRotation(new Vector3(pos.x, groundY, pos.z), rot);

                    var fitWrapper = new GameObject("Fit");
                    fitWrapper.transform.SetParent(pivot.transform, false);
                    fitWrapper.transform.localScale = Vector3.one * uniformScale;
                    fitWrapper.transform.localRotation = Quaternion.identity;
                    fitWrapper.transform.localPosition = new Vector3(
                        -tpl.WorldBounds.center.x * uniformScale,
                        -tpl.WorldBounds.min.y * uniformScale,
                        -tpl.WorldBounds.center.z * uniformScale
                    );

                    var meshGo = new GameObject("Mesh");
                    meshGo.transform.SetParent(fitWrapper.transform, false);
                    meshGo.transform.localPosition = tpl.WorldPosition;
                    meshGo.transform.localRotation = tpl.WorldRotation;
                    meshGo.transform.localScale = tpl.WorldScale;

                    var mfNew = meshGo.AddComponent<MeshFilter>();
                    mfNew.sharedMesh = tpl.Mesh;
                    var mrNew = meshGo.AddComponent<MeshRenderer>();
                    mrNew.sharedMaterials = tpl.Materials;
                    mrNew.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mrNew.receiveShadows = true;

                    RegisterFootprint(pos, circumR, SceneryKind.Building);
                }
            }

            SetLayerRecursively(streetRoot.gameObject, ResolveSceneryLayer("SceneryBuildings", DefaultBuildingLayer));
            CombineSpatialChunksAtRuntime(chunks);
        }

        private bool BuildTracksideAudience(Transform parent)
        {
            var cfg = _activeSceneryConfig;
            GameObject audPrefab = cfg != null ? cfg.AudienceCrowdPrefab : null;
            float extraYaw = cfg != null ? cfg.AudienceYawOffset : 0f;

#if UNITY_EDITOR
            if (audPrefab == null)
                audPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Audience/audience_on_stage_people_whatching_concert.glb");
#endif
            if (audPrefab == null) return false;

            var audRoot = new GameObject("TracksideAudience").transform;
            audRoot.SetParent(parent, false);

            Bounds rawBounds = MeasurePrefabBounds(audPrefab);
            float rawH = Mathf.Max(0.5f, rawBounds.size.y);
            float scale = 5.2f / rawH;

            // Clean modern F1 Grandstand dimensions wrapping the 89 animated cheering fans
            float standWidth = 50f;
            float standDepth = 18.5f;
            float standHeight = 5.3f;

            TrackSample start = Spline.GetSampleAtDistance(0f);
            float railOuter = Spline.RoadWidth * 0.5f + Spline.CurbWidth + 2.4f; // ~13m outside track center
            float safeSideOffset = railOuter + standDepth * 0.5f + 2.6f;

            // Shared realistic F1 architectural stadium materials
            Material concreteDark = MaterialLibrary.CreateLit(new Color(0.18f, 0.20f, 0.24f), 0.08f, 0.22f);
            Material concreteDeck = MaterialLibrary.CreateLit(new Color(0.46f, 0.49f, 0.54f), 0.05f, 0.26f);
            Material seatNavy = MaterialLibrary.CreateLit(new Color(0.11f, 0.22f, 0.48f), 0.10f, 0.42f);
            Material seatRed = MaterialLibrary.CreateLit(new Color(0.76f, 0.12f, 0.16f), 0.12f, 0.46f);
            Material steelMat = MaterialLibrary.CreateLit(new Color(0.13f, 0.15f, 0.19f), 0.65f, 0.55f);
            Material roofCanopyMat = MaterialLibrary.CreateLit(new Color(0.16f, 0.18f, 0.23f), 0.35f, 0.50f);
            Material roofTrimRed = MaterialLibrary.CreateLit(new Color(0.86f, 0.14f, 0.18f), 0.25f, 0.60f);
            Material railChrome = MaterialLibrary.CreateLit(new Color(0.82f, 0.85f, 0.90f), 0.85f, 0.85f);
            Material stadiumLampMat = MaterialLibrary.CreateEmissive(Color.white, new Color(2.4f, 2.3f, 2.0f), 0.9f);
            Material neonAccentMat = MaterialLibrary.CreateEmissive(
                new Color(0.12f, 0.78f, 1f), new Color(0.20f, 1.35f, 1.85f), 0.8f);

            // Place modern covered F1 Grandstands + cheering crowds ONLY flanking the race starting grid!
            var spots = new (float side, float forwardOff)[]
            {
                (-1f, -12f), // Left F1 Grandstand directly beside the starting grid
                ( 1f, -12f), // Right F1 Grandstand directly beside the starting grid
            };

            for (int i = 0; i < spots.Length; i++)
            {
                float side = spots[i].side;
                Vector3 pos = start.Position + start.Right * (side * safeSideOffset) + start.Forward * spots[i].forwardOff;
                // Stand local +Z points INWARD toward the race track!
                Vector3 towardTrack = -start.Right * side;
                Quaternion standRot = Quaternion.LookRotation(towardTrack, Vector3.up);

                var standPivot = new GameObject($"F1Grandstand_{i}");
                standPivot.transform.SetParent(audRoot, false);
                standPivot.transform.SetPositionAndRotation(new Vector3(pos.x, 0f, pos.z), standRot);
                float standCircumR = 0.5f * Mathf.Sqrt(standWidth * standWidth + standDepth * standDepth) + 4f;
                RegisterFootprint(pos, standCircumR, SceneryKind.Grandstand);

                // 1. Build sleek, solid modern F1 Covered Stadium Grandstand structure (static-batched!)
                var structureRoot = new GameObject("GrandstandStructure");
                structureRoot.transform.SetParent(standPivot.transform, false);
                BuildModernF1Grandstand(
                    structureRoot.transform,
                    standWidth, standDepth, standHeight,
                    concreteDark, concreteDeck, seatNavy, seatRed,
                    steelMat, roofCanopyMat, roofTrimRed, railChrome, stadiumLampMat, neonAccentMat);
                SetLayerRecursively(structureRoot, ResolveSceneryLayer("SceneryBuildings", DefaultBuildingLayer));
                if (Application.isPlaying)
                {
                    StaticBatchingUtility.Combine(structureRoot);
                }

                // 2. Place the 89 real animated cheering fans cleanly ON the stadium tiers (hiding the ugly floating GLB scaffold!)
                var crowdAnchor = new GameObject("AnimatedCheeringCrowd");
                crowdAnchor.transform.SetParent(standPivot.transform, false);
                // Flip 180° relative to towardTrack so the GLB crowd faces +Z (directly toward the starting cars!)
                crowdAnchor.transform.localPosition = new Vector3(0f, 0.15f, 1.5f);
                crowdAnchor.transform.localRotation = Quaternion.Euler(0f, 180f + extraYaw, 0f);
                _audienceCrowdRoots.Add(crowdAnchor);

                var inst = InstantiatePreservingPrefabTransform(audPrefab, crowdAnchor.transform, rawBounds, scale);

                // Hide the ugly floating metal bleacher mesh (Object_2968 / any static non-skinned mesh),
                // keeping ALL 89 real animated SkinnedMeshRenderer people!
                foreach (var mf in inst.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.GetComponent<SkinnedMeshRenderer>() == null)
                    {
                        var mr = mf.GetComponent<MeshRenderer>();
                        if (mr != null) mr.enabled = false;
                    }
                }

                foreach (var col in inst.GetComponentsInChildren<Collider>(true))
                {
                    if (Application.isPlaying) Destroy(col); else DestroyImmediate(col);
                }
                foreach (var cam in inst.GetComponentsInChildren<Camera>(true))
                {
                    if (Application.isPlaying) Destroy(cam); else DestroyImmediate(cam);
                }
                foreach (var light in inst.GetComponentsInChildren<Light>(true))
                {
                    if (Application.isPlaying) Destroy(light); else DestroyImmediate(light);
                }

                // Loop embedded cheering animation
                foreach (var anim in inst.GetComponentsInChildren<Animation>(true))
                {
                    anim.wrapMode = WrapMode.Loop;
                    if (anim.clip != null) anim.clip.wrapMode = WrapMode.Loop;
                    if (Application.isPlaying) anim.Play();
                }

                // Keep all 89 animated skinned crowd characters visible without frustum-cull disappearing
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true;
                }
            }

            return true;
        }

        /// <summary>
        /// Constructs a sleek, solid, cantilevered Formula 1 circuit covered grandstand
        /// facing local +Z (inward toward the race track) with zero see-through gaps.
        /// </summary>
        private static void BuildModernF1Grandstand(
            Transform parent,
            float width, float depth, float tierTopHeight,
            Material concreteDark, Material concreteDeck, Material seatNavy, Material seatRed,
            Material steelMat, Material roofCanopyMat, Material roofTrimRed, Material railChrome,
            Material lampMat, Material neonAccentMat)
        {
            float halfD = depth * 0.5f;
            float halfW = width * 0.5f;

            // 1. Solid concrete foundation plinth
            CreateStandBox(parent, "FoundationBase", new Vector3(0f, 0.25f, 0f), new Vector3(width, 0.5f, depth), concreteDark);

            // 2. 8 Solid overlapping stepped concrete seating tiers (rising from +Z front to -Z back, ZERO gaps!)
            int tiers = 8;
            float tierDepth = (depth - 2.2f) / tiers;
            float tierStepH = (tierTopHeight - 0.5f) / tiers;

            for (int t = 0; t < tiers; t++)
            {
                float topY = 0.55f + (t + 1) * tierStepH;
                float frontZ = (halfD - 1.4f) - t * tierDepth;
                float backZ = -halfD + 0.4f;
                float blockDepth = Mathf.Max(1.0f, frontZ - backZ);
                float centerZ = (frontZ + backZ) * 0.5f;

                // Solid concrete tier extending all the way down to ground so there are ZERO gaps!
                CreateStandBox(parent, $"TierSolid_{t}",
                    new Vector3(0f, topY * 0.5f, centerZ),
                    new Vector3(width - 0.8f, topY, blockDepth),
                    (t % 2 == 0) ? concreteDeck : concreteDark);

                // Sleek colored stadium seat backrest bench along each row
                Material rowSeatMat = (t == 0 || t == tiers - 1) ? seatRed : seatNavy;
                CreateStandBox(parent, $"SeatRow_{t}",
                    new Vector3(0f, topY + 0.20f, frontZ - tierDepth * 0.55f),
                    new Vector3(width - 2.4f, 0.36f, 0.48f),
                    rowSeatMat);
            }

            // 3. Solid enclosed side retaining walls & tall architectural back wall
            CreateStandBox(parent, "LeftWall", new Vector3(-halfW + 0.35f, tierTopHeight * 0.55f, -0.4f),
                new Vector3(0.7f, tierTopHeight * 1.1f, depth - 0.4f), concreteDark);
            CreateStandBox(parent, "RightWall", new Vector3(halfW - 0.35f, tierTopHeight * 0.55f, -0.4f),
                new Vector3(0.7f, tierTopHeight * 1.1f, depth - 0.4f), concreteDark);
            CreateStandBox(parent, "BackWall", new Vector3(0f, (tierTopHeight + 3.8f) * 0.5f, -halfD + 0.3f),
                new Vector3(width, tierTopHeight + 3.8f, 0.65f), concreteDark);

            // 4. Front safety parapet wall + glowing racing accent strip + chrome railing
            CreateStandBox(parent, "FrontParapet", new Vector3(0f, 0.72f, halfD - 0.25f),
                new Vector3(width, 1.45f, 0.5f), concreteDark);
            CreateStandBox(parent, "FrontCrimsonBand", new Vector3(0f, 1.05f, halfD + 0.02f),
                new Vector3(width - 1.2f, 0.36f, 0.08f), seatRed);
            CreateStandBox(parent, "FrontNeonStrip", new Vector3(0f, 0.76f, halfD + 0.03f),
                new Vector3(width - 2.0f, 0.08f, 0.06f), neonAccentMat);
            CreateStandBox(parent, "FrontChromeRail", new Vector3(0f, 1.62f, halfD - 0.18f),
                new Vector3(width - 0.4f, 0.08f, 0.08f), railChrome);

            // 5. Dramatic cantilevered steel columns & angled F1 canopy roof
            int pillarCount = 6;
            float roofBackY = tierTopHeight + 4.4f;
            float roofFrontY = tierTopHeight + 6.4f;
            float roofMidY = (roofBackY + roofFrontY) * 0.5f;

            for (int p = 0; p < pillarCount; p++)
            {
                float px = Mathf.Lerp(-halfW + 1.8f, halfW - 1.8f, (float)p / (pillarCount - 1));
                CreateStandBox(parent, $"RoofColumn_{p}",
                    new Vector3(px, roofBackY * 0.5f, -halfD - 0.1f),
                    new Vector3(0.55f, roofBackY, 0.65f), steelMat);

                // Overhead steel roof truss rib extending forward
                var rib = CreateStandBox(parent, $"RoofTruss_{p}",
                    new Vector3(px, roofMidY - 0.25f, 0.4f),
                    new Vector3(0.36f, 0.38f, depth + 2.4f), steelMat);
                rib.transform.localRotation = Quaternion.Euler(-6.5f, 0f, 0f);
            }

            // Sweeping cantilevered roof slab
            var canopy = CreateStandBox(parent, "CanopyRoof",
                new Vector3(0f, roofMidY + 0.12f, 0.5f),
                new Vector3(width + 1.6f, 0.35f, depth + 3.2f), roofCanopyMat);
            canopy.transform.localRotation = Quaternion.Euler(-6.5f, 0f, 0f);

            // Crisp crimson red fascia lip along front edge of canopy
            CreateStandBox(parent, "CanopyFrontFascia",
                new Vector3(0f, roofFrontY + 0.15f, halfD + 2.0f),
                new Vector3(width + 1.8f, 0.72f, 0.28f), roofTrimRed);

            // Glowing overhead stadium light strips beneath the canopy
            for (int l = 0; l < 4; l++)
            {
                float lx = Mathf.Lerp(-halfW + 6f, halfW - 6f, (float)l / 3f);
                CreateStandBox(parent, $"CanopyLight_{l}",
                    new Vector3(lx, roofFrontY - 0.45f, halfD + 0.6f),
                    new Vector3(4.6f, 0.14f, 0.42f), lampMat);
            }
        }

        private static GameObject CreateStandBox(Transform parent, string objName, Vector3 localPos, Vector3 localScale, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = objName;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            var mr = go.GetComponent<Renderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            DestroyCollider(go);
            return go;
        }

        private void BuildRaceStarterGirl(Transform parent)
        {
            var cfg = _activeSceneryConfig;
            GameObject girlPrefab = cfg != null ? cfg.StarterGirlPrefab : null;
            float targetH = (cfg != null && cfg.StarterGirlHeight >= 0.5f) ? cfg.StarterGirlHeight : 1.92f;
            float extraYaw = cfg != null ? cfg.StarterGirlYawOffset : 0f;

#if UNITY_EDITOR
            if (girlPrefab == null)
                girlPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Gril/mai_shiranui__anime_hot_girl__street_fighter.glb");
#endif
            if (girlPrefab == null) return;

            TrackSample start = Spline.GetSampleAtDistance(0f);
            float railOuter = Spline.RoadWidth * 0.5f + Spline.CurbWidth + 2.8f;

            // Standing directly in front of the starting cars (center lane, facing the 4 BMWs!)
            Vector3 gridPos = start.Position - start.Forward * 2.2f + Vector3.up * 0.03f;
            Quaternion gridRot = Quaternion.LookRotation(-start.Forward, Vector3.up) * Quaternion.Euler(0f, extraYaw, 0f);

            Vector3 sidePos = start.Position + start.Right * railOuter - start.Forward * 2.2f + Vector3.up * 0.03f;
            Quaternion sideRot = Quaternion.LookRotation(-start.Right, Vector3.up) * Quaternion.Euler(0f, extraYaw, 0f);

            var starterGo = new GameObject("RaceStarterGirl");
            starterGo.transform.SetParent(parent, false);
            starterGo.transform.SetPositionAndRotation(gridPos, gridRot);

            var visualRoot = new GameObject("VisualRoot").transform;
            visualRoot.SetParent(starterGo.transform, false);

            Bounds rawBounds = MeasurePrefabBounds(girlPrefab);
            float rawH = Mathf.Max(0.1f, rawBounds.size.y);
            float scale = targetH / rawH;

            var inst = InstantiatePreservingPrefabTransform(girlPrefab, visualRoot, rawBounds, scale);

            foreach (var col in inst.GetComponentsInChildren<Collider>(true))
            {
                if (Application.isPlaying) Destroy(col); else DestroyImmediate(col);
            }
            foreach (var cam in inst.GetComponentsInChildren<Camera>(true))
            {
                if (Application.isPlaying) Destroy(cam); else DestroyImmediate(cam);
            }
            foreach (var light in inst.GetComponentsInChildren<Light>(true))
            {
                if (Application.isPlaying) Destroy(light); else DestroyImmediate(light);
            }

            // Sleek Checkered Race Starter Flag in her right hand
            var flagPivot = new GameObject("StarterFlagPivot").transform;
            flagPivot.SetParent(visualRoot, false);
            flagPivot.localPosition = new Vector3(0.42f, targetH * 0.68f, 0.16f);

            Material poleMat = MaterialLibrary.CreateLit(new Color(0.82f, 0.85f, 0.90f), 0.85f, 0.8f);
            Material flagMat = MaterialLibrary.CreateCheckerMaterial(6, 4);
            if (flagMat.HasProperty("_Cull")) flagMat.SetFloat("_Cull", 0f);

            var pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pole.name = "FlagPole";
            pole.transform.SetParent(flagPivot, false);
            pole.transform.localPosition = new Vector3(0f, 0.68f, 0f);
            pole.transform.localScale = new Vector3(0.035f, 0.72f, 0.035f);
            pole.GetComponent<Renderer>().sharedMaterial = poleMat;
            DestroyCollider(pole);

            var cloth = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cloth.name = "CheckeredFlagCloth";
            cloth.transform.SetParent(flagPivot, false);
            cloth.transform.localPosition = new Vector3(0.44f, 1.12f, 0f);
            cloth.transform.localScale = new Vector3(0.86f, 0.56f, 0.02f);
            cloth.GetComponent<Renderer>().sharedMaterial = flagMat;
            DestroyCollider(cloth);

            var ctrl = starterGo.AddComponent<RaceStarterGirlController>();
            ctrl.StartGridPosition = gridPos;
            ctrl.StartGridRotation = gridRot;
            ctrl.SidelinePosition = sidePos;
            ctrl.SidelineRotation = sideRot;
            ctrl.FlagPivot = flagPivot;
            ctrl.VisualRoot = visualRoot;
            StarterGirl = ctrl;
        }

        private void BuildBackgroundCitySkyline(Transform parent)
        {
            var cfg = _activeSceneryConfig;
            GameObject nyPrefab = cfg != null ? cfg.NewYorkBuildingsPrefab : null;
            GameObject lpPrefab = cfg != null ? cfg.LowPolyBuildingsPrefab : null;
            float targetHeight = (cfg != null && cfg.BuildingClusterTargetHeight >= 20f) ? cfg.BuildingClusterTargetHeight : 115f;

#if UNITY_EDITOR
            if (nyPrefab == null)
                nyPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Background/new_york_buildings.glb");
            if (lpPrefab == null)
                lpPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Background/super_low-poly_background_buildings.glb");
#endif
            if (nyPrefab == null && lpPrefab == null) return;
            EnableInstancingOnPrefab(nyPrefab);
            EnableInstancingOnPrefab(lpPrefab);

            var cityRoot = new GameObject("BackgroundCitySkyline").transform;
            cityRoot.SetParent(parent, false);

            Bounds nyBounds = nyPrefab != null ? MeasurePrefabBounds(nyPrefab) : new Bounds(Vector3.zero, Vector3.one);
            Bounds lpBounds = lpPrefab != null ? MeasurePrefabBounds(lpPrefab) : new Bounds(Vector3.zero, Vector3.one);

            ComputeTrackXZBounds(out Vector3 center, out _, out Vector2 minXZ, out Vector2 maxXZ);
            bool isHybrid = (CurrentTheme == TrackTheme.HybridCircuit);

            // Clean, non-overlapping skyline districts framing the circuit perimeter:
            // On Hybrid GP, place city skyline cleanly on the North & West sides (leaving South & East purely Alpine!).
            var placements = isHybrid
                ? new (Vector3 pos, bool useNewYork, float heightScale, float yawDeg, float maxSpan)[]
                {
                    // North Hero Panoramic Skyline rising behind the main Start/Finish & Turn 1 city sector
                    (new Vector3(center.x - 20f, 0f, maxXZ.y + 365f), false, 1.32f, 0f, 430f),
                    // West Metropolitan Skyline behind the F1 Grandstands
                    (new Vector3(minXZ.x - 365f, 0f, center.z + 90f), false, 1.22f, 90f, 400f),
                    // North-West Downtown New York Cluster
                    (new Vector3(minXZ.x - 295f, 0f, maxXZ.y + 295f), true, 1.18f, 35f, 240f),
                }
                : new (Vector3 pos, bool useNewYork, float heightScale, float yawDeg, float maxSpan)[]
                {
                    // North Hero Panoramic Skyline rising behind the main Start/Finish straight!
                    (new Vector3(center.x, 0f, maxXZ.y + 370f), false, 1.35f, 0f, 460f),
                    // West Metropolitan Skyline behind the Grandstands
                    (new Vector3(minXZ.x - 370f, 0f, center.z + 25f), false, 1.25f, 90f, 440f),
                    // East Skyline behind the back straight
                    (new Vector3(maxXZ.x + 370f, 0f, center.z), false, 1.28f, -90f, 440f),
                    // South Downtown New York Skyline behind the hairpin
                    (new Vector3(center.x, 0f, minXZ.y - 315f), true, 1.28f, 180f, 280f),
                    // North-West Downtown New York Cluster
                    (new Vector3(minXZ.x - 295f, 0f, maxXZ.y + 295f), true, 1.18f, 35f, 240f),
                    // North-East Downtown New York Cluster
                    (new Vector3(maxXZ.x + 295f, 0f, maxXZ.y + 295f), true, 1.22f, -40f, 240f),
                };

            for (int i = 0; i < placements.Length; i++)
            {
                var p = placements[i];
                GameObject chosen = p.useNewYork ? (nyPrefab ?? lpPrefab) : (lpPrefab ?? nyPrefab);
                Bounds chosenBounds = (chosen == nyPrefab) ? nyBounds : lpBounds;
                if (chosen == null) continue;

                float desiredH = targetHeight * p.heightScale;
                float rawH = Mathf.Max(0.1f, chosenBounds.size.y);
                float uniformScale = desiredH / rawH;

                float horizSpan = Mathf.Max(chosenBounds.size.x, chosenBounds.size.z) * uniformScale;
                if (horizSpan > p.maxSpan)
                {
                    uniformScale *= (p.maxSpan / horizSpan);
                }

                float actualW = chosenBounds.size.x * uniformScale;
                float actualD = chosenBounds.size.z * uniformScale;
                float circumR = 0.5f * Mathf.Sqrt(actualW * actualW + actualD * actualD);

                // Strictly reject any skyline district that clips onto the track or overlaps another district/building!
                if (IsNearTrack(p.pos, circumR + 24f)) continue;
                if (OverlapsAnyFootprint(p.pos, circumR, extraPadding: 26f)) continue;

                Quaternion rot = Quaternion.Euler(0f, p.yawDeg, 0f);
                float groundY = GetTerrainHeight(p.pos.x, p.pos.z) - 3.5f;
                SpawnGroundedBackgroundModel($"CityDistrict_{i}", cityRoot, chosen, chosenBounds, p.pos, rot, uniformScale, groundY);
                RegisterFootprint(p.pos, circumR, SceneryKind.Skyline);
            }

            SetLayerRecursively(cityRoot.gameObject, ResolveSceneryLayer("SceneryBuildings", DefaultBuildingLayer));
        }

        /// <summary>
        /// TRACK 1 (Mountain Valley): Places dramatic rocky alpine mountains & foothills RIGHT BESIDE
        /// the race track (both outside bends/straights and inside the valley loop), plus a mid-range ridge
        /// bridging smoothly to the distant 360° mountain horizon. Every footprint is strictly validated
        /// against the track spline and starting-grid grandstands so no slope ever clips onto the road.
        /// </summary>
        private void BuildNearTrackMountains(Transform parent)
        {
            var cfg = _activeSceneryConfig;
            GameObject mountainPrefab = cfg != null ? cfg.MountainRangePrefab : null;

#if UNITY_EDITOR
            if (mountainPrefab == null)
                mountainPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Background/mountain_range_01.glb");
#endif
            if (mountainPrefab == null) return;
            EnableInstancingOnPrefab(mountainPrefab);

            var nearRoot = new GameObject("NearTrackMountains").transform;
            nearRoot.SetParent(parent, false);

            Bounds rawBounds = MeasurePrefabBounds(mountainPrefab);
            float rawW = Mathf.Max(0.05f, rawBounds.size.x);
            float rawH = Mathf.Max(0.05f, rawBounds.size.y);
            float rawD = Mathf.Max(0.05f, rawBounds.size.z);

            var rng = new System.Random(4026);
            int placedCount = 0;
            bool isHybrid = (CurrentTheme == TrackTheme.HybridCircuit);

            ComputeTrackXZBounds(out Vector3 center, out float maxHalfExtent, out Vector2 minXZ, out Vector2 maxXZ);

            // --- 1. CENTRAL VALLEY INFIELD PEAKS FIRST (iconic valley peaks inside the circuit loop, ZERO clipping!) ---
            float railOuter = Spline.RoadWidth * 0.5f + Spline.CurbWidth + 2.4f;
            float trackClearance = railOuter + (isHybrid ? 32f : 24f);
            float spanX = maxXZ.x - minXZ.x;
            float spanZ = maxXZ.y - minXZ.y;
            var infieldPeaks = isHybrid
                ? new (Vector3 pos, float footW, float footD, float height, float yawDeg)[]
                {
                    (new Vector3(center.x + spanX * 0.08f, 0f, center.z - spanZ * 0.14f), 124f, 118f, 76f, 205f),
                    (new Vector3(center.x - spanX * 0.08f, 0f, center.z + spanZ * 0.06f), 112f, 106f, 68f, 115f),
                }
                : new (Vector3 pos, float footW, float footD, float height, float yawDeg)[]
                {
                    (new Vector3(center.x - spanX * 0.06f, 0f, center.z + spanZ * 0.22f), 132f, 124f, 82f,  22f),
                    (new Vector3(center.x - spanX * 0.10f, 0f, center.z - spanZ * 0.02f), 118f, 112f, 74f, 138f),
                    (new Vector3(center.x - spanX * 0.02f, 0f, center.z - spanZ * 0.24f), 128f, 120f, 78f, 265f),
                };

            for (int i = 0; i < infieldPeaks.Length; i++)
            {
                var pk = infieldPeaks[i];
                Quaternion rot = Quaternion.Euler(0f, pk.yawDeg, 0f);

                float shrink = 1.0f;
                for (int tries = 0; tries < 5; tries++)
                {
                    float w = pk.footW * shrink;
                    float d = pk.footD * shrink;
                    float circumR = 0.5f * Mathf.Sqrt(w * w + d * d);

                    if (IsMountainFootprintClear(pk.pos, rot, w * 0.5f, d * 0.5f, trackClearance) &&
                        !OverlapsAnyFootprint(pk.pos, circumR, extraPadding: 18f))
                    {
                        float hScaled = pk.height * shrink;
                        Vector3 scale = new Vector3(w / rawW, hScaled / rawH, d / rawD);
                        float centerY = GetTerrainHeight(pk.pos.x, pk.pos.z);
                        float minEdgeY = GetMinTerrainHeightInFootprint(pk.pos, w * 0.45f, d * 0.45f);
                        float groundY = Mathf.Max(minEdgeY - 5.5f, centerY - hScaled * 0.40f);
                        SpawnGroundedBackgroundModel($"InfieldMountain_{i}", nearRoot, mountainPrefab, rawBounds, pk.pos, rot, scale, groundY);
                        RegisterFootprint(pk.pos, circumR, SceneryKind.Mountain);
                        break;
                    }
                    shrink *= 0.82f;
                }
            }

            // --- 2. ROADSIDE ALPINE MOUNTAINS (cleanly separated behind roadside trees; Alpine sector only on Hybrid GP!) ---
            float stepMeters = isHybrid ? 112f : 104f;

            for (float d = 20f; d < Spline.TotalLength; d += stepMeters)
            {
                TrackSample s = Spline.GetSampleAtDistance(d);
                // On Hybrid GP, keep roadside mountains cleanly inside the Alpine Pass sector (zero overlap with City!)
                if (isHybrid && IsHybridCitySector(s.NormalizedT)) continue;

                for (int side = -1; side <= 1; side += 2)
                {
                    float footW = Mathf.Lerp(86f, 128f, (float)rng.NextDouble());
                    float footD = footW * Mathf.Lerp(0.85f, 1.00f, (float)rng.NextDouble());
                    float desiredH = Mathf.Lerp(48f, 88f, (float)rng.NextDouble());

                    // Face mountain ridge naturally along the road direction with organic yaw variation
                    float yawJitter = ((float)rng.NextDouble() - 0.5f) * 36f;
                    Quaternion rot = Quaternion.LookRotation(s.Forward, Vector3.up) * Quaternion.Euler(0f, yawJitter, 0f);

                    float halfW = footW * 0.5f;
                    float halfD = footD * 0.5f;
                    float circumR = Mathf.Sqrt(halfW * halfW + halfD * halfD);
                    float baseOffset = circumR + trackClearance + 4f;

                    for (int attempt = 0; attempt < 4; attempt++)
                    {
                        float offset = baseOffset + attempt * 26f;
                        Vector3 candidate = s.Position + s.Right * (side * offset);
                        candidate.y = 0f;

                        if (!IsMountainFootprintClear(candidate, rot, halfW, halfD, trackClearance)) continue;
                        // True circumscribed-radius check guarantees ZERO mountains or buildings clip into each other!
                        if (OverlapsAnyFootprint(candidate, circumR, extraPadding: 18f)) continue;

                        Vector3 scale = new Vector3(footW / rawW, desiredH / rawH, footD / rawD);
                        float centerY = GetTerrainHeight(candidate.x, candidate.z);
                        float minEdgeY = GetMinTerrainHeightInFootprint(candidate, halfW * 0.90f, halfD * 0.90f);
                        float groundY = Mathf.Max(minEdgeY - 5.5f, centerY - desiredH * 0.42f);
                        SpawnGroundedBackgroundModel($"RoadsideMountain_{placedCount}", nearRoot, mountainPrefab, rawBounds, candidate, rot, scale, groundY);
                        RegisterFootprint(candidate, circumR, SceneryKind.Mountain);
                        placedCount++;
                        break;
                    }
                }
            }

            // --- 3. MID-RANGE ALPINE FOOTHILL RING (spaced cleanly outside roadside mountains & city skyline!) ---
            int midCount = 8;
            float midBaseRadius = maxHalfExtent + 255f;
            for (int i = 0; i < midCount; i++)
            {
                float angle = (i / (float)midCount) * Mathf.PI * 2f + 0.22f;
                float radius = midBaseRadius + (float)rng.NextDouble() * 65f;
                Vector3 pos = center + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);

                // On Hybrid GP, keep mid-range mountains strictly on the South & East Alpine side (clear of N/W City!)
                if (isHybrid && (pos.z > center.z + 110f && pos.x < center.x + 120f)) continue;

                float footW = Mathf.Lerp(195f, 255f, (float)rng.NextDouble());
                float footD = footW * Mathf.Lerp(0.85f, 1.00f, (float)rng.NextDouble());
                float desiredH = Mathf.Lerp(98f, 142f, (float)rng.NextDouble());

                Vector3 toCenter = center - pos;
                toCenter.y = 0f;
                Quaternion rot = Quaternion.LookRotation(toCenter.normalized, Vector3.up) *
                                 Quaternion.Euler(0f, ((float)rng.NextDouble() - 0.5f) * 30f, 0f);

                float circumR = 0.5f * Mathf.Sqrt(footW * footW + footD * footD);
                if (!IsMountainFootprintClear(pos, rot, footW * 0.5f, footD * 0.5f, trackClearance + 22f)) continue;
                if (OverlapsAnyFootprint(pos, circumR, extraPadding: 28f)) continue;

                Vector3 scale = new Vector3(footW / rawW, desiredH / rawH, footD / rawD);
                float centerY = GetTerrainHeight(pos.x, pos.z);
                float minEdgeY = GetMinTerrainHeightInFootprint(pos, footW * 0.45f, footD * 0.45f);
                float groundY = Mathf.Max(minEdgeY - 7.5f, centerY - desiredH * 0.40f);
                SpawnGroundedBackgroundModel($"MidRangeMountain_{i}", nearRoot, mountainPrefab, rawBounds, pos, rot, scale, groundY);
                RegisterFootprint(pos, circumR, SceneryKind.Mountain);
            }
        }

        private float GetMinTerrainHeightInFootprint(Vector3 center, float halfW, float halfD)
        {
            float minY = GetTerrainHeight(center.x, center.z);
            for (int ix = -1; ix <= 1; ix++)
            {
                for (int iz = -1; iz <= 1; iz++)
                {
                    if (ix == 0 && iz == 0) continue;
                    float h = GetTerrainHeight(center.x + ix * halfW, center.z + iz * halfD);
                    if (h < minY) minY = h;
                }
            }
            return minY;
        }

        private bool IsMountainFootprintClear(Vector3 center, Quaternion rot, float halfW, float halfD, float trackMargin)
        {
            // Check center + 4 corners + 4 edge midpoints so NO part of the mountain mesh can clip onto road or grandstands
            Vector3 right = rot * Vector3.right;
            Vector3 forward = rot * Vector3.forward;

            for (int ix = -1; ix <= 1; ix++)
            {
                for (int iz = -1; iz <= 1; iz++)
                {
                    Vector3 pt = center + right * (ix * halfW) + forward * (iz * halfD);
                    if (IsNearTrack(pt, trackMargin)) return false;
                    if (IsInStartingGrandstandZone(pt)) return false;
                }
            }
            return true;
        }

        private void BuildHorizonMountains(Transform parent)
        {
            var cfg = _activeSceneryConfig;
            GameObject mountainPrefab = cfg != null ? cfg.MountainRangePrefab : null;
            int ringCount = (cfg != null && cfg.MountainRingCount > 0) ? cfg.MountainRingCount : 8;
            float targetHeight = (cfg != null && cfg.MountainTargetHeight >= 20f) ? cfg.MountainTargetHeight : 145f;

#if UNITY_EDITOR
            if (mountainPrefab == null)
                mountainPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Background/mountain_range_01.glb");
#endif
            EnableInstancingOnPrefab(mountainPrefab);

            ComputeTrackXZBounds(out Vector3 center, out float maxHalfExtent, out _, out _);

            if (mountainPrefab != null)
            {
                var mtnRoot = new GameObject("HorizonMountainRange").transform;
                mtnRoot.SetParent(parent, false);

                Bounds rawBounds = MeasurePrefabBounds(mountainPrefab);
                float rawHeight = Mathf.Max(0.05f, rawBounds.size.y);
                var rng = new System.Random(2026);

                // Ring cleanly separated horizon mountains well outside mid-range foothills & city skylines!
                bool isHybrid = (CurrentTheme == TrackTheme.HybridCircuit);
                int count = 8;
                float baseRadius = maxHalfExtent + 770f;
                float horizonHeight = targetHeight * 1.42f;
                for (int i = 0; i < count; i++)
                {
                    float angle = (i / (float)count) * Mathf.PI * 2f;
                    float radius = baseRadius + (float)rng.NextDouble() * 75f;
                    Vector3 pos = center + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);

                    float hVariation = Mathf.Lerp(0.88f, 1.26f, (float)rng.NextDouble());
                    float uniformScale = (horizonHeight * hVariation) / rawHeight;

                    // Cap horizontal span cleanly so adjacent horizon peaks NEVER overlap or clip into mid-range!
                    float maxSpan = isHybrid ? 420f : 450f;
                    float horizSpan = Mathf.Max(rawBounds.size.x, rawBounds.size.z) * uniformScale;
                    if (horizSpan > maxSpan)
                    {
                        uniformScale *= (maxSpan / horizSpan);
                    }

                    float actualW = rawBounds.size.x * uniformScale;
                    float actualD = rawBounds.size.z * uniformScale;
                    float circumR = 0.5f * Mathf.Sqrt(actualW * actualW + actualD * actualD);

                    if (OverlapsAnyFootprint(pos, circumR, extraPadding: 35f)) continue;

                    Vector3 toCenter = center - pos;
                    toCenter.y = 0f;
                    float yawJitter = ((float)rng.NextDouble() - 0.5f) * 22f;
                    Quaternion rot = Quaternion.LookRotation(toCenter.normalized, Vector3.up) * Quaternion.Euler(0f, yawJitter, 0f);

                    float groundY = GetTerrainHeight(pos.x, pos.z) - 16.0f;
                    SpawnGroundedBackgroundModel($"MountainRange_{i}", mtnRoot, mountainPrefab, rawBounds, pos, rot, uniformScale, groundY);
                    RegisterFootprint(pos, circumR, SceneryKind.Mountain);
                }
                return;
            }

            // Procedural fallback if no mountain GLB is present
            Material mountainMat = MaterialLibrary.CreateLit(new Color(0.28f, 0.34f, 0.42f), 0f, 0.12f);
            Material peakMat = MaterialLibrary.CreateLit(new Color(0.84f, 0.87f, 0.92f), 0f, 0.2f);
            var fallbackRng = new System.Random(2026);

            int fallbackCount = 28;
            for (int i = 0; i < fallbackCount; i++)
            {
                float angle = (i / (float)fallbackCount) * Mathf.PI * 2f;
                float radius = (maxHalfExtent + 440f) + (float)fallbackRng.NextDouble() * 140f;
                float h = 55f + (float)fallbackRng.NextDouble() * 85f;
                float w = 85f + (float)fallbackRng.NextDouble() * 75f;

                Vector3 pos = center + new Vector3(Mathf.Cos(angle) * radius, -4f, Mathf.Sin(angle) * radius);

                var mtn = new GameObject($"Mountain_{i}");
                mtn.transform.SetParent(parent, false);
                mtn.transform.position = pos;
                mtn.transform.rotation = Quaternion.Euler(0f, (float)fallbackRng.NextDouble() * 360f, 0f);

                var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
                body.transform.SetParent(mtn.transform, false);
                body.transform.localPosition = new Vector3(0f, h * 0.38f, 0f);
                body.transform.localRotation = Quaternion.Euler(0f, 45f, 18f);
                body.transform.localScale = new Vector3(w, h, w);
                body.GetComponent<Renderer>().sharedMaterial = mountainMat;
                DestroyCollider(body);

                if (h > 95f)
                {
                    var cap = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cap.transform.SetParent(mtn.transform, false);
                    cap.transform.localPosition = new Vector3(0f, h * 0.78f, 0f);
                    cap.transform.localRotation = Quaternion.Euler(0f, 45f, 18f);
                    cap.transform.localScale = new Vector3(w * 0.4f, h * 0.35f, w * 0.4f);
                    cap.GetComponent<Renderer>().sharedMaterial = peakMat;
                    DestroyCollider(cap);
                }
            }
        }

        /// <summary>
        /// Measures exact prefab world bounds while PRESERVING the prefab's own root rotation & scale
        /// (critical for glTFast .glb imports which bake Z-up -> Y-up rotation on the prefab root!).
        /// </summary>
        private Bounds MeasurePrefabBounds(GameObject prefab)
        {
            if (prefab == null) return new Bounds(Vector3.zero, Vector3.one);
            if (_boundsCache.TryGetValue(prefab, out Bounds cached))
                return cached;

            var probeRoot = new GameObject("_BoundsProbe");
            probeRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            probeRoot.transform.localScale = Vector3.one;

            var inst = Instantiate(prefab, probeRoot.transform, false);
            inst.transform.localPosition = Vector3.zero;
            // DO NOT reset inst.transform.localRotation or inst.transform.localScale!

            Bounds total = new Bounds(Vector3.zero, Vector3.one);
            bool hasBounds = false;

            var filters = inst.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                var mf = filters[i];
                if (mf.sharedMesh == null) continue;
                EncapsulateMeshBounds(mf.sharedMesh.bounds, mf.transform.localToWorldMatrix, ref total, ref hasBounds);
            }

            if (!hasBounds)
            {
                var skinned = inst.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (int i = 0; i < skinned.Length; i++)
                {
                    var smr = skinned[i];
                    if (smr.sharedMesh != null)
                        EncapsulateMeshBounds(smr.sharedMesh.bounds, smr.transform.localToWorldMatrix, ref total, ref hasBounds);
                    else
                    {
                        if (!hasBounds) { total = smr.bounds; hasBounds = true; }
                        else total.Encapsulate(smr.bounds);
                    }
                }
            }

            if (Application.isPlaying) Destroy(probeRoot);
            else DestroyImmediate(probeRoot);

            _boundsCache[prefab] = total;
            return total;
        }

        private static void EncapsulateMeshBounds(Bounds meshBounds, Matrix4x4 l2w, ref Bounds total, ref bool hasBounds)
        {
            Vector3 min = meshBounds.min;
            Vector3 max = meshBounds.max;
            for (int c = 0; c < 8; c++)
            {
                Vector3 corner = new Vector3(
                    (c & 1) == 0 ? min.x : max.x,
                    (c & 2) == 0 ? min.y : max.y,
                    (c & 4) == 0 ? min.z : max.z
                );
                Vector3 wp = l2w.MultiplyPoint3x4(corner);
                if (!hasBounds)
                {
                    total = new Bounds(wp, Vector3.zero);
                    hasBounds = true;
                }
                else
                {
                    total.Encapsulate(wp);
                }
            }
        }

        /// <summary>
        /// Instantiates a prefab inside a centered, uniformly scaled wrapper while strictly preserving
        /// the prefab's native glTF/FBX root localRotation and localScale.
        /// </summary>
        private GameObject InstantiatePreservingPrefabTransform(GameObject prefab, Transform parent, Bounds rawBounds, float uniformScale)
        {
            return InstantiatePreservingPrefabTransform(prefab, parent, rawBounds, Vector3.one * uniformScale);
        }

        /// <summary>
        /// Instantiates a prefab inside a centered, non-uniformly scaled wrapper while strictly preserving
        /// the prefab's native glTF/FBX root localRotation and localScale.
        /// </summary>
        private GameObject InstantiatePreservingPrefabTransform(GameObject prefab, Transform parent, Bounds rawBounds, Vector3 scale)
        {
            var fitWrapper = new GameObject("ModelFitWrapper");
            fitWrapper.transform.SetParent(parent, false);
            fitWrapper.transform.localRotation = Quaternion.identity;
            fitWrapper.transform.localScale = scale;
            fitWrapper.transform.localPosition = new Vector3(
                -rawBounds.center.x * scale.x,
                -rawBounds.min.y * scale.y,
                -rawBounds.center.z * scale.z
            );

            var inst = Instantiate(prefab, fitWrapper.transform, false);
            inst.name = prefab.name;
            inst.transform.localPosition = Vector3.zero;
            return inst;
        }

        private void SpawnGroundedBackgroundModel(
            string objName,
            Transform parent,
            GameObject prefab,
            Bounds rawBounds,
            Vector3 worldPos,
            Quaternion worldRot,
            float uniformScale,
            float groundSinkY)
        {
            SpawnGroundedBackgroundModel(objName, parent, prefab, rawBounds, worldPos, worldRot, Vector3.one * uniformScale, groundSinkY);
        }

        private void SpawnGroundedBackgroundModel(
            string objName,
            Transform parent,
            GameObject prefab,
            Bounds rawBounds,
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3 scale,
            float groundSinkY)
        {
            var pivot = new GameObject(objName);
            pivot.transform.SetParent(parent, false);
            pivot.transform.SetPositionAndRotation(new Vector3(worldPos.x, groundSinkY, worldPos.z), worldRot);

            var inst = InstantiatePreservingPrefabTransform(prefab, pivot.transform, rawBounds, scale);

            // Strip colliders, cameras, lights, animators & disable shadows on distant scenery for max FPS
            foreach (var col in inst.GetComponentsInChildren<Collider>(true))
            {
                if (Application.isPlaying) Destroy(col); else DestroyImmediate(col);
            }
            foreach (var cam in inst.GetComponentsInChildren<Camera>(true))
            {
                if (Application.isPlaying) Destroy(cam); else DestroyImmediate(cam);
            }
            foreach (var light in inst.GetComponentsInChildren<Light>(true))
            {
                if (Application.isPlaying) Destroy(light); else DestroyImmediate(light);
            }
            foreach (var anim in inst.GetComponentsInChildren<Animator>(true))
            {
                if (Application.isPlaying) Destroy(anim); else DestroyImmediate(anim);
            }
            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
        }

        private bool IsNearTrack(Vector3 worldPos, float minDist)
        {
            EnsureSplineSpatialGrid();
            if (_spatialCells == null || _spatialSamplePts == null)
                return false;

            float wx = worldPos.x;
            float wz = worldPos.z;
            if (wx < _spatialMinX - minDist || wx > _spatialMaxX + minDist ||
                wz < _spatialMinZ - minDist || wz > _spatialMaxZ + minDist)
            {
                return false;
            }

            float minSqr = minDist * minDist;
            int cellRadius = Mathf.CeilToInt(minDist * InvSpatialCellSize);
            int centerCx = Mathf.FloorToInt((wx - _spatialMinX) * InvSpatialCellSize);
            int centerCz = Mathf.FloorToInt((wz - _spatialMinZ) * InvSpatialCellSize);
            int minCx = Mathf.Max(0, centerCx - cellRadius);
            int maxCx = Mathf.Min(_spatialGridW - 1, centerCx + cellRadius);
            int minCz = Mathf.Max(0, centerCz - cellRadius);
            int maxCz = Mathf.Min(_spatialGridH - 1, centerCz + cellRadius);

            for (int cz = minCz; cz <= maxCz; cz++)
            {
                int rowOffset = cz * _spatialGridW;
                for (int cx = minCx; cx <= maxCx; cx++)
                {
                    int[] bucket = _spatialCells[rowOffset + cx];
                    if (bucket == null) continue;

                    for (int k = 0; k < bucket.Length; k++)
                    {
                        Vector3 p = _spatialSamplePts[bucket[k]];
                        float dx = p.x - wx;
                        float dz = p.z - wz;
                        if (dx * dx + dz * dz < minSqr) return true;
                    }
                }
            }
            return false;
        }

        private static void DestroyCollider(GameObject go)
        {
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }
        }
    }
}
