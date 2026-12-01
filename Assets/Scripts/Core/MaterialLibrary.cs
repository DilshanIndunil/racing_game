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
        private static Texture2D _flakeNormalMap;
        private static Texture2D _carbonAlbedoTex;
        private static Texture2D _carbonNormalTex;

        // Cached static procedural track materials (eliminates redundant texture baking & VRAM leaks on track switch!)
        private static Material _cachedRoadMat;
        private static Material _cachedCurbMat;
        private static Material _cachedGrassMat;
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
        /// Procedural asphalt road texture with fine grain, white edge lines, and dashed center stripe.
        /// </summary>
        public static Material CreateRoadMaterial()
        {
            if (_cachedRoadMat != null) return _cachedRoadMat;

            int w = 256;
            int h = 256;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.anisoLevel = 8;

            var rng = new System.Random(42);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float u = (float)x / w;
                    float v = (float)y / h;

                    float noise = ((float)rng.NextDouble() - 0.5f) * 0.045f;
                    // Tire wear tracks slightly darker around u = 0.27 and u = 0.73
                    float wearL = Mathf.Exp(-Mathf.Pow((u - 0.27f) * 9f, 2f)) * 0.035f;
                    float wearR = Mathf.Exp(-Mathf.Pow((u - 0.73f) * 9f, 2f)) * 0.035f;
                    float baseVal = 0.165f - wearL - wearR + noise;
                    Color c = new Color(baseVal, baseVal + 0.004f, baseVal + 0.01f, 1f);

                    // Solid white edge lines
                    if ((u > 0.035f && u < 0.06f) || (u > 0.94f && u < 0.965f))
                    {
                        c = new Color(0.92f, 0.93f, 0.95f, 1f);
                    }
                    // Dashed center line
                    else if (Mathf.Abs(u - 0.5f) < 0.014f && (v < 0.45f))
                    {
                        c = new Color(0.95f, 0.85f, 0.3f, 1f);
                    }

                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();

            var mat = CreateLit(Color.white, 0.05f, 0.22f);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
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
        /// Stylized grass terrain material with subtle lawn striping.
        /// </summary>
        public static Material CreateGrassMaterial()
        {
            if (_cachedGrassMat != null) return _cachedGrassMat;

            int w = 128;
            int h = 128;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Repeat;

            var rng = new System.Random(101);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    bool stripe = ((x / 32) % 2) == 0;
                    float n = ((float)rng.NextDouble() - 0.5f) * 0.04f;
                    Color baseCol = stripe
                        ? new Color(0.22f, 0.45f, 0.18f)
                        : new Color(0.19f, 0.40f, 0.16f);
                    tex.SetPixel(x, y, new Color(baseCol.r + n, baseCol.g + n, baseCol.b + n, 1f));
                }
            }
            tex.Apply();

            var mat = CreateLit(Color.white, 0.0f, 0.12f);
            if (mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", tex);
                mat.SetTextureScale("_BaseMap", new Vector2(80f, 80f));
            }
            if (mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", tex);
                mat.SetTextureScale("_MainTex", new Vector2(80f, 80f));
            }
            _cachedGrassMat = mat;
            return mat;
        }

        /// <summary>
        /// Urban concrete & sidewalk tile ground material for the Metro City street circuit.
        /// </summary>
        public static Material CreateCityGroundMaterial()
        {
            if (_cachedCityGroundMat != null) return _cachedCityGroundMat;

            int w = 128;
            int h = 128;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Repeat;

            var rng = new System.Random(404);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    bool gridLine = (x % 32 == 0) || (y % 32 == 0);
                    float n = ((float)rng.NextDouble() - 0.5f) * 0.035f;
                    float v = gridLine ? 0.14f : (0.21f + n);
                    tex.SetPixel(x, y, new Color(v, v + 0.006f, v + 0.014f, 1f));
                }
            }
            tex.Apply();

            var mat = CreateLit(Color.white, 0.04f, 0.18f);
            if (mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", tex);
                mat.SetTextureScale("_BaseMap", new Vector2(110f, 110f));
            }
            if (mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", tex);
                mat.SetTextureScale("_MainTex", new Vector2(110f, 110f));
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
