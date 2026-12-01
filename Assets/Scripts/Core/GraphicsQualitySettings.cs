using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace RacingGame
{
    public enum GraphicsPreset
    {
        Low = 0,
        Medium = 1,
        High = 2
    }

    public enum FrameRateMode
    {
        VSync = 0,
        Cap60 = 1,
        Cap120 = 2,
        Unlimited = 3
    }

    /// <summary>
    /// Persists and applies runtime Graphics Quality (Low / Medium / High) and Frame Rate / VSync limits
    /// across URP render scale, MSAA, shadow distance, texture mipmap limit, culling distances, and side mirrors.
    /// </summary>
    public static class GraphicsQualitySettings
    {
        private const string PresetPrefKey = "TurboApex_GraphicsPreset";
        private const string FpsPrefKey = "TurboApex_FrameRateMode";

        private static bool _loaded;
        private static GraphicsPreset _preset = GraphicsPreset.High;
        private static FrameRateMode _fpsMode = FrameRateMode.VSync;

        public static event Action OnGraphicsChanged;

        public static GraphicsPreset CurrentPreset
        {
            get
            {
                EnsureLoaded();
                return _preset;
            }
        }

        public static FrameRateMode CurrentFrameRateMode
        {
            get
            {
                EnsureLoaded();
                return _fpsMode;
            }
        }

        public static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;

            int savedPreset = PlayerPrefs.GetInt(PresetPrefKey, (int)GraphicsPreset.High);
            _preset = (GraphicsPreset)Mathf.Clamp(savedPreset, 0, 2);

            int savedFps = PlayerPrefs.GetInt(FpsPrefKey, (int)FrameRateMode.VSync);
            _fpsMode = (FrameRateMode)Mathf.Clamp(savedFps, 0, 3);
        }

        public static void EnsureLoadedAndApply()
        {
            EnsureLoaded();
            ApplyCurrentSettings();
        }

        public static void CycleGraphicsPreset()
        {
            EnsureLoaded();
            int next = ((int)_preset + 1) % 3;
            SetGraphicsPreset((GraphicsPreset)next);
        }

        public static void SetGraphicsPreset(GraphicsPreset preset)
        {
            EnsureLoaded();
            _preset = preset;
            PlayerPrefs.SetInt(PresetPrefKey, (int)_preset);
            PlayerPrefs.Save();
            ApplyCurrentSettings();
            OnGraphicsChanged?.Invoke();
        }

        public static void CycleFrameRateMode()
        {
            EnsureLoaded();
            int next = ((int)_fpsMode + 1) % 4;
            SetFrameRateMode((FrameRateMode)next);
        }

        public static void SetFrameRateMode(FrameRateMode mode)
        {
            EnsureLoaded();
            _fpsMode = mode;
            PlayerPrefs.SetInt(FpsPrefKey, (int)_fpsMode);
            PlayerPrefs.Save();
            ApplyFrameRate();
            OnGraphicsChanged?.Invoke();
        }

        public static string GetPresetLabel()
        {
            switch (CurrentPreset)
            {
                case GraphicsPreset.Low: return "GRAPHICS: LOW (MAX FPS)";
                case GraphicsPreset.Medium: return "GRAPHICS: MEDIUM";
                default: return "GRAPHICS: HIGH";
            }
        }

        public static string GetFrameRateLabel()
        {
            switch (CurrentFrameRateMode)
            {
                case FrameRateMode.Cap60: return "FPS LIMIT: 60 FPS";
                case FrameRateMode.Cap120: return "FPS LIMIT: 120 FPS";
                case FrameRateMode.Unlimited: return "FPS LIMIT: UNLIMITED";
                default: return "FPS LIMIT: VSYNC";
            }
        }

        public static void ApplyCurrentSettings()
        {
            EnsureLoaded();

            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;

            switch (_preset)
            {
                case GraphicsPreset.Low:
                    if (urp != null)
                    {
                        urp.renderScale = 0.80f;
                        urp.msaaSampleCount = 1;
                        urp.shadowDistance = 55f;
                    }
                    QualitySettings.lodBias = 0.85f;
                    QualitySettings.globalTextureMipmapLimit = 1;
                    TrackVisibilityCuller.DistanceScale = 0.65f;
                    SideMirrorController.QualityStepInterval = 0.048f;
                    break;

                case GraphicsPreset.Medium:
                    if (urp != null)
                    {
                        urp.renderScale = 0.90f;
                        urp.msaaSampleCount = 2;
                        urp.shadowDistance = 80f;
                    }
                    QualitySettings.lodBias = 1.15f;
                    QualitySettings.globalTextureMipmapLimit = 0;
                    TrackVisibilityCuller.DistanceScale = 0.85f;
                    SideMirrorController.QualityStepInterval = 0.024f;
                    break;

                case GraphicsPreset.High:
                default:
                    if (urp != null)
                    {
                        urp.renderScale = 1.00f;
                        urp.msaaSampleCount = 2;
                        urp.shadowDistance = 105f;
                    }
                    QualitySettings.lodBias = 1.50f;
                    QualitySettings.globalTextureMipmapLimit = 0;
                    TrackVisibilityCuller.DistanceScale = 1.00f;
                    SideMirrorController.QualityStepInterval = 0.016f;
                    break;
            }

            ApplyFrameRate();
        }

        private static void ApplyFrameRate()
        {
            switch (_fpsMode)
            {
                case FrameRateMode.Cap60:
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = 60;
                    break;
                case FrameRateMode.Cap120:
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = 120;
                    break;
                case FrameRateMode.Unlimited:
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = -1;
                    break;
                case FrameRateMode.VSync:
                default:
                    QualitySettings.vSyncCount = 1;
                    Application.targetFrameRate = -1;
                    break;
            }
        }
    }
}
