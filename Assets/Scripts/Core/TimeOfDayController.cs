using UnityEngine;
using UnityEngine.Rendering;

namespace RacingGame
{
    /// <summary>
    /// Automatically selects and dynamically advances Time of Day (Day -> Sunset -> Night -> Day)
    /// with zero manual UI controls. Matches each track's signature atmosphere on load, slowly shifts
    /// along the solar cycle while racing, and rotates lighting automatically across consecutive races.
    /// </summary>
    public class TimeOfDayController : MonoBehaviour
    {
        public enum AutoLightingPhase
        {
            Daylight = 0,
            Sunset = 1,
            Night = 2
        }

        public static float NightFactor { get; private set; }
        public static float SunsetFactor { get; private set; }
        public static AutoLightingPhase CurrentPhase { get; private set; } = AutoLightingPhase.Daylight;

        [Header("Automatic Progression")]
        [Range(0f, 1f)]
        [SerializeField] private float _cycle01 = 0.22f; // 0.22 = Crisp Day, 0.54 = Fiery Sunset, 0.85 = Neon Night
        [SerializeField] private float _raceCycleSpeedPerSecond = 0.00085f; // Smooth gradual transition during multi-lap races

        private Light _sun;
        private Material _skyMat;
        private TrackGenerator _trackGen;
        private float _giRefreshTimer;
        private int _consecutiveRacesOnTrack;
        private TrackTheme _activeTheme = TrackTheme.MountainValley;
        private float _fogMaxScale = 1.0f;

        private static readonly int BaseColorProp = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorProp = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorProp = Shader.PropertyToID("_EmissionColor");

        public void Initialize(TrackGenerator trackGen)
        {
            _trackGen = trackGen;
            EnsureSunAndSkybox();
            OnTrackSelected(trackGen != null ? trackGen.CurrentTheme : TrackTheme.MountainValley);
        }

        public void SyncTrackBindings(TrackGenerator trackGen)
        {
            _trackGen = trackGen;
            ComputeTrackFogScale();
            ApplyLightingImmediate();
        }

        public void OnTrackSelected(TrackTheme theme)
        {
            _activeTheme = theme;
            _consecutiveRacesOnTrack = 0;
            _cycle01 = GetSignatureCycleForTrack(theme);
            ComputeTrackFogScale();
            ApplyLightingImmediate();
        }

        /// <summary>
        /// Automatically rotates Time of Day when racing again on the same track so every session feels fresh.
        /// First race on any track uses that track's signature Time of Day.
        /// </summary>
        public void OnRaceStarted(bool replaySameTrack)
        {
            if (replaySameTrack && _consecutiveRacesOnTrack > 0)
            {
                // Auto-cycle Day (0.22) -> Sunset (0.54) -> Night (0.85) -> Day
                int phaseIdx = ((int)PhaseFromCycle(_cycle01) + 1) % 3;
                _cycle01 = CycleForPhase((AutoLightingPhase)phaseIdx);
            }
            _consecutiveRacesOnTrack++;
            ApplyLightingImmediate();
        }

        public void TickRacingCycle(float dt)
        {
            if (dt <= 0f) return;

            _cycle01 = Mathf.Repeat(_cycle01 + _raceCycleSpeedPerSecond * dt, 1f);
            // Update sun, skybox, fog & trilight ambient smoothly on GPU without stalling main thread via DynamicGI!
            UpdateAtmosphere(updateGI: false);
        }

        public void ApplyLightingImmediate()
        {
            EnsureSunAndSkybox();
            UpdateAtmosphere(updateGI: true);
        }

        public static float GetSignatureCycleForTrack(TrackTheme theme)
        {
            switch (theme)
            {
                case TrackTheme.MetroCity:
                    return 0.85f; // Automatic Cyber Midnight Night in Downtown City!
                case TrackTheme.HybridCircuit:
                    return 0.54f; // Automatic Fiery Golden Sunset on Skyline Mountain GP!
                case TrackTheme.MountainValley:
                default:
                    return 0.22f; // Automatic Crisp Alpine Daylight in Mountain Valley!
            }
        }

        private static AutoLightingPhase PhaseFromCycle(float c)
        {
            if (c < 0.42f) return AutoLightingPhase.Daylight;
            if (c < 0.72f) return AutoLightingPhase.Sunset;
            return AutoLightingPhase.Night;
        }

        private static float CycleForPhase(AutoLightingPhase phase)
        {
            switch (phase)
            {
                case AutoLightingPhase.Sunset: return 0.54f;
                case AutoLightingPhase.Night: return 0.85f;
                default: return 0.22f;
            }
        }

        private void ComputeTrackFogScale()
        {
            if (_trackGen == null || _trackGen.Spline == null || _trackGen.Spline.Samples == null || _trackGen.Spline.Samples.Length == 0)
            {
                _fogMaxScale = 1.45f;
                return;
            }

            float len = _trackGen.Spline.TotalLength;
            _fogMaxScale = Mathf.Clamp(len / 1150f, 1.0f, 2.2f);
        }

        private void EnsureSunAndSkybox()
        {
            if (_sun == null)
            {
                var lights = FindObjectsByType<Light>();
                for (int i = 0; i < lights.Length; i++)
                {
                    if (lights[i] != null && lights[i].type == LightType.Directional)
                    {
                        _sun = lights[i];
                        break;
                    }
                }
            }

            if (_sun == null)
            {
                var sunGo = new GameObject("Directional Light");
                _sun = sunGo.AddComponent<Light>();
                _sun.type = LightType.Directional;
            }

            _sun.shadows = LightShadows.Soft;
            RenderSettings.sun = _sun;

            if (_skyMat == null)
            {
                if (RenderSettings.skybox != null && RenderSettings.skybox.shader != null &&
                    RenderSettings.skybox.shader.name == "Skybox/Procedural")
                {
                    _skyMat = RenderSettings.skybox;
                }
                else
                {
                    Shader skyShader = Shader.Find("Skybox/Procedural");
                    if (skyShader != null)
                    {
                        _skyMat = new Material(skyShader);
                        RenderSettings.skybox = _skyMat;
                    }
                }
            }
        }

        private void UpdateAtmosphere(bool updateGI)
        {
            EnsureSunAndSkybox();
            float c = Mathf.Repeat(_cycle01, 1f);

            // Keyframe stops along [0..1]:
            // 0.00 / 1.00 = Cool Blue Pre-Dawn Transition
            // 0.22        = Bright Crisp Daylight
            // 0.54        = Fiery Golden-Amber Sunset
            // 0.85        = Cyber Indigo Moonlight Night

            // Derive smooth blending weights for Day, Sunset, and Night
            float wDay = EvaluateBell(c, 0.22f, 0.26f);
            float wSunset = EvaluateBell(c, 0.54f, 0.22f);
            float wNight = EvaluateBell(c, 0.85f, 0.25f) + EvaluateBell(c, -0.15f, 0.20f) * 0.6f;

            float wSum = Mathf.Max(0.001f, wDay + wSunset + wNight);
            wDay /= wSum;
            wSunset /= wSum;
            wNight /= wSum;

            NightFactor = Mathf.Clamp01(wNight);
            SunsetFactor = Mathf.Clamp01(wSunset);
            CurrentPhase = PhaseFromCycle(c);

            // Sun / Moon directional orientation & color
            float pitch = wDay * 36f + wSunset * 10f + wNight * 38f;
            float yaw = 136f + c * 95f;
            if (_sun != null)
            {
                _sun.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
                _sun.color =
                    new Color(1.00f, 0.94f, 0.84f) * wDay +
                    new Color(1.00f, 0.54f, 0.26f) * wSunset +
                    new Color(0.54f, 0.68f, 1.00f) * wNight;
                _sun.intensity = wDay * 2.05f + wSunset * 1.55f + wNight * 0.68f;
                _sun.shadowStrength = wDay * 0.86f + wSunset * 0.82f + wNight * 0.62f;
            }

            // Ambient trilight
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor =
                new Color(0.52f, 0.64f, 0.84f) * wDay +
                new Color(0.50f, 0.30f, 0.38f) * wSunset +
                new Color(0.19f, 0.25f, 0.42f) * wNight;
            RenderSettings.ambientEquatorColor =
                new Color(0.42f, 0.44f, 0.48f) * wDay +
                new Color(0.46f, 0.26f, 0.24f) * wSunset +
                new Color(0.13f, 0.16f, 0.26f) * wNight;
            RenderSettings.ambientGroundColor =
                new Color(0.16f, 0.17f, 0.19f) * wDay +
                new Color(0.14f, 0.10f, 0.12f) * wSunset +
                new Color(0.06f, 0.07f, 0.12f) * wNight;

            RenderSettings.reflectionIntensity = wDay * 1.35f + wSunset * 1.25f + wNight * 0.95f;

            // Fog scales cleanly to circuit distance so expanded mountains & skyline stay crisp
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor =
                new Color(0.66f, 0.78f, 0.90f) * wDay +
                new Color(0.62f, 0.40f, 0.36f) * wSunset +
                new Color(0.06f, 0.09f, 0.17f) * wNight;
            RenderSettings.fogStartDistance = (wDay * 340f + wSunset * 280f + wNight * 220f) * _fogMaxScale;
            RenderSettings.fogEndDistance = (wDay * 1550f + wSunset * 1450f + wNight * 1300f) * _fogMaxScale;

            // Skybox/Procedural shader parameters
            if (_skyMat != null)
            {
                if (_skyMat.HasProperty("_SunSize"))
                    _skyMat.SetFloat("_SunSize", wDay * 0.045f + wSunset * 0.065f + wNight * 0.018f);
                if (_skyMat.HasProperty("_SunSizeConvergence"))
                    _skyMat.SetFloat("_SunSizeConvergence", wDay * 6.0f + wSunset * 4.5f + wNight * 9.0f);
                if (_skyMat.HasProperty("_AtmosphereThickness"))
                    _skyMat.SetFloat("_AtmosphereThickness", wDay * 1.05f + wSunset * 2.25f + wNight * 0.42f);
                if (_skyMat.HasProperty("_SkyTint"))
                {
                    Color skyTint =
                        new Color(0.42f, 0.56f, 0.78f) * wDay +
                        new Color(0.70f, 0.34f, 0.40f) * wSunset +
                        new Color(0.10f, 0.16f, 0.32f) * wNight;
                    _skyMat.SetColor("_SkyTint", skyTint);
                }
                if (_skyMat.HasProperty("_GroundColor"))
                {
                    Color gCol =
                        new Color(0.24f, 0.27f, 0.25f) * wDay +
                        new Color(0.22f, 0.16f, 0.15f) * wSunset +
                        new Color(0.05f, 0.06f, 0.10f) * wNight;
                    _skyMat.SetColor("_GroundColor", gCol);
                }
                if (_skyMat.HasProperty("_Exposure"))
                    _skyMat.SetFloat("_Exposure", wDay * 1.22f + wSunset * 0.96f + wNight * 0.38f);
            }

            // Trackside streetlamps illuminate pools on road automatically during Sunset & Night!
            if (_trackGen != null)
            {
                float lampActiveBlend = Mathf.Clamp01(wSunset * 0.48f + wNight * 1.0f);
                _trackGen.SetTrackLampsBrightness(lampActiveBlend);
            }

            if (updateGI)
            {
                DynamicGI.UpdateEnvironment();
            }
        }

        private static float EvaluateBell(float x, float center, float width)
        {
            float d = Mathf.DeltaAngle(x * 360f, center * 360f) / 360f;
            float norm = d / Mathf.Max(0.01f, width);
            return Mathf.Exp(-norm * norm * 2.6f);
        }

        public static int GetBaseColorProp() => BaseColorProp;
        public static int GetColorProp() => ColorProp;
        public static int GetEmissionColorProp() => EmissionColorProp;
    }
}
