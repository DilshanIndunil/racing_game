using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace RacingGame
{
    /// <summary>
    /// Ultra-lightweight live rear-view side mirror controller for First-Person Cockpit View.
    /// Renders Left & Right wing mirrors into small RenderTextures using staggered alternating frames
    /// (1 tiny render/frame, zero post-processing, zero shadows, zero MSAA) and stays 100% idle in 3rd-person!
    /// </summary>
    public class SideMirrorController : MonoBehaviour
    {
        private const int MirrorWidth = 256;
        private const int MirrorHeight = 144;
        /// <summary>
        /// Dynamic step interval driven by GraphicsQualitySettings (High=0.016s ~30Hz, Medium=0.024s, Low=0.048s).
        /// </summary>
        public static float QualityStepInterval = 0.016f;

        private Camera _leftCam;
        private Camera _rightCam;
        private Camera _centerCam;
        private RenderTexture _leftRT;
        private RenderTexture _rightRT;
        private RenderTexture _centerRT;
        private Material _leftMat;
        private Material _rightMat;
        private Material _centerMat;
        private GameObject _mirrorsVisualRoot;
        private bool _active;
        private int _frameToggle;
        private float _renderTimer;

        public bool IsActive => _active;

        public void Initialize(
            Camera leftCam,
            Camera rightCam,
            Renderer leftGlassRenderer,
            Renderer rightGlassRenderer,
            GameObject mirrorsVisualRoot,
            Camera centerCam = null,
            Renderer centerGlassRenderer = null)
        {
            _leftCam = leftCam;
            _rightCam = rightCam;
            _centerCam = centerCam;
            _mirrorsVisualRoot = mirrorsVisualRoot;

            _leftRT = CreateMirrorRT("SideMirrorRT_Left", MirrorWidth, MirrorHeight);
            _rightRT = CreateMirrorRT("SideMirrorRT_Right", MirrorWidth, MirrorHeight);

            ConfigureMirrorCamera(_leftCam, _leftRT, 52f);
            ConfigureMirrorCamera(_rightCam, _rightRT, 52f);

            _leftMat = ApplyMirrorMaterial(leftGlassRenderer, _leftRT);
            _rightMat = ApplyMirrorMaterial(rightGlassRenderer, _rightRT);

            if (_centerCam != null && centerGlassRenderer != null)
            {
                _centerRT = CreateMirrorRT("CenterMirrorRT", 256, 96);
                ConfigureMirrorCamera(_centerCam, _centerRT, 46f);
                _centerMat = ApplyMirrorMaterial(centerGlassRenderer, _centerRT);
            }

            SetActive(false);
        }

        public void SetActive(bool active)
        {
            _active = active;
            if (_mirrorsVisualRoot != null && _mirrorsVisualRoot.activeSelf != active)
                _mirrorsVisualRoot.SetActive(active);

            if (active)
            {
                // Prime all mirrors immediately on entering First-Person so none start black
                RenderMirrorSafe(_leftCam);
                RenderMirrorSafe(_rightCam);
                RenderMirrorSafe(_centerCam);
                _renderTimer = QualityStepInterval;
            }
        }

        private void LateUpdate()
        {
            if (!_active) return;

            _renderTimer -= Time.deltaTime;
            if (_renderTimer > 0f) return;
            _renderTimer = QualityStepInterval;

            // Round-robin stagger across Left -> Right -> Center (always max 1 tiny mirror render per step!)
            int count = _centerCam != null ? 3 : 2;
            int slot = _frameToggle % count;
            _frameToggle++;
            if (slot == 0)
                RenderMirrorSafe(_leftCam);
            else if (slot == 1)
                RenderMirrorSafe(_rightCam);
            else
                RenderMirrorSafe(_centerCam);
        }

        private static void RenderMirrorSafe(Camera cam)
        {
            if (cam == null || !cam.gameObject.activeInHierarchy) return;
            cam.Render();
        }

        private static RenderTexture CreateMirrorRT(string rtName, int width, int height)
        {
            var rt = new RenderTexture(width, height, 16, RenderTextureFormat.Default)
            {
                name = rtName,
                antiAliasing = 1,
                useMipMap = false,
                autoGenerateMips = false,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            rt.Create();
            return rt;
        }

        private static void ConfigureMirrorCamera(Camera cam, RenderTexture rt, float fov)
        {
            if (cam == null) return;

            cam.enabled = false; // Manual throttled Render() only — zero cost when inactive!
            cam.targetTexture = rt;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.fieldOfView = fov;
            cam.nearClipPlane = 0.25f;
            cam.farClipPlane = 280f;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            cam.depth = -10f;
            cam.cullingMask = ~(1 << 5); // Exclude UI layer from mirror reflections

            // Aggressive per-layer distance culling inside the tiny side mirrors for max FPS
            float[] cull = new float[32];
            int nearLayer = TrackGenerator.ResolveSceneryLayer("SceneryNear", TrackGenerator.DefaultNearLayer);
            int treeLayer = TrackGenerator.ResolveSceneryLayer("SceneryTrees", TrackGenerator.DefaultTreeLayer);
            int bldgLayer = TrackGenerator.ResolveSceneryLayer("SceneryBuildings", TrackGenerator.DefaultBuildingLayer);
            cull[nearLayer] = 120f;
            cull[treeLayer] = 180f;
            cull[bldgLayer] = 280f;
            cam.layerCullDistances = cull;
            cam.layerCullSpherical = true;

            // Strip heavy URP passes (no post-processing, no shadows, no opaque/depth copy!)
            var urp = cam.GetUniversalAdditionalCameraData();
            if (urp != null)
            {
                urp.renderPostProcessing = false;
                urp.renderShadows = false;
                urp.requiresColorOption = CameraOverrideOption.Off;
                urp.requiresDepthOption = CameraOverrideOption.Off;
                urp.antialiasing = AntialiasingMode.None;
            }
        }

        private static Material ApplyMirrorMaterial(Renderer glassRenderer, RenderTexture rt)
        {
            if (glassRenderer == null || rt == null) return null;

            var mat = new Material(MaterialLibrary.UnlitShader);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", rt);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", rt);
            // Crisp slight cool automotive mirror glass tint
            Color mirrorTint = new Color(0.95f, 0.98f, 1.00f, 1f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", mirrorTint);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", mirrorTint);

            // Horizontally flip UV so cars passing on the left/right reflect identically to a real mirror!
            Vector2 flipScale = new Vector2(-1f, 1f);
            Vector2 flipOffset = new Vector2(1f, 0f);
            if (mat.HasProperty("_BaseMap"))
            {
                mat.SetTextureScale("_BaseMap", flipScale);
                mat.SetTextureOffset("_BaseMap", flipOffset);
            }
            if (mat.HasProperty("_MainTex"))
            {
                mat.SetTextureScale("_MainTex", flipScale);
                mat.SetTextureOffset("_MainTex", flipOffset);
            }

            glassRenderer.sharedMaterial = mat;
            glassRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            glassRenderer.receiveShadows = false;
            return mat;
        }

        private void OnDestroy()
        {
            if (_leftCam != null) _leftCam.targetTexture = null;
            if (_rightCam != null) _rightCam.targetTexture = null;
            if (_centerCam != null) _centerCam.targetTexture = null;

            if (_leftRT != null)
            {
                _leftRT.Release();
                Destroy(_leftRT);
                _leftRT = null;
            }
            if (_rightRT != null)
            {
                _rightRT.Release();
                Destroy(_rightRT);
                _rightRT = null;
            }
            if (_centerRT != null)
            {
                _centerRT.Release();
                Destroy(_centerRT);
                _centerRT = null;
            }
            if (_leftMat != null)
            {
                Destroy(_leftMat);
                _leftMat = null;
            }
            if (_rightMat != null)
            {
                Destroy(_rightMat);
                _rightMat = null;
            }
            if (_centerMat != null)
            {
                Destroy(_centerMat);
                _centerMat = null;
            }
        }
    }
}
