using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace RacingGame
{
    /// <summary>
    /// Automatically initializes the Turbo Apex racing game whenever Play Mode starts,
    /// including cinematic URP lighting, procedural reflective skybox, ACES post-processing,
    /// track, realistic BMW cars, camera, audio, and neon HUD.
    /// </summary>
    public class GameBootstrapper : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBootstrap()
        {
            if (FindAnyObjectByType<RaceManager>() != null)
                return;

            var root = new GameObject("TurboApex_GameRoot");
            var bootstrapper = root.AddComponent<GameBootstrapper>();
            bootstrapper.BuildAndLaunchGame();
        }

        public void BuildAndLaunchGame()
        {
            // Keep game rendering smoothly across dual monitors even when OS window focus shifts
            Application.runInBackground = true;

            // Apply saved Graphics Quality preset & VSync/FPS cap immediately at startup
            GraphicsQualitySettings.EnsureLoadedAndApply();

            ConfigureAtmosphereAndLighting();
            ConfigureCinemaPostProcessing();

            // Reuse existing TrackGenerator in scene (e.g. from editable RacingScene) or create one.
            // Do NOT call GenerateTrack() here — RaceManager.Initialize() builds ONLY the selected track once!
            TrackGenerator trackGen = FindAnyObjectByType<TrackGenerator>();
            if (trackGen == null)
            {
                var trackGo = new GameObject("RaceTrack");
                trackGen = trackGo.AddComponent<TrackGenerator>();
            }

            // Configure Main Camera with HDR, URP Post-Processing & per-layer distance culling
            Camera mainCam = Camera.main;
            if (mainCam == null)
            {
                var camGo = new GameObject("Main Camera");
                camGo.tag = "MainCamera";
                mainCam = camGo.AddComponent<Camera>();
                camGo.AddComponent<AudioListener>();
            }
            mainCam.clearFlags = CameraClearFlags.Skybox;
            mainCam.farClipPlane = 4500f;
            mainCam.allowHDR = true;
            mainCam.allowMSAA = true;
            ApplyCameraCullDistances(mainCam);

            var urpCamData = mainCam.GetUniversalAdditionalCameraData();
            if (urpCamData != null)
            {
                urpCamData.renderPostProcessing = true;
            }

            var camCtrl = mainCam.GetComponent<CarCameraController>();
            if (camCtrl == null) camCtrl = mainCam.gameObject.AddComponent<CarCameraController>();
            camCtrl.AllowMouseFreeLook = true;
            mainCam.targetDisplay = 0;

            // Player 2 Camera (Monitor 2 / Split-Screen in Multiplayer; disabled in Single Player)
            var cam2Go = new GameObject("Player2_Camera");
            cam2Go.transform.SetParent(transform, false);
            var cam2 = cam2Go.AddComponent<Camera>();
            cam2.clearFlags = CameraClearFlags.Skybox;
            cam2.farClipPlane = 4500f;
            cam2.nearClipPlane = 0.25f;
            cam2.allowHDR = true;
            cam2.allowMSAA = true;
            cam2.targetDisplay = 1;
            ApplyCameraCullDistances(cam2);
            var urpCam2Data = cam2.GetUniversalAdditionalCameraData();
            if (urpCam2Data != null)
            {
                urpCam2Data.renderPostProcessing = true;
            }
            var cam2Ctrl = cam2Go.AddComponent<CarCameraController>();
            cam2Ctrl.AllowMouseFreeLook = false;
            cam2Go.SetActive(false);

            // Audio synthesizers (P1 + P2 stereo-panned for Multiplayer)
            var audioGo = new GameObject("ProceduralAudio_P1");
            audioGo.transform.SetParent(transform, false);
            var audioSynth = audioGo.AddComponent<ProceduralCarAudio>();

            var audio2Go = new GameObject("ProceduralAudio_P2");
            audio2Go.transform.SetParent(transform, false);
            var audio2Synth = audio2Go.AddComponent<ProceduralCarAudio>();

            // Automatic Time-of-Day Controller (Day / Sunset / Night selected automatically!)
            var tod = gameObject.GetComponent<TimeOfDayController>();
            if (tod == null) tod = gameObject.AddComponent<TimeOfDayController>();

            // Race Manager
            var raceManager = gameObject.AddComponent<RaceManager>();
            raceManager.Initialize(trackGen, camCtrl, audioSynth, tod, cam2Ctrl, audio2Synth);

            // HUD & Menus
            var hudGo = new GameObject("RaceHUD");
            hudGo.transform.SetParent(transform, false);
            var hud = hudGo.AddComponent<RaceHUD>();
            hud.Initialize(raceManager);
        }

        public static void ConfigureAtmosphereAndLighting()
        {
            var tod = FindAnyObjectByType<TimeOfDayController>();
            if (tod != null)
            {
                tod.ApplyLightingImmediate();
                return;
            }

            // Golden-afternoon racing atmosphere fallback for scene preview in Editor
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.66f, 0.78f, 0.90f);
            RenderSettings.fogStartDistance = 420f;
            RenderSettings.fogEndDistance = 2400f;

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.68f, 0.75f, 0.85f);
            RenderSettings.ambientEquatorColor = new Color(0.62f, 0.64f, 0.66f);
            RenderSettings.ambientGroundColor = new Color(0.38f, 0.40f, 0.38f);
            RenderSettings.reflectionIntensity = 1.25f;

            Light sun = null;
            var lights = FindObjectsByType<Light>();
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].type == LightType.Directional)
                {
                    sun = lights[i];
                    break;
                }
            }

            if (sun == null)
            {
                var sunGo = new GameObject("Directional Light");
                sun = sunGo.AddComponent<Light>();
                sun.type = LightType.Directional;
            }

            // Clean neutral daylight sun preserves exact original colors of every provided 3D model
            sun.transform.rotation = Quaternion.Euler(48f, 136f, 0f);
            sun.color = new Color(1.00f, 0.99f, 0.98f);
            sun.intensity = 1.95f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.72f;
            RenderSettings.sun = sun;

            // Procedural clear skybox with crisp sun disk for glossy Clear-Coat reflections
            Shader skyShader = Shader.Find("Skybox/Procedural");
            if (skyShader != null)
            {
                var skyMat = new Material(skyShader);
                if (skyMat.HasProperty("_SunSize")) skyMat.SetFloat("_SunSize", 0.045f);
                if (skyMat.HasProperty("_SunSizeConvergence")) skyMat.SetFloat("_SunSizeConvergence", 6f);
                if (skyMat.HasProperty("_AtmosphereThickness")) skyMat.SetFloat("_AtmosphereThickness", 1.05f);
                if (skyMat.HasProperty("_SkyTint")) skyMat.SetColor("_SkyTint", new Color(0.42f, 0.56f, 0.78f));
                if (skyMat.HasProperty("_GroundColor")) skyMat.SetColor("_GroundColor", new Color(0.24f, 0.27f, 0.25f));
                if (skyMat.HasProperty("_Exposure")) skyMat.SetFloat("_Exposure", 1.22f);
                RenderSettings.skybox = skyMat;
                DynamicGI.UpdateEnvironment();
            }
        }

        private void ConfigureCinemaPostProcessing()
        {
            var volGo = new GameObject("CinemaPostProcessVolume");
            volGo.transform.SetParent(transform, false);

            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 20f;

            var profile = ScriptableObject.CreateInstance<VolumeProfile>();

            // Neutral Tonemapping — preserves 100% faithful authored colors of all provided 3D models (zero ACES red->orange hue shift or dark crush!)
            var tone = profile.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.Neutral);

            // Subtle HDR Bloom — keeps headlights, taillights & nitro glowing cleanly without washing out albedo
            var bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(1.10f);
            bloom.intensity.Override(0.32f);
            bloom.scatter.Override(0.60f);

            // Faithful true-color grading (0 artificial contrast crush & 0 saturation shift)
            var colorAdj = profile.Add<ColorAdjustments>(true);
            colorAdj.postExposure.Override(0.14f);
            colorAdj.contrast.Override(0f);
            colorAdj.saturation.Override(0f);

            // Subtle cinematic edge vignette
            var vig = profile.Add<Vignette>(true);
            vig.intensity.Override(0.16f);
            vig.smoothness.Override(0.35f);

            // Realistic subtle Motion Blur — gives high-speed peripheral road & wheel blur at 200+ km/h!
            var motionBlur = profile.Add<MotionBlur>(true);
            motionBlur.quality.Override(MotionBlurQuality.Medium);
            motionBlur.intensity.Override(0.24f);
            motionBlur.clamp.Override(0.045f);

            // Dynamic lens Chromatic Aberration (0.0 cruising -> subtle edge punch during Nitro Boost / top speed!)
            var chrom = profile.Add<ChromaticAberration>(true);
            chrom.intensity.Override(0f);
            CarCameraController.BindPostProcessEffects(chrom, vig, motionBlur);

            vol.sharedProfile = profile;
        }

        /// <summary>
        /// Configures spherical per-layer draw distances so distant small props, trees, and buildings
        /// cull smoothly behind fog while horizon mountains and the track remain crisp out to 3500m.
        /// Especially beneficial in 2-player Dual-Monitor / Split-Screen rendering!
        /// </summary>
        public static void ApplyCameraCullDistances(Camera cam)
        {
            if (cam == null) return;

            float[] distances = new float[32];
            int nearLayer = TrackGenerator.ResolveSceneryLayer("SceneryNear", TrackGenerator.DefaultNearLayer);
            int treeLayer = TrackGenerator.ResolveSceneryLayer("SceneryTrees", TrackGenerator.DefaultTreeLayer);
            int bldgLayer = TrackGenerator.ResolveSceneryLayer("SceneryBuildings", TrackGenerator.DefaultBuildingLayer);

            distances[nearLayer] = 320f;
            distances[treeLayer] = 480f;
            distances[bldgLayer] = 1450f;

            cam.layerCullDistances = distances;
        }
    }
}
