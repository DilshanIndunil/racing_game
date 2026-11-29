#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace RacingGame.Editor
{
    /// <summary>
    /// Unity Editor utility to build and preview the Turbo Apex racing circuit scene.
    /// Access via top menu: Racing Game > Build & Open Racing Scene
    /// </summary>
    public static class RacingSceneBuilder
    {
        private const string ScenePath = "Assets/Scenes/RacingScene.unity";

        [MenuItem("Racing Game/Build & Open Racing Scene", priority = 1)]
        public static void BuildAndOpenRacingScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            GameBootstrapper.ConfigureAtmosphereAndLighting();

            var trackGo = new GameObject("RaceTrack");
            var trackGen = trackGo.AddComponent<TrackGenerator>();
            trackGen.GenerateTrack(TrackPreset.CreateAllPresets()[0]);

            // Position Main Camera overlooking the starting grid & gantry
            if (Camera.main != null)
            {
                Camera.main.transform.position = new Vector3(0f, 9f, -14f);
                Camera.main.transform.rotation = Quaternion.Euler(16f, 0f, 0f);
                if (Camera.main.GetComponent<CarCameraController>() == null)
                {
                    Camera.main.gameObject.AddComponent<CarCameraController>();
                }
            }

            if (!AssetDatabase.IsValidFolder("Assets/Scenes"))
            {
                AssetDatabase.CreateFolder("Assets", "Scenes");
            }

            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.Refresh();

            Debug.Log($"[Turbo Apex] Built and saved racing scene at {ScenePath}. Press Play to race!");
        }

        [MenuItem("Racing Game/Regenerate Track Preview", priority = 2)]
        public static void RegenerateTrackPreview()
        {
            var trackGen = Object.FindAnyObjectByType<TrackGenerator>();
            if (trackGen == null)
            {
                var trackGo = new GameObject("RaceTrack");
                trackGen = trackGo.AddComponent<TrackGenerator>();
            }
            trackGen.GenerateTrack(TrackPreset.CreateAllPresets()[0]);
            GameBootstrapper.ConfigureAtmosphereAndLighting();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            Debug.Log("[Turbo Apex] Track preview regenerated.");
        }
    }
}
#endif
