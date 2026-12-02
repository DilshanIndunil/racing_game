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
        private Transform _cloudDomeTransform;
        private Material _cloudDomeMat;
        private Material _starDomeMat;
        private float _cloudScroll;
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
            _cloudScroll += dt * 0.0018f;
            if (_cloudDomeTransform != null)
            {
                _cloudDomeTransform.Rotate(Vector3.up, dt * 0.22f, Space.World);
            }
            // Update sun, skybox, clouds, fog & trilight ambient smoothly on GPU without stalling main thread via DynamicGI!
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

            EnsureCloudAndStarDomes();
        }

        /// <summary>
        /// Builds a lightweight high-altitude procedural FBM cloud canopy + night starfield dome so the sky
        /// and glossy BMW Clear-Coat paint reflections display dramatic realistic clouds & stars instead of a blank gradient!
        /// </summary>
        private void EnsureCloudAndStarDomes()
        {
            if (_cloudDomeTransform != null) return;

            var domeRoot = new GameObject("AtmosphericCloudDome");
            domeRoot.transform.SetParent(transform, false);
            domeRoot.transform.position = new Vector3(0f, -60f, 0f);
            _cloudDomeTransform = domeRoot.transform;

            Mesh hemiMesh = BuildSkyHemisphereMesh(24, 10, 3200f);

            // Cloud canopy texture (soft FBM cumulus wisps fading seamlessly to transparent at horizon)
            const int cw = 256;
            const int ch = 128;
            var cloudTex = new Texture2D(cw, ch, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var cpx = new Color32[cw * ch];
            for (int y = 0; y < ch; y++)
            {
                float v = y / (float)(ch - 1); // 0 = horizon, 1 = zenith
                float horizonFade = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((v - 0.08f) / 0.24f));
                float zenithFade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((v - 0.88f) / 0.12f)) * 0.25f;
                int row = y * cw;
                for (int x = 0; x < cw; x++)
                {
                    float u = x / (float)cw;
                    float n1 = CloudFbm(u * 6f, v * 4.5f, 17);
                    float n2 = CloudFbm(u * 14f + 3.1f, v * 10f + 1.7f, 53);
                    float density = Mathf.Clamp01(((n1 * 0.72f + n2 * 0.28f) - 0.44f) / 0.34f);
                    density = density * density * (3f - 2f * density);
                    float lit = Mathf.Clamp01(0.74f + n2 * 0.28f);
                    float alpha = density * horizonFade * zenithFade * 0.86f;
                    cpx[row + x] = (Color32)new Color(lit, lit, lit, alpha);
                }
            }
            cloudTex.SetPixels32(cpx);
            cloudTex.Apply();

            _cloudDomeMat = MaterialLibrary.CreateTransparentUnlit(Color.white, cloudTex);
            if (_cloudDomeMat.HasProperty("_Cull")) _cloudDomeMat.SetFloat("_Cull", 0f);
            _cloudDomeMat.renderQueue = 1950;

            var cloudGo = new GameObject("CloudLayer");
            cloudGo.transform.SetParent(domeRoot.transform, false);
            var cmf = cloudGo.AddComponent<MeshFilter>();
            cmf.sharedMesh = hemiMesh;
            var cmr = cloudGo.AddComponent<MeshRenderer>();
            cmr.sharedMaterial = _cloudDomeMat;
            cmr.shadowCastingMode = ShadowCastingMode.Off;
            cmr.receiveShadows = false;

            // Crisp starfield layer visible cleanly only at Night
            var starTex = new Texture2D(256, 128, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var spx = new Color32[256 * 128];
            var rng = new System.Random(9001);
            for (int i = 0; i < 420; i++)
            {
                int sx = rng.Next(0, 256);
                int sy = rng.Next(24, 126);
                byte b = (byte)rng.Next(150, 255);
                spx[sy * 256 + sx] = new Color32(b, b, 255, b);
            }
            starTex.SetPixels32(spx);
            starTex.Apply();

            _starDomeMat = MaterialLibrary.CreateTransparentUnlit(new Color(0.85f, 0.92f, 1f, 0f), starTex);
            if (_starDomeMat.HasProperty("_Cull")) _starDomeMat.SetFloat("_Cull", 0f);
            _starDomeMat.renderQueue = 1940;

            var starGo = new GameObject("StarLayer");
            starGo.transform.SetParent(domeRoot.transform, false);
            starGo.transform.localScale = Vector3.one * 1.04f;
            var smf = starGo.AddComponent<MeshFilter>();
            smf.sharedMesh = hemiMesh;
            var smr = starGo.AddComponent<MeshRenderer>();
            smr.sharedMaterial = _starDomeMat;
            smr.shadowCastingMode = ShadowCastingMode.Off;
            smr.receiveShadows = false;
        }

        private static Mesh BuildSkyHemisphereMesh(int segs, int rings, float radius)
        {
            var verts = new Vector3[(segs + 1) * (rings + 1)];
            var uvs = new Vector2[verts.Length];
            var tris = new int[segs * rings * 6];

            int v = 0;
            for (int r = 0; r <= rings; r++)
            {
                float vf = r / (float)rings;
                float elev = vf * Mathf.PI * 0.49f;
                float y = Mathf.Sin(elev) * radius * 0.55f;
                float ringR = Mathf.Cos(elev) * radius;
                for (int s = 0; s <= segs; s++)
                {
                    float uf = s / (float)segs;
                    float ang = uf * Mathf.PI * 2f;
                    verts[v] = new Vector3(Mathf.Cos(ang) * ringR, y, Mathf.Sin(ang) * ringR);
                    uvs[v] = new Vector2(uf * 2f, vf);
                    v++;
                }
            }

            int t = 0;
            int stride = segs + 1;
            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < segs; s++)
                {
                    int a = r * stride + s;
                    int b = a + 1;
                    int c = (r + 1) * stride + s;
                    int d = c + 1;
                    // Inside-facing winding
                    tris[t++] = a; tris[t++] = b; tris[t++] = c;
                    tris[t++] = b; tris[t++] = d; tris[t++] = c;
                }
            }

            var mesh = new Mesh { name = "ProceduralSkyHemisphere" };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        private static float CloudFbm(float x, float y, int seed)
        {
            float sum = 0f, amp = 0.5f, norm = 0f;
            for (int o = 0; o < 4; o++)
            {
                int xi = Mathf.FloorToInt(x);
                int yi = Mathf.FloorToInt(y);
                float fx = x - xi;
                float fy = y - yi;
                float su = fx * fx * (3f - 2f * fx);
                float sv = fy * fy * (3f - 2f * fy);
                float n00 = CloudHash(xi, yi, seed + o * 19);
                float n10 = CloudHash(xi + 1, yi, seed + o * 19);
                float n01 = CloudHash(xi, yi + 1, seed + o * 19);
                float n11 = CloudHash(xi + 1, yi + 1, seed + o * 19);
                sum += Mathf.Lerp(Mathf.Lerp(n00, n10, su), Mathf.Lerp(n01, n11, su), sv) * amp;
                norm += amp;
                x *= 2f;
                y *= 2f;
                amp *= 0.5f;
            }
            return sum / norm;
        }

        private static float CloudHash(int x, int y, int seed)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263 + seed * 1442695041;
                h = (h ^ (h >> 13)) * 1274126177;
                h ^= h >> 16;
                return (h & 0x7FFFFFFF) / 2147483647f;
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

            // Sun / Moon directional orientation & neutral-faithful daylight color (zero amber wash over provided models!)
            float pitch = wDay * 48f + wSunset * 12f + wNight * 38f;
            float yaw = 136f + c * 95f;
            if (_sun != null)
            {
                _sun.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
                _sun.color =
                    new Color(1.00f, 0.99f, 0.98f) * wDay +
                    new Color(1.00f, 0.62f, 0.36f) * wSunset +
                    new Color(0.54f, 0.68f, 1.00f) * wNight;
                _sun.intensity = wDay * 1.95f + wSunset * 1.55f + wNight * 0.68f;
                _sun.shadowStrength = wDay * 0.72f + wSunset * 0.74f + wNight * 0.58f;
            }

            // Ambient trilight — bright natural outdoor bounce keeps foliage greens, wood & stone true to source
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor =
                new Color(0.68f, 0.75f, 0.85f) * wDay +
                new Color(0.56f, 0.36f, 0.42f) * wSunset +
                new Color(0.19f, 0.25f, 0.42f) * wNight;
            RenderSettings.ambientEquatorColor =
                new Color(0.62f, 0.64f, 0.66f) * wDay +
                new Color(0.50f, 0.34f, 0.32f) * wSunset +
                new Color(0.13f, 0.16f, 0.26f) * wNight;
            RenderSettings.ambientGroundColor =
                new Color(0.38f, 0.40f, 0.38f) * wDay +
                new Color(0.20f, 0.16f, 0.17f) * wSunset +
                new Color(0.08f, 0.09f, 0.14f) * wNight;

            RenderSettings.reflectionIntensity = wDay * 1.25f + wSunset * 1.18f + wNight * 0.95f;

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

            // Update animated atmospheric cloud canopy tint, night starfield, and subtle night road reflection sheen!
            if (_cloudDomeMat != null)
            {
                Color cloudTint =
                    new Color(0.98f, 0.99f, 1.00f, 0.88f) * wDay +
                    new Color(1.00f, 0.62f, 0.38f, 0.92f) * wSunset +
                    new Color(0.16f, 0.22f, 0.38f, 0.46f) * wNight;
                if (_cloudDomeMat.HasProperty(BaseColorProp)) _cloudDomeMat.SetColor(BaseColorProp, cloudTint);
                if (_cloudDomeMat.HasProperty(ColorProp)) _cloudDomeMat.SetColor(ColorProp, cloudTint);
            }
            if (_starDomeMat != null)
            {
                float starAlpha = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((wNight - 0.35f) / 0.45f));
                Color starCol = new Color(0.86f, 0.93f, 1.0f, starAlpha);
                if (_starDomeMat.HasProperty(BaseColorProp)) _starDomeMat.SetColor(BaseColorProp, starCol);
                if (_starDomeMat.HasProperty(ColorProp)) _starDomeMat.SetColor(ColorProp, starCol);
            }
            MaterialLibrary.SetRoadNightSheen(wNight);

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
