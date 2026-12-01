using System.Collections.Generic;
using UnityEngine;

namespace RacingGame
{
    /// <summary>
    /// Dynamically activates ONLY the visual scenery chunks & landmarks currently visible to the active
    /// camera(s) while driving (frustum + driving sightline distance culling).
    /// Deactivates models behind the car or on the far side of the circuit so offscreen geometry costs
    /// zero draw calls, zero shadow passes, and zero renderer culling work — while leaving all road/wall
    /// physics colliders active for AI racers. Supports Single Player, Dual-Monitor, and Split-Screen.
    /// </summary>
    public class TrackVisibilityCuller : MonoBehaviour
    {
        private struct CullableGroup
        {
            public GameObject Target;
            public Bounds WorldBounds;
            public float MaxDistanceSqr;
            public bool IsCurrentlyActive;
        }

        private readonly List<CullableGroup> _groups = new List<CullableGroup>(96);
        private readonly Plane[] _planes1 = new Plane[6];
        private readonly Plane[] _planes2 = new Plane[6];

        // Safety bubble directly around each active camera so sharp turns, orbit, or near shadows never pop
        private const float NearSafetyRadiusSqr = 48f * 48f;

        public int TotalTrackedGroups => _groups.Count;
        public int ActiveVisibleGroups { get; private set; }

        public void ClearGroups()
        {
            _groups.Clear();
            ActiveVisibleGroups = 0;
        }

        /// <summary>
        /// Registers a purely visual scenery GameObject (or spatial chunk root) for live frustum + distance culling.
        /// Never register objects containing road/wall physics colliders needed by distant AI racers!
        /// </summary>
        public void RegisterGroup(GameObject target, float maxVisibleDistance, float boundsPadding = 10f)
        {
            if (target == null) return;

            var renderers = target.GetComponentsInChildren<Renderer>(true);
            if (renderers == null || renderers.Length == 0) return;

            Bounds combined = new Bounds();
            bool hasBounds = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null || !r.enabled) continue;
                if (!hasBounds)
                {
                    combined = r.bounds;
                    hasBounds = true;
                }
                else
                {
                    combined.Encapsulate(r.bounds);
                }
            }

            if (!hasBounds) return;

            combined.Expand(boundsPadding * 2f);

            _groups.Add(new CullableGroup
            {
                Target = target,
                WorldBounds = combined,
                MaxDistanceSqr = maxVisibleDistance * maxVisibleDistance,
                IsCurrentlyActive = target.activeSelf
            });
        }

        /// <summary>
        /// Re-scans an existing track hierarchy (e.g. a saved scene loaded via EnsureRuntimeBindings)
        /// and registers all visual scenery chunks and landmarks automatically.
        /// </summary>
        public void RebuildFromHierarchy(Transform trackRoot)
        {
            ClearGroups();
            if (trackRoot == null) return;

            RegisterChildrenOrSelf(trackRoot.Find("CornerChevrons"), 260f, 8f);

            Transform scenery = trackRoot.Find("Scenery");
            if (scenery == null) return;

            RegisterChildrenOrSelf(scenery.Find("TrackLamps"), 270f, 10f);
            RegisterChildrenOrSelf(scenery.Find("Trees"), 380f, 12f);
            RegisterChildrenOrSelf(scenery.Find("RoadsideCityBuildings"), 560f, 16f);
            RegisterChildrenOrSelf(scenery.Find("TracksideAudience"), 260f, 14f);
            RegisterChildrenOrSelf(scenery.Find("NearTrackMountains"), 900f, 24f);
            RegisterChildrenOrSelf(scenery.Find("BackgroundCitySkyline"), 1650f, 35f);
            RegisterChildrenOrSelf(scenery.Find("HorizonMountainRange"), 4400f, 65f);
        }

        private void RegisterChildrenOrSelf(Transform container, float maxDist, float padding)
        {
            if (container == null) return;
            int childCount = container.childCount;
            if (childCount == 0)
            {
                RegisterGroup(container.gameObject, maxDist, padding);
                return;
            }

            for (int i = 0; i < childCount; i++)
            {
                RegisterGroup(container.GetChild(i).gameObject, maxDist, padding);
            }
        }

        /// <summary>
        /// Evaluates camera frustum + distance visibility for Camera 1 (and Camera 2 in Multiplayer)
        /// and deactivates all scenery groups outside the active view!
        /// </summary>
        public void UpdateVisibility(Camera cam1, Camera cam2 = null)
        {
            if (_groups.Count == 0) return;

            bool hasCam1 = cam1 != null && cam1.isActiveAndEnabled;
            bool hasCam2 = cam2 != null && cam2.isActiveAndEnabled;
            if (!hasCam1 && !hasCam2) return;

            Vector3 pos1 = Vector3.zero;
            Vector3 pos2 = Vector3.zero;
            if (hasCam1)
            {
                pos1 = cam1.transform.position;
                GeometryUtility.CalculateFrustumPlanes(cam1, _planes1);
            }
            if (hasCam2)
            {
                pos2 = cam2.transform.position;
                GeometryUtility.CalculateFrustumPlanes(cam2, _planes2);
            }

            int visibleCount = 0;
            for (int i = 0; i < _groups.Count; i++)
            {
                var g = _groups[i];
                if (g.Target == null) continue;

                bool visible = false;

                if (hasCam1)
                {
                    float sqrDist1 = g.WorldBounds.SqrDistance(pos1);
                    if (sqrDist1 <= NearSafetyRadiusSqr ||
                        (sqrDist1 <= g.MaxDistanceSqr && GeometryUtility.TestPlanesAABB(_planes1, g.WorldBounds)))
                    {
                        visible = true;
                    }
                }

                if (!visible && hasCam2)
                {
                    float sqrDist2 = g.WorldBounds.SqrDistance(pos2);
                    if (sqrDist2 <= NearSafetyRadiusSqr ||
                        (sqrDist2 <= g.MaxDistanceSqr && GeometryUtility.TestPlanesAABB(_planes2, g.WorldBounds)))
                    {
                        visible = true;
                    }
                }

                if (g.IsCurrentlyActive != visible)
                {
                    g.Target.SetActive(visible);
                    g.IsCurrentlyActive = visible;
                    _groups[i] = g;

                    if (visible && Application.isPlaying && g.Target.name.StartsWith("F1Grandstand_"))
                    {
                        foreach (var anim in g.Target.GetComponentsInChildren<Animation>(false))
                        {
                            if (!anim.isPlaying) anim.Play();
                        }
                    }
                }

                if (visible) visibleCount++;
            }

            ActiveVisibleGroups = visibleCount;
        }
    }
}
