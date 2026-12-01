using System.Collections.Generic;
using UnityEngine;

namespace RacingGame
{
    /// <summary>
    /// Creates and caches URP-compatible materials, procedural textures, and UI sprites at runtime or in Editor.
    /// Guarantees no pink/missing shaders in Unity 6 URP.
    /// </summary>
    public static class MaterialLibrary
    {
        private static Shader _litShader;
        private static Shader _complexLitShader;
        private static Shader _unlitShader;
        private static Shader _particleShader;
        private static Sprite _whiteSprite;
        private static Mesh _quadMesh;
        private static Mesh _capsuleMesh;
        private static Mesh _chevronArrowMesh;
        private static Mesh _exhaustFlameMesh;
        private static Mesh _lightConeMesh;
        private static Texture2D _flakeNormalMap;
        private static Texture2D _carbonAlbedoTex;
        private static Texture2D _carbonNormalTex;
        private static Texture2D _flameGradientTex;
        private static Texture2D _lightConeTex;

        // Cached static procedural track materials (eliminates redundant texture baking & VRAM leaks on track switch!)
        private static Material _cachedRoadMat;
        private static Material _cachedCurbMat;
        private static Material _cachedGrassMat;
        private static Material _cachedGravelShoulderMat;
        private static Material _cachedCityGroundMat;
        private static readonly Dictionary<int, Material> _cachedCheckerMats = new Dictionary<int, Material>();

        public static Mesh QuadMesh
        {
            get
            {
                if (_quadMesh == null)
                {
                    var tmp = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    _quadMesh = tmp.GetComponent<MeshFilter>().sharedMesh;
                    Object.DestroyImmediate(tmp);
                }
                return _quadMesh;
            }
        }

        public static Mesh CapsuleMesh
        {
            get
            {
                if (_capsuleMesh == null)
                {
                    var tmp = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                    _capsuleMesh = tmp.GetComponent<MeshFilter>().sharedMesh;
                    Object.DestroyImmediate(tmp);
                }
                return _capsuleMesh;
            }
        }

        /// <summary>
        /// Razor-sharp 3D flat chevron arrow mesh lying in XZ plane pointing toward +Z (zero background quad).
        /// </summary>
        public static Mesh ChevronArrowMesh
        {
            get
            {
                if (_chevronArrowMesh == null)
                {
                    float halfW = 1.85f;
                    float tipFrontZ = 0.98f;
                    float tipBackZ = 0.20f;
                    float wingFrontZ = -0.18f;
                    float wingBackZ = -0.96f;

                    var mesh = new Mesh { name = "BoostChevronArrowMesh" };
                    mesh.vertices = new Vector3[]
                    {
                        new Vector3(-halfW, 0f, wingFrontZ), // 0: front-left wing
                        new Vector3(    0f, 0f, tipFrontZ),  // 1: front center apex
                        new Vector3( halfW, 0f, wingFrontZ), // 2: front-right wing
                        new Vector3( halfW, 0f, wingBackZ),  // 3: back-right wing
                        new Vector3(    0f, 0f, tipBackZ),   // 4: back center notch
                        new Vector3(-halfW, 0f, wingBackZ),  // 5: back-left wing
                    };
                    mesh.uv = new Vector2[]
                    {
                        new Vector2(0f, 1f),
                        new Vector2(0.5f, 1f),
                        new Vector2(1f, 1f),
                        new Vector2(1f, 0f),
                        new Vector2(0.5f, 0f),
                        new Vector2(0f, 0f),
                    };
                    // Clockwise when viewed from +Y so normals point straight +Y up
                    mesh.triangles = new int[]
                    {
                        5, 0, 1,
                        5, 1, 4,
                        4, 1, 2,
                        4, 2, 3
                    };
                    mesh.RecalculateNormals();
                    mesh.RecalculateBounds();
                    _chevronArrowMesh = mesh;
                }
                return _chevronArrowMesh;
            }
        }

        /// <summary>
        /// Tapered hollow cone mesh pointing along -Z (rearward from exhaust pipe) with V=0 at pipe exit and V=1 at tip.
        /// Eliminates solid "glowing pill" flames in favor of realistic sharp translucent exhaust cones!
        /// </summary>
        public static Mesh ExhaustFlameMesh
        {
            get
            {
                if (_exhaustFlameMesh == null)
                {
                    int segs = 12;
                    int rings = 5;
                    var verts = new Vector3[(segs + 1) * rings];
                    var uvs = new Vector2[(segs + 1) * rings];
                    var tris = new int[segs * (rings - 1) * 6];

                    float[] zStops = { 0.00f, -0.14f, -0.40f, -0.74f, -1.00f };
                    float[] rStops = { 0.55f,  1.00f,  0.76f,  0.34f,  0.02f };

                    int vIdx = 0;
                    for (int r = 0; r < rings; r++)
                    {
                        float v = r / (float)(rings - 1);
                        for (int s = 0; s <= segs; s++)
                        {
                            float u = s / (float)segs;
                            float ang = u * Mathf.PI * 2f;
                            verts[vIdx] = new Vector3(Mathf.Cos(ang) * rStops[r], Mathf.Sin(ang) * rStops[r], zStops[r]);
                            uvs[vIdx] = new Vector2(u, v);
                            vIdx++;
                        }
                    }

                    int tIdx = 0;
                    int stride = segs + 1;
                    for (int r = 0; r < rings - 1; r++)
                    {
                        for (int s = 0; s < segs; s++)
                        {
                            int a = r * stride + s;
                            int b = a + 1;
                            int c = (r + 1) * stride + s;
                            int d = c + 1;
                            tris[tIdx++] = a; tris[tIdx++] = c; tris[tIdx++] = b;
                            tris[tIdx++] = b; tris[tIdx++] = c; tris[tIdx++] = d;
                        }
                    }

                    var m = new Mesh { name = "ExhaustFlameConeMesh" };
                    m.vertices = verts;
                    m.uv = uvs;
                    m.triangles = tris;
                    m.RecalculateNormals();
                    m.RecalculateBounds();
                    _exhaustFlameMesh = m;
                }
                return _exhaustFlameMesh;
            }
        }

        /// <summary>
        /// Open forward-expanding light beam cone (+Z) for soft volumetric nighttime headlight cones.
        /// </summary>
        public static Mesh LightConeMesh
        {
            get
            {
                if (_lightConeMesh == null)
                {
                    int segs = 16;
                    var verts = new Vector3[(segs + 1) * 2];
                    var uvs = new Vector2[(segs + 1) * 2];
                    var tris = new int[segs * 6];

                    for (int s = 0; s <= segs; s++)
                    {
                        float u = s / (float)segs;
                        float ang = u * Mathf.PI * 2f;
                        float cx = Mathf.Cos(ang);
                        float sy = Mathf.Sin(ang);
                        verts[s] = new Vector3(cx * 0.14f, sy * 0.11f, 0f);
                        uvs[s] = new Vector2(u, 0f);
                        verts[segs + 1 + s] = new Vector3(cx * 2.15f, sy * 1.15f, 1f);
                        uvs[segs + 1 + s] = new Vector2(u, 1f);
                    }

                    int tIdx = 0;
                    int stride = segs + 1;
                    for (int s = 0; s < segs; s++)
                    {
                        int a = s;
                        int b = s + 1;
                        int c = stride + s;
                        int d = stride + s + 1;
                        tris[tIdx++] = a; tris[tIdx++] = b; tris[tIdx++] = c;
                        tris[tIdx++] = b; tris[tIdx++] = d; tris[tIdx++] = c;
                    }

                    var m = new Mesh { name = "HeadlightVolumetricConeMesh" };
                    m.vertices = verts;
                    m.uv = uvs;
                    m.triangles = tris;
                    m.RecalculateNormals();
                    m.RecalculateBounds();
                    _lightConeMesh = m;
                }
                return _lightConeMesh;
            }
        }

        /// <summary>
        /// Additive translucent gradient material for realistic tapered exhaust & backfire flames.
        /// </summary>
        public static Material CreateExhaustFlameMaterial(Color tint)
        {
            if (_flameGradientTex == null)
            {
                int w = 64, h = 128;
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                for (int y = 0; y < h; y++)
                {
                    float v = y / (float)(h - 1); // 0 = pipe exit, 1 = tip
                    float fadeIn = SmoothStep01(0.0f, 0.08f, v);
                    float fadeOut = Mathf.Pow(1f - v, 1.65f);
                    float hotCore = Mathf.Pow(1f - v, 3.2f);
                    for (int x = 0; x < w; x++)
                    {
                        float u = x / (float)(w - 1);
                        float streak = 0.80f + 0.20f * Mathf.Sin(u * Mathf.PI * 12f + v * 6f);
                        float a = Mathf.Clamp01(fadeIn * fadeOut * streak * 0.92f);
                        Color c = Color.Lerp(new Color(1f, 0.78f, 0.55f, a), new Color(1f, 1f, 1f, a), hotCore);
                        tex.SetPixel(x, y, c);
                    }
                }
                tex.Apply();
                _flameGradientTex = tex;
            }

            var mat = new Material(ParticleShader);
            ConfigureAdditiveSurface(mat);
            SetBaseColor(mat, tint);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", _flameGradientTex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", _flameGradientTex);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
            return mat;
        }

        /// <summary>
        /// Ultra-soft additive volumetric beam cone material for nighttime BMW headlights.
        /// </summary>
        public static Material CreateVolumetricLightConeMaterial(Color tint)
        {
            if (_lightConeTex == null)
            {
                int w = 32, h = 128;
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                for (int y = 0; y < h; y++)
                {
                    float v = y / (float)(h - 1);
                    float fadeIn = SmoothStep01(0.0f, 0.06f, v);
                    float fadeOut = Mathf.Pow(1f - v, 2.2f);
                    float a = fadeIn * fadeOut;
                    for (int x = 0; x < w; x++)
                    {
                        tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                    }
                }
                tex.Apply();
                _lightConeTex = tex;
            }

            var mat = new Material(ParticleShader);
            ConfigureAdditiveSurface(mat);
            SetBaseColor(mat, tint);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", _lightConeTex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", _lightConeTex);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
            return mat;
        }

        private static void ConfigureAdditiveSurface(Material mat)
        {
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 2f); // Additive
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = 3020;
        }

        /// <summary>
        /// Adjusts cached PBR asphalt specular sheen slightly upward during Night races for lush streetlamp & taillight reflections.
        /// </summary>
        public static void SetRoadNightSheen(float nightFactor)
        {
            if (_cachedRoadMat == null) return;
            float smooth = Mathf.Lerp(0.42f, 0.66f, Mathf.Clamp01(nightFactor));
            if (_cachedRoadMat.HasProperty("_Smoothness")) _cachedRoadMat.SetFloat("_Smoothness", smooth);
            if (_cachedRoadMat.HasProperty("_Glossiness")) _cachedRoadMat.SetFloat("_Glossiness", smooth);
        }

        private static float ValueNoise2D(float x, float y, int seed)
        {
            int xi = Mathf.FloorToInt(x);
            int yi = Mathf.FloorToInt(y);
            float fx = x - xi;
            float fy = y - yi;
            float u = fx * fx * (3f - 2f * fx);
            float v = fy * fy * (3f - 2f * fy);

            float a = Hash01(xi, yi, seed);
            float b = Hash01(xi + 1, yi, seed);
            float c = Hash01(xi, yi + 1, seed);
            float d = Hash01(xi + 1, yi + 1, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, u), Mathf.Lerp(c, d, u), v);
        }

        private static float Hash01(int x, int y, int seed)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263 + seed * 1442695041;
                h = (h ^ (h >> 13)) * 1274126177;
                h ^= h >> 16;
                return (h & 0x7FFFFFFF) / 2147483647f;
            }
        }

        private static float TileableFbm(float u, float v, int freq, int octaves, int seed)
        {
            float sum = 0f;
            float amp = 0.5f;
            float norm = 0f;
            int f = freq;
            for (int o = 0; o < octaves; o++)
            {
                float x = u * f;
                float y = v * f;
                int x0 = Mathf.FloorToInt(x) % f;
                int y0 = Mathf.FloorToInt(y) % f;
                if (x0 < 0) x0 += f;
                if (y0 < 0) y0 += f;
                int x1 = (x0 + 1) % f;
                int y1 = (y0 + 1) % f;
                float fx = x - Mathf.Floor(x);
                float fy = y - Mathf.Floor(y);
                float su = fx * fx * (3f - 2f * fx);
                float sv = fy * fy * (3f - 2f * fy);

                float n00 = Hash01(x0, y0, seed + o * 31);
                float n10 = Hash01(x1, y0, seed + o * 31);
                float n01 = Hash01(x0, y1, seed + o * 31);
                float n11 = Hash01(x1, y1, seed + o * 31);
                float val = Mathf.Lerp(Mathf.Lerp(n00, n10, su), Mathf.Lerp(n01, n11, su), sv);
                sum += val * amp;
                norm += amp;
                amp *= 0.5f;
                f *= 2;
            }
            return sum / Mathf.Max(0.001f, norm);
        }

        private static Texture2D BuildNormalMapFromHeight(float[] heights, int w, int h, float strength)
        {
            var nrm = new Texture2D(w, h, TextureFormat.RGBA32, true, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 6
            };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                int ym = (y - 1 + h) % h;
                int yp = (y + 1) % h;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    int xm = (x - 1 + w) % w;
                    int xp = (x + 1) % w;
                    float dx = (heights[row + xp] - heights[row + xm]) * strength;
                    float dy = (heights[yp * w + x] - heights[ym * w + x]) * strength;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    px[row + x] = new Color32(
                        (byte)Mathf.Clamp((n.x * 0.5f + 0.5f) * 255f, 0f, 255f),
                        (byte)Mathf.Clamp((n.y * 0.5f + 0.5f) * 255f, 0f, 255f),
                        (byte)Mathf.Clamp((n.z * 0.5f + 0.5f) * 255f, 0f, 255f),
                        255);
                }
            }
            nrm.SetPixels32(px);
            nrm.Apply(true, false);
            return nrm;
        }

        public static Shader ComplexLitShader
        {
            get
            {
                if (_complexLitShader == null)
                {
                    _complexLitShader = Shader.Find("Universal Render Pipeline/Complex Lit");
                    if (_complexLitShader == null) _complexLitShader = LitShader;
                }
                return _complexLitShader;
            }
        }

        public static Shader LitShader
        {
            get
            {
                if (_litShader == null)
                {
                    _litShader = Shader.Find("Universal Render Pipeline/Lit");
                    if (_litShader == null) _litShader = Shader.Find("Universal Render Pipeline/Simple Lit");
                    if (_litShader == null) _litShader = Shader.Find("Standard");
                    if (_litShader == null)
                    {
                        var temp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        _litShader = temp.GetComponent<Renderer>().sharedMaterial.shader;
                        Object.DestroyImmediate(temp);
                    }
                }
                return _litShader;
            }
        }

        public static Shader UnlitShader
        {
            get
            {
                if (_unlitShader == null)
                {
                    _unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
                    if (_unlitShader == null) _unlitShader = Shader.Find("Unlit/Color");
                    if (_unlitShader == null) _unlitShader = LitShader;
                }
                return _unlitShader;
            }
        }

        public static Shader ParticleShader
        {
            get
            {
                if (_particleShader == null)
                {
                    _particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
                    if (_particleShader == null) _particleShader = Shader.Find("Particles/Standard Unlit");
                    if (_particleShader == null) _particleShader = UnlitShader;
                }
                return _particleShader;
            }
        }

        public static Sprite WhiteSprite
        {
            get
            {
                if (_whiteSprite == null)
                {
                    var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
                    var pixels = new Color[16];
                    for (int i = 0; i < 16; i++) pixels[i] = Color.white;
                    tex.SetPixels(pixels);
                    tex.Apply();
                    _whiteSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
                }
                return _whiteSprite;
            }
        }

        public static Material CreateLit(Color color, float metallic = 0.0f, float smoothness = 0.4f, Color? emission = null)
        {
            var mat = new Material(LitShader);
            mat.enableInstancing = true;
            SetBaseColor(mat, color);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);

            if (emission.HasValue)
            {
                mat.EnableKeyword("_EMISSION");
                if (mat.HasProperty("_EmissionColor"))
                    mat.SetColor("_EmissionColor", emission.Value);
            }
            return mat;
        }

        public static Material CreateEmissive(Color baseColor, Color emissionColor, float smoothness = 0.5f)
        {
            return CreateLit(baseColor, 0.1f, smoothness, emissionColor);
        }

        public static Material CreateTransparentUnlit(Color color, Texture2D tex = null)
        {
            var mat = new Material(ParticleShader);
            ConfigureTransparentSurface(mat);
            SetBaseColor(mat, color);
            if (tex != null)
            {
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            }
            return mat;
        }

        private static void SetBaseColor(Material mat, Color color)
        {
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        }

        private static void ConfigureTransparentSurface(Material mat)
        {
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f); // Transparent
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);     // Alpha
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = 3000;
        }

        /// <summary>
        /// High-detail 512x512 PBR Asphalt Road Material with Albedo, Tangent-Space Aggregate Normal Map,
        /// Metallic/Smoothness tire-track wear sheen, subtle tar crack seams, and weathered racing lane markings.
        /// </summary>
        public static Material CreateRoadMaterial()
        {
            if (_cachedRoadMat != null) return _cachedRoadMat;

            const int w = 512;
            const int h = 512;
            var albedo = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8
            };
            var glossTex = new Texture2D(w, h, TextureFormat.RGBA32, true, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };

            var albedoPx = new Color32[w * h];
            var glossPx = new Color32[w * h];
            var heights = new float[w * h];

            for (int y = 0; y < h; y++)
            {
                float v = y / (float)h;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)w;

                    float macro = TileableFbm(u, v, 6, 3, 42);
                    float fine = Hash01(x, y, 77);
                    float pebble = TileableFbm(u, v, 32, 2, 131);

                    // Realistic tire-rubber track lanes (darker matte rubber + subtly polished specular sheen)
                    float wearL = Mathf.Exp(-Mathf.Pow((u - 0.27f) * 8.5f, 2f));
                    float wearR = Mathf.Exp(-Mathf.Pow((u - 0.73f) * 8.5f, 2f));
                    float wear = Mathf.Clamp01(wearL + wearR);

                    // Subtle tar repair seam curving gently along the road
                    float tarCurve = 0.5f + Mathf.Sin(v * Mathf.PI * 2f) * 0.14f + (macro - 0.5f) * 0.08f;
                    float tarSeam = Mathf.Exp(-Mathf.Pow((u - tarCurve) * 145f, 2f)) * 0.45f;

                    float baseVal = 0.145f + (macro - 0.5f) * 0.055f + (pebble - 0.5f) * 0.040f + (fine - 0.5f) * 0.025f
                                    - wear * 0.038f - tarSeam * 0.08f;
                    baseVal = Mathf.Clamp(baseVal, 0.045f, 0.30f);

                    Color c = new Color(baseVal, baseVal + 0.003f, baseVal + 0.008f, 1f);
                    float smooth = Mathf.Clamp01(0.24f + wear * 0.24f + tarSeam * 0.45f + (macro - 0.5f) * 0.12f);
                    float hVal = pebble * 0.65f + fine * 0.35f - tarSeam * 0.25f;

                    // Crisp slightly weathered white outer edge lines
                    float paintWear = 0.86f + 0.14f * pebble;
                    if ((u > 0.036f && u < 0.060f) || (u > 0.940f && u < 0.964f))
                    {
                        float paintMask = SmoothStep01(0.035f, 0.039f, u) * (1f - SmoothStep01(0.057f, 0.061f, u))
                                        + SmoothStep01(0.939f, 0.943f, u) * (1f - SmoothStep01(0.961f, 0.965f, u));
                        c = Color.Lerp(c, new Color(0.88f * paintWear, 0.89f * paintWear, 0.91f * paintWear, 1f), Mathf.Clamp01(paintMask) * 0.92f);
                        smooth = Mathf.Lerp(smooth, 0.46f, Mathf.Clamp01(paintMask));
                    }
                    // Dashed warm-yellow road centerline
                    else if (Mathf.Abs(u - 0.5f) < 0.0135f && v < 0.44f)
                    {
                        float mask = (1f - SmoothStep01(0.010f, 0.0135f, Mathf.Abs(u - 0.5f)))
                                   * SmoothStep01(0.01f, 0.03f, v) * (1f - SmoothStep01(0.41f, 0.44f, v));
                        c = Color.Lerp(c, new Color(0.92f * paintWear, 0.78f * paintWear, 0.24f * paintWear, 1f), mask * 0.90f);
                        smooth = Mathf.Lerp(smooth, 0.44f, mask);
                    }

                    albedoPx[row + x] = (Color32)c;
                    byte smByte = (byte)Mathf.Clamp(smooth * 255f, 0f, 255f);
                    glossPx[row + x] = new Color32(12, 12, 12, smByte);
                    heights[row + x] = hVal;
                }
            }

            albedo.SetPixels32(albedoPx);
            albedo.Apply(true, false);
            glossTex.SetPixels32(glossPx);
            glossTex.Apply(true, false);
            Texture2D normalMap = BuildNormalMapFromHeight(heights, w, h, 2.8f);

            var mat = CreateLit(Color.white, 0.04f, 0.44f);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", albedo);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", albedo);
            if (mat.HasProperty("_MetallicGlossMap"))
            {
                mat.SetTexture("_MetallicGlossMap", glossTex);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            if (mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", normalMap);
                mat.SetFloat("_BumpScale", 0.75f);
                mat.EnableKeyword("_NORMALMAP");
            }
            _cachedRoadMat = mat;
            return mat;
        }

        /// <summary>
        /// Alternating red & white racing rumble strip material.
        /// </summary>
        public static Material CreateCurbMaterial()
        {
            if (_cachedCurbMat != null) return _cachedCurbMat;

            int w = 64;
            int h = 64;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;

            for (int y = 0; y < h; y++)
            {
                bool isRed = y < h / 2;
                Color col = isRed ? new Color(0.85f, 0.14f, 0.16f) : new Color(0.95f, 0.95f, 0.96f);
                for (int x = 0; x < w; x++)
                {
                    tex.SetPixel(x, y, col);
                }
            }
            tex.Apply();

            var mat = CreateLit(Color.white, 0.0f, 0.25f);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            _cachedCurbMat = mat;
            return mat;
        }

        /// <summary>
        /// Checkered black & white start/finish line material.
        /// </summary>
        public static Material CreateCheckerMaterial(int tilesX = 12, int tilesY = 2)
        {
            int key = (tilesX << 16) ^ tilesY;
            if (_cachedCheckerMats.TryGetValue(key, out Material cached) && cached != null)
                return cached;

            int w = 256;
            int h = 64;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Point;

            for (int y = 0; y < h; y++)
            {
                int cy = (y * tilesY) / h;
                for (int x = 0; x < w; x++)
                {
                    int cx = (x * tilesX) / w;
                    bool white = ((cx + cy) % 2) == 0;
                    tex.SetPixel(x, y, white ? new Color(0.96f, 0.96f, 0.96f) : new Color(0.08f, 0.08f, 0.1f));
                }
            }
            tex.Apply();

            var mat = CreateLit(Color.white, 0.05f, 0.3f);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            _cachedCheckerMats[key] = mat;
            return mat;
        }

        /// <summary>
        /// Organic 512x512 PBR Alpine Meadow Grass & Earth Material with multi-octave variation and Normal Map
        /// (eliminates synthetic repeating bright-green lawn stripes across hills & valleys!).
        /// </summary>
        public static Material CreateGrassMaterial()
        {
            if (_cachedGrassMat != null) return _cachedGrassMat;

            const int w = 512;
            const int h = 512;
            var albedo = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 6
            };
            var px = new Color32[w * h];
            var heights = new float[w * h];

            Color deepMeadow = new Color(0.13f, 0.26f, 0.10f, 1f);
            Color sunlitGrass = new Color(0.24f, 0.36f, 0.14f, 1f);
            Color drySoil = new Color(0.26f, 0.23f, 0.15f, 1f);

            for (int y = 0; y < h; y++)
            {
                float v = y / (float)h;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)w;
                    float macro = TileableFbm(u, v, 4, 4, 101);
                    float tufts = TileableFbm(u, v, 24, 3, 211);
                    float blades = Hash01(x, y, 307);

                    Color c = Color.Lerp(deepMeadow, sunlitGrass, Mathf.Clamp01(macro * 1.15f));
                    float soilMask = SmoothStep01(0.64f, 0.86f, 1f - macro) * 0.42f;
                    c = Color.Lerp(c, drySoil, soilMask);

                    float microTint = (tufts - 0.5f) * 0.08f + (blades - 0.5f) * 0.04f;
                    c.r = Mathf.Clamp01(c.r + microTint);
                    c.g = Mathf.Clamp01(c.g + microTint * 1.15f);
                    c.b = Mathf.Clamp01(c.b + microTint * 0.7f);

                    px[row + x] = (Color32)c;
                    heights[row + x] = tufts * 0.70f + blades * 0.30f;
                }
            }
            albedo.SetPixels32(px);
            albedo.Apply(true, false);
            Texture2D normalMap = BuildNormalMapFromHeight(heights, w, h, 3.2f);

            var mat = CreateLit(Color.white, 0.0f, 0.14f);
            if (mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", albedo);
                mat.SetTextureScale("_BaseMap", new Vector2(3.5f, 3.5f));
            }
            if (mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", albedo);
                mat.SetTextureScale("_MainTex", new Vector2(3.5f, 3.5f));
            }
            if (mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", normalMap);
                mat.SetFloat("_BumpScale", 0.85f);
                mat.EnableKeyword("_NORMALMAP");
            }
            _cachedGrassMat = mat;
            return mat;
        }

        /// <summary>
        /// PBR Gravel & Compacted Earth Shoulder Material bridging curbs smoothly into alpine grass.
        /// </summary>
        public static Material CreateGravelShoulderMaterial()
        {
            if (_cachedGravelShoulderMat != null) return _cachedGravelShoulderMat;

            const int w = 256;
            const int h = 256;
            var albedo = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 6
            };
            var px = new Color32[w * h];
            var heights = new float[w * h];

            for (int y = 0; y < h; y++)
            {
                float v = y / (float)h;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)w;
                    float dirt = TileableFbm(u, v, 8, 3, 503);
                    float stones = TileableFbm(u, v, 36, 2, 607);
                    float grit = Hash01(x, y, 709);

                    Color c = Color.Lerp(
                        new Color(0.24f, 0.22f, 0.18f, 1f),
                        new Color(0.38f, 0.35f, 0.29f, 1f),
                        Mathf.Clamp01(dirt * 0.65f + stones * 0.35f));
                    float g = (grit - 0.5f) * 0.08f;
                    c.r = Mathf.Clamp01(c.r + g);
                    c.g = Mathf.Clamp01(c.g + g);
                    c.b = Mathf.Clamp01(c.b + g * 0.9f);

                    px[row + x] = (Color32)c;
                    heights[row + x] = stones * 0.65f + grit * 0.35f;
                }
            }
            albedo.SetPixels32(px);
            albedo.Apply(true, false);
            Texture2D normalMap = BuildNormalMapFromHeight(heights, w, h, 3.6f);

            var mat = CreateLit(Color.white, 0.0f, 0.15f);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", albedo);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", albedo);
            if (mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", normalMap);
                mat.SetFloat("_BumpScale", 0.95f);
                mat.EnableKeyword("_NORMALMAP");
            }
            _cachedGravelShoulderMat = mat;
            return mat;
        }

        /// <summary>
        /// High-detail 512x512 PBR Urban Concrete & Sidewalk Slab Material with Normal Map for Metro City.
        /// </summary>
        public static Material CreateCityGroundMaterial()
        {
            if (_cachedCityGroundMat != null) return _cachedCityGroundMat;

            const int w = 512;
            const int h = 512;
            var albedo = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 6
            };
            var px = new Color32[w * h];
            var heights = new float[w * h];

            for (int y = 0; y < h; y++)
            {
                float vf = y / (float)h;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float uf = x / (float)w;
                    bool seam = (x % 64 <= 1) || (y % 64 <= 1);
                    float grime = TileableFbm(uf, vf, 6, 3, 404);
                    float grain = Hash01(x, y, 419);

                    float lum = seam ? 0.11f : (0.19f + (grime - 0.5f) * 0.075f + (grain - 0.5f) * 0.03f);
                    px[row + x] = (Color32)new Color(lum, lum + 0.005f, lum + 0.012f, 1f);
                    heights[row + x] = seam ? 0.10f : (0.65f + grime * 0.20f + grain * 0.15f);
                }
            }
            albedo.SetPixels32(px);
            albedo.Apply(true, false);
            Texture2D normalMap = BuildNormalMapFromHeight(heights, w, h, 2.6f);

            var mat = CreateLit(Color.white, 0.04f, 0.26f);
            if (mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", albedo);
                mat.SetTextureScale("_BaseMap", new Vector2(6f, 6f));
            }
            if (mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", albedo);
                mat.SetTextureScale("_MainTex", new Vector2(6f, 6f));
            }
            if (mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", normalMap);
                mat.SetFloat("_BumpScale", 0.72f);
                mat.EnableKeyword("_NORMALMAP");
            }
            _cachedCityGroundMat = mat;
            return mat;
        }

        /// <summary>
        /// Subtle micro-flake tangent-space normal map for sunlit automotive metallic paint sparkle.
        /// </summary>
        public static Texture2D GetMetallicFlakeNormalMap()
        {
            if (_flakeNormalMap != null) return _flakeNormalMap;

            int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, true);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            var rng = new System.Random(2025);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // Gentle random metallic flake tilt around neutral tangent normal (0.5, 0.5, 1.0)
                    float nx = 0.5f + ((float)rng.NextDouble() - 0.5f) * 0.14f;
                    float ny = 0.5f + ((float)rng.NextDouble() - 0.5f) * 0.14f;
                    tex.SetPixel(x, y, new Color(nx, ny, 0.99f, 1f));
                }
            }
            tex.Apply();
            _flakeNormalMap = tex;
            return _flakeNormalMap;
        }

        /// <summary>
        /// Procedural 2x2 twill carbon-fiber weave albedo + normal maps for roofs, diffusers, and aero.
        /// </summary>
        public static void GetCarbonFiberTextures(out Texture2D albedo, out Texture2D normal)
        {
            if (_carbonAlbedoTex != null && _carbonNormalTex != null)
            {
                albedo = _carbonAlbedoTex;
                normal = _carbonNormalTex;
                return;
            }

            int size = 64;
            var colTex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            colTex.wrapMode = TextureWrapMode.Repeat;
            var nrmTex = new Texture2D(size, size, TextureFormat.RGBA32, true, true);
            nrmTex.wrapMode = TextureWrapMode.Repeat;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // 2x2 diagonal twill carbon weave pattern
                    int cellX = (x / 8) % 4;
                    int cellY = (y / 8) % 4;
                    bool horizStrand = ((cellX + cellY) % 4) < 2;

                    float localU = (x % 8) / 8f;
                    float localV = (y % 8) / 8f;
                    float arch = horizStrand
                        ? Mathf.Sin(localU * Mathf.PI)
                        : Mathf.Sin(localV * Mathf.PI);

                    float shade = horizStrand ? (0.07f + arch * 0.075f) : (0.045f + arch * 0.055f);
                    colTex.SetPixel(x, y, new Color(shade, shade + 0.004f, shade + 0.009f, 1f));

                    float dx = horizStrand ? Mathf.Cos(localU * Mathf.PI) * 0.22f : 0f;
                    float dy = horizStrand ? 0f : Mathf.Cos(localV * Mathf.PI) * 0.22f;
                    nrmTex.SetPixel(x, y, new Color(0.5f + dx, 0.5f + dy, 0.95f, 1f));
                }
            }

            colTex.Apply();
            nrmTex.Apply();
            _carbonAlbedoTex = colTex;
            _carbonNormalTex = nrmTex;

            albedo = _carbonAlbedoTex;
            normal = _carbonNormalTex;
        }

        /// <summary>
        /// Soft rounded-rectangle under-car ground contact AO shadow material.
        /// Eliminates floating appearance under tires and bumpers.
        /// </summary>
        public static Material CreateUnderCarShadowMaterial()
        {
            int w = 128;
            int h = 256;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;

            for (int y = 0; y < h; y++)
            {
                float ny = ((float)y / (h - 1)) * 2f - 1f; // -1..1
                for (int x = 0; x < w; x++)
                {
                    float nx = ((float)x / (w - 1)) * 2f - 1f; // -1..1
                    // Soft superellipse (rounded rectangle matching a car footprint)
                    float dx = Mathf.Max(0f, Mathf.Abs(nx) - 0.52f) / 0.48f;
                    float dy = Mathf.Max(0f, Mathf.Abs(ny) - 0.68f) / 0.32f;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Pow(Mathf.Clamp01(1f - dist), 1.85f) * 0.72f;
                    tex.SetPixel(x, y, new Color(0.01f, 0.015f, 0.025f, alpha));
                }
            }
            tex.Apply();

            return CreateTransparentUnlit(Color.white, tex);
        }

        /// <summary>
        /// Soft circular gradient texture for tire smoke particles.
        /// </summary>
        public static Texture2D CreateSoftCircleTexture()
        {
            int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float center = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - center) / center;
                    float dy = (y - center) / center;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a;
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            return tex;
        }

        private static float SmoothStep01(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / Mathf.Max(0.0001f, edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Solid glowing neon cyan material for the 3D chevron boost arrow meshes (zero background box).
        /// </summary>
        public static Material CreateBoostArrowMaterial()
        {
            var mat = CreateEmissive(
                new Color(0.28f, 0.96f, 1.0f, 1f),
                new Color(0.24f, 1.65f, 2.0f, 1f),
                0.75f);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
            return mat;
        }

        /// <summary>
        /// Transparent 3-chevron glowing cyan boost pad material (zero dark blue background).
        /// </summary>
        public static Material CreateBoostPadMaterial()
        {
            int w = 256;
            int h = 512;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            float[] tipVs = { 0.34f, 0.63f, 0.92f };

            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    float d = Mathf.Abs(u - 0.5f);

                    float bestDist = 10f;
                    float bestCenterHL = 0f;
                    for (int a = 0; a < tipVs.Length; a++)
                    {
                        float frontV = tipVs[a] - d * 0.42f;
                        float backV = frontV - 0.115f;

                        float outFront = Mathf.Max(0f, v - frontV);
                        float outBack = Mathf.Max(0f, backV - v);
                        float outSide = Mathf.Max(0f, d - 0.43f);
                        float distOut = Mathf.Sqrt(outFront * outFront + outBack * outBack + outSide * outSide);
                        if (distOut < bestDist)
                        {
                            bestDist = distOut;
                            bestCenterHL = Mathf.Clamp01(1f - Mathf.Abs((v - (frontV + backV) * 0.5f) / 0.06f));
                        }
                    }

                    float coreMask = 1f - SmoothStep01(0.0f, 0.010f, bestDist);
                    float haloMask = (1f - SmoothStep01(0.0f, 0.032f, bestDist)) * 0.42f;
                    float alpha = Mathf.Clamp01(Mathf.Max(coreMask, haloMask));

                    if (alpha <= 0.004f)
                    {
                        tex.SetPixel(x, y, new Color(0f, 0f, 0f, 0f));
                    }
                    else
                    {
                        Color col = Color.Lerp(
                            new Color(0.06f, 0.88f, 1.0f, alpha),
                            new Color(0.68f, 0.99f, 1.0f, alpha),
                            coreMask * (0.35f + 0.45f * bestCenterHL));
                        col.a = alpha;
                        tex.SetPixel(x, y, col);
                    }
                }
            }
            tex.Apply();

            var mat = CreateTransparentUnlit(new Color(0.25f, 1.0f, 1.0f, 1f), tex);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
            return mat;
        }
    }
}
