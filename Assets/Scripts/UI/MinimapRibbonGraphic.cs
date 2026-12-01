using UnityEngine;
using UnityEngine.UI;

namespace RacingGame
{
    /// <summary>
    /// Live anti-aliased floating GPS mini-map road renderer (Racing Master / Forza style).
    /// Renders a bold pure-white road line with a crisp dark charcoal outline directly onto a
    /// standard Unity RawImage (zero background circle, zero outer blue ring) with smooth radial
    /// edge tapering and feathered transparency.
    /// </summary>
    [RequireComponent(typeof(RawImage))]
    public class MinimapRibbonGraphic : MonoBehaviour
    {
        public float ViewRadiusMeters = 255f;
        public float PivotOffsetNormY = -0.20f; // Shifts player marker slightly below center so more road shows ahead
        public float OutlineHalfWidthTex = 6.0f; // In texture pixels (~14.8 UI px total width on 236px widget)
        public float CoreWidthRatio = 0.74f;     // Pure white core occupies 74% of width (~11 UI px crisp white line, subtle dark rim)

        private const int TexSize = 192;
        private const int PixelCount = TexSize * TexSize;
        private const float MaxNormDist = 1.65f;
        private const float MaxNormDistSq = MaxNormDist * MaxNormDist;

        private RawImage _rawImage;
        private RectTransform _rectTransform;
        private Texture2D _texture;

        // Pre-allocated buffers (zero per-frame GC allocations)
        private Color32[] _pixels;
        private float[] _minNormDistSq;
        private int[] _touchedIndices;
        private int _touchedCount;

        // Pre-baked radial LUTs (computed once)
        private float[] _radialFadeLut;
        private float[] _invOuterRadiusLut;
        private bool _lutsInitialized;

        // Projected spline scratch buffers
        private float[] _projX;
        private float[] _projY;

        private Vector3 _playerPos;
        private Vector2 _carFwd = Vector2.up;
        private Vector2 _carRight = Vector2.right;

        // Dirty tracking + 30 Hz redraw cap to skip redundant CPU rasterization & GPU Texture2D.Apply() uploads!
        private const float MinRedrawInterval = 0.033f;
        private bool _dirty = true;
        private TrackSpline _lastSpline;
        private int _lastSampleCount;
        private Vector3 _lastDrawnPos;
        private float _lastDrawnYaw;
        private float _nextRedrawTime;

        private static readonly Color32 TransparentPixel = new Color32(0, 0, 0, 0);

        private void Awake()
        {
            EnsureInitialized();
        }

        private void OnEnable()
        {
            EnsureInitialized();
            if (_rawImage != null && _texture != null && _rawImage.texture != _texture)
            {
                _rawImage.texture = _texture;
            }
            _dirty = true;
        }

        private void OnDestroy()
        {
            if (_texture != null)
            {
                Destroy(_texture);
                _texture = null;
            }
        }

        public void EnsureInitialized()
        {
            if (_rectTransform == null) _rectTransform = GetComponent<RectTransform>();
            if (_rawImage == null) _rawImage = GetComponent<RawImage>();

            if (_texture == null)
            {
                _texture = new Texture2D(TexSize, TexSize, TextureFormat.RGBA32, false)
                {
                    name = "FloatingMinimapRoadTex",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };

                _pixels = new Color32[PixelCount];
                _minNormDistSq = new float[PixelCount];
                _touchedIndices = new int[PixelCount];
                _touchedCount = 0;

                for (int i = 0; i < PixelCount; i++)
                {
                    _pixels[i] = TransparentPixel;
                    _minNormDistSq[i] = MaxNormDistSq;
                }

                _texture.SetPixels32(_pixels);
                _texture.Apply(false, false);

                if (_rawImage != null)
                {
                    _rawImage.texture = _texture;
                    _rawImage.color = Color.white;
                    _rawImage.raycastTarget = false;
                }
            }

            if (!_lutsInitialized)
            {
                BakeRadialLuts();
            }
        }

        private void BakeRadialLuts()
        {
            _radialFadeLut = new float[PixelCount];
            _invOuterRadiusLut = new float[PixelCount];

            float halfTex = TexSize * 0.5f;
            float invHalfTex = 1f / halfTex;
            float baseOuterR = Mathf.Max(2.5f, OutlineHalfWidthTex);

            for (int y = 0; y < TexSize; y++)
            {
                float ny = (y + 0.5f) * invHalfTex - 1f;
                int row = y * TexSize;
                for (int x = 0; x < TexSize; x++)
                {
                    float nx = (x + 0.5f) * invHalfTex - 1f;
                    float dist = Mathf.Sqrt(nx * nx + ny * ny);

                    // Smooth radial alpha fade into full transparency before hitting texture edges
                    float fade = 1f - SmoothStep01(0.60f, 0.97f, dist);
                    // Smooth taper toward the outer edges for sleek Racing Master distant curves
                    float taper = Mathf.Lerp(1.0f, 0.42f, SmoothStep01(0.50f, 0.97f, dist));

                    int idx = row + x;
                    _radialFadeLut[idx] = fade;
                    _invOuterRadiusLut[idx] = 1f / Mathf.Max(1.8f, baseOuterR * taper);
                }
            }

            _lutsInitialized = true;
        }

        public void Configure(float viewRadiusMeters, float pivotOffsetNormY, float outlineHalfWidthTex, float coreWidthRatio)
        {
            ViewRadiusMeters = viewRadiusMeters;
            PivotOffsetNormY = pivotOffsetNormY;
            OutlineHalfWidthTex = outlineHalfWidthTex;
            CoreWidthRatio = coreWidthRatio;
            EnsureInitialized();
            BakeRadialLuts();
            _dirty = true;
        }

        public void MarkDirty()
        {
            EnsureInitialized();
            _dirty = true;
        }

        public void UpdateTrackView(TrackSpline spline, Vector3 playerWorldPos, float playerYawDeg)
        {
            EnsureInitialized();

            _playerPos = playerWorldPos;

            float rad = playerYawDeg * Mathf.Deg2Rad;
            float s = Mathf.Sin(rad);
            float c = Mathf.Cos(rad);
            _carFwd = new Vector2(s, c);
            _carRight = new Vector2(c, -s);

            if (spline == null || spline.Samples == null || spline.Samples.Length < 4)
                return;

            // Skip redundant CPU/GPU rasterization when stationary OR throttle moving updates to ~30 Hz!
            int sampleCount = spline.Samples.Length;
            bool sameTrack = !_dirty && _lastSpline == spline && _lastSampleCount == sampleCount;
            if (sameTrack)
            {
                float movedSqr = (_playerPos - _lastDrawnPos).sqrMagnitude;
                float turnedDeg = Mathf.Abs(Mathf.DeltaAngle(playerYawDeg, _lastDrawnYaw));
                if (movedSqr < 0.04f && turnedDeg < 0.12f)
                    return;

                // Keep tiny corner GPS buttery smooth at ~30 Hz without uploading a 192x192 texture 120+ times/sec
                if (Time.unscaledTime < _nextRedrawTime && movedSqr < 64f)
                    return;
            }

            _nextRedrawTime = Time.unscaledTime + MinRedrawInterval;
            _dirty = false;
            _lastSpline = spline;
            _lastSampleCount = sampleCount;
            _lastDrawnPos = _playerPos;
            _lastDrawnYaw = playerYawDeg;

            // 1. Reset ONLY pixels touched on the previous frame (super fast, ~3,500 pixels)
            for (int i = 0; i < _touchedCount; i++)
            {
                int idx = _touchedIndices[i];
                _pixels[idx] = TransparentPixel;
                _minNormDistSq[idx] = MaxNormDistSq;
            }
            _touchedCount = 0;

            var samples = spline.Samples;
            int n = samples.Length;
            EnsureProjectionBuffers(n);

            float halfTex = TexSize * 0.5f;
            float invRadius = 1f / Mathf.Max(1f, ViewRadiusMeters);

            // 2. Project spline samples into heading-up texture pixel space
            int stride = (n >= 320 && (n & 1) == 0) ? 2 : 1;
            for (int i = 0; i < n; i += stride)
            {
                Vector3 wp = samples[i].Position;
                float dx = wp.x - _playerPos.x;
                float dz = wp.z - _playerPos.z;

                float nx = (dx * _carRight.x + dz * _carRight.y) * invRadius;
                float ny = (dx * _carFwd.x + dz * _carFwd.y) * invRadius + PivotOffsetNormY;

                _projX[i] = (nx + 1f) * halfTex - 0.5f;
                _projY[i] = (ny + 1f) * halfTex - 0.5f;
            }

            // 3. Rasterize exact normalized distance field for every visible road segment
            float padPx = OutlineHalfWidthTex * MaxNormDist + 1.5f;
            float minBound = -padPx;
            float maxBound = (TexSize - 1) + padPx;

            for (int i = 0; i < n; i += stride)
            {
                int next = (i + stride) % n;
                float ax = _projX[i];
                float ay = _projY[i];
                float bx = _projX[next];
                float by = _projY[next];

                // Fast frustum rejection for off-map track segments
                if ((ax < minBound && bx < minBound) || (ax > maxBound && bx > maxBound) ||
                    (ay < minBound && by < minBound) || (ay > maxBound && by > maxBound))
                {
                    continue;
                }

                int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ax, bx) - padPx));
                int maxX = Mathf.Min(TexSize - 1, Mathf.CeilToInt(Mathf.Max(ax, bx) + padPx));
                int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ay, by) - padPx));
                int maxY = Mathf.Min(TexSize - 1, Mathf.CeilToInt(Mathf.Max(ay, by) + padPx));

                float abx = bx - ax;
                float aby = by - ay;
                float abLenSq = abx * abx + aby * aby;
                float invAbLenSq = abLenSq > 0.0001f ? (1f / abLenSq) : 0f;

                for (int y = minY; y <= maxY; y++)
                {
                    int row = y * TexSize;
                    float vy = y - ay;

                    for (int x = minX; x <= maxX; x++)
                    {
                        int idx = row + x;
                        if (_radialFadeLut[idx] <= 0.004f) continue;

                        float vx = x - ax;
                        float t = (vx * abx + vy * aby) * invAbLenSq;
                        if (t < 0f) t = 0f;
                        else if (t > 1f) t = 1f;

                        float cx = vx - abx * t;
                        float cy = vy - aby * t;
                        float distSq = cx * cx + cy * cy;

                        float invR = _invOuterRadiusLut[idx];
                        float normDistSq = distSq * (invR * invR);

                        float prevDistSq = _minNormDistSq[idx];
                        if (normDistSq < prevDistSq)
                        {
                            if (prevDistSq >= MaxNormDistSq)
                            {
                                _touchedIndices[_touchedCount++] = idx;
                            }
                            _minNormDistSq[idx] = normDistSq;
                        }
                    }
                }
            }

            // 4. Shade ONLY touched pixels: bold pure-white core + crisp dark charcoal outline + smooth AA!
            float coreRatio = Mathf.Clamp(CoreWidthRatio, 0.45f, 0.85f);
            for (int k = 0; k < _touchedCount; k++)
            {
                int idx = _touchedIndices[k];
                float fade = _radialFadeLut[idx];
                float dNorm = Mathf.Sqrt(_minNormDistSq[idx]);

                // Pixel-accurate anti-aliasing step (~1.15 texels)
                float aa = 1.15f * _invOuterRadiusLut[idx];
                float outerAlpha = 1f - SmoothStep01(1.0f - aa * 0.25f, 1.0f + aa * 0.90f, dNorm);
                if (outerAlpha <= 0.004f) continue;

                float coreBlend = 1f - SmoothStep01(coreRatio - aa * 0.65f, coreRatio + aa * 0.35f, dNorm);

                // Subtle dark charcoal border (20, 24, 30) -> pure crisp white road line (255, 255, 255)
                byte r = (byte)Mathf.RoundToInt(20f + (255f - 20f) * coreBlend);
                byte g = (byte)Mathf.RoundToInt(24f + (255f - 24f) * coreBlend);
                byte b = (byte)Mathf.RoundToInt(30f + (255f - 30f) * coreBlend);
                float alpha = (0.72f + 0.28f * coreBlend) * outerAlpha * fade;

                _pixels[idx] = new Color32(r, g, b, (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255));
            }

            // 5. Crisp crimson start/finish line notch across sample 0 when inside view
            DrawStartFinishNotch(n, stride, coreRatio);

            // 6. Upload texture to GPU
            _texture.SetPixels32(_pixels);
            _texture.Apply(false, false);
        }

        private void DrawStartFinishNotch(int n, int stride, float coreRatio)
        {
            float sx = _projX[0];
            float sy = _projY[0];
            if (sx < 4f || sx > TexSize - 5f || sy < 4f || sy > TexSize - 5f)
                return;

            int sIdx = Mathf.RoundToInt(sy) * TexSize + Mathf.RoundToInt(sx);
            float centerFade = _radialFadeLut[sIdx];
            if (centerFade <= 0.05f) return;

            int prevIdx = (n - stride) % n;
            int nextIdx = stride % n;
            float tx = _projX[nextIdx] - _projX[prevIdx];
            float ty = _projY[nextIdx] - _projY[prevIdx];
            float tLen = Mathf.Sqrt(tx * tx + ty * ty);
            if (tLen < 0.001f) return;
            tx /= tLen;
            ty /= tLen;
            float rx = ty;
            float ry = -tx;

            float localOuterR = 1f / Mathf.Max(0.001f, _invOuterRadiusLut[sIdx]);
            float halfWidth = localOuterR * coreRatio + 0.6f;
            float halfThick = 1.65f;
            int box = Mathf.CeilToInt(halfWidth + 3f);

            int minX = Mathf.Max(0, Mathf.FloorToInt(sx - box));
            int maxX = Mathf.Min(TexSize - 1, Mathf.CeilToInt(sx + box));
            int minY = Mathf.Max(0, Mathf.FloorToInt(sy - box));
            int maxY = Mathf.Min(TexSize - 1, Mathf.CeilToInt(sy + box));

            for (int y = minY; y <= maxY; y++)
            {
                int row = y * TexSize;
                float dy = y - sy;
                for (int x = minX; x <= maxX; x++)
                {
                    float dx = x - sx;
                    float along = Mathf.Abs(dx * tx + dy * ty);
                    float across = Mathf.Abs(dx * rx + dy * ry);
                    if (along > halfThick + 0.8f || across > halfWidth + 0.8f) continue;

                    int idx = row + x;
                    float fade = _radialFadeLut[idx];
                    if (fade <= 0.01f) continue;

                    float mAlong = 1f - SmoothStep01(halfThick - 0.5f, halfThick + 0.7f, along);
                    float mAcross = 1f - SmoothStep01(halfWidth - 0.5f, halfWidth + 0.7f, across);
                    float m = mAlong * mAcross;
                    if (m <= 0.02f) continue;

                    if (_minNormDistSq[idx] >= MaxNormDistSq)
                    {
                        _touchedIndices[_touchedCount++] = idx;
                        _minNormDistSq[idx] = 0f;
                    }

                    Color32 existing = _pixels[idx];
                    float er = existing.r;
                    float eg = existing.g;
                    float eb = existing.b;
                    float ea = existing.a / 255f;

                    byte r = (byte)Mathf.RoundToInt(Mathf.Lerp(er, 245f, m));
                    byte g = (byte)Mathf.RoundToInt(Mathf.Lerp(eg, 42f, m));
                    byte b = (byte)Mathf.RoundToInt(Mathf.Lerp(eb, 62f, m));
                    float outA = Mathf.Max(ea, m * fade);

                    _pixels[idx] = new Color32(r, g, b, (byte)Mathf.Clamp(Mathf.RoundToInt(outA * 255f), 0, 255));
                }
            }
        }

        public Vector2 WorldToLocalPx(Vector3 worldPos, out float normalizedRadialDist)
        {
            if (_rectTransform == null) _rectTransform = GetComponent<RectTransform>();
            Rect r = _rectTransform != null ? _rectTransform.rect : new Rect(0, 0, 236f, 236f);
            float halfPx = Mathf.Min(r.width, r.height) * 0.5f;
            if (halfPx <= 1f) halfPx = 118f;

            float dx = worldPos.x - _playerPos.x;
            float dz = worldPos.z - _playerPos.z;

            // Project onto player-relative heading-up axes (+X right, +Y forward)
            float nx = (dx * _carRight.x + dz * _carRight.y) / Mathf.Max(1f, ViewRadiusMeters);
            float ny = (dx * _carFwd.x + dz * _carFwd.y) / Mathf.Max(1f, ViewRadiusMeters) + PivotOffsetNormY;

            normalizedRadialDist = Mathf.Sqrt(nx * nx + ny * ny);
            return new Vector2(nx * halfPx, ny * halfPx);
        }

        private void EnsureProjectionBuffers(int n)
        {
            if (_projX == null || _projX.Length != n)
            {
                _projX = new float[n];
                _projY = new float[n];
            }
        }

        public static float SmoothStep01(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / Mathf.Max(0.0001f, edge1 - edge0));
            return t * t * (3f - 2f * t);
        }
    }
}
