using System.Collections.Generic;
using UnityEngine;

namespace RacingGame
{
    /// <summary>
    /// Adapts imported realistic 3D car models (Sketchfab FBX) to work seamlessly with
    /// ArcadeCarController: auto-orients (+Z forward), auto-scales, grounds tires flush on Y=0,
    /// removes ground shadow quads and FBX cameras/lights, polishes URP materials, detects &
    /// animates all 4 wheels, and attaches brake lights, nitro flames, skid trails, and drift smoke.
    /// </summary>
    public static class CustomCarModelBuilder
    {
        public static CarVisualRefs BuildFromPrefab(
            Transform root,
            GameObject modelPrefab,
            float targetLength = 4.55f,
            float extraYawOffset = 0f,
            float verticalOffset = 0f,
            bool animateWheels = true,
            bool enhanceMaterials = true,
            Color? bodyPaintColor = null,
            bool isPlayer = false,
            float frontCamberDeg = -2.0f,
            float rearCamberDeg = -1.8f,
            int catalogId = 0,
            bool buildCockpit = false)
        {
            var refs = new CarVisualRefs
            {
                WheelSuspensionPivots = new Transform[4],
                WheelRestLocalPositions = new Vector3[4],
                FrontWheelSteerPivots = new Transform[2],
                AllWheelSpinMeshes = new Transform[4],
                NitroFlames = new GameObject[2],
                BackfireFlashes = new GameObject[2],
                SkidTrails = new TrailRenderer[2],
                DriftSmokeParticles = new ParticleSystem[2]
            };

            // VisualBody tilts smoothly with road slope, cornering roll, and accel/brake pitch
            var bodyRoot = new GameObject("VisualBody").transform;
            bodyRoot.SetParent(root, false);
            bodyRoot.localPosition = Vector3.zero;
            bodyRoot.localRotation = Quaternion.identity;
            refs.VisualBody = bodyRoot;

            var fitPivot = new GameObject("ModelFitPivot").transform;
            fitPivot.SetParent(bodyRoot, false);
            fitPivot.localPosition = Vector3.zero;
            fitPivot.localRotation = Quaternion.identity;
            fitPivot.localScale = Vector3.one;

            // CRITICAL: Preserve modelPrefab's native root rotation & scale (glTFast Sketchfab_model -90 deg X & scale)!
            var instance = Object.Instantiate(modelPrefab, fitPivot, false);
            instance.name = modelPrefab.name;
            instance.transform.localPosition = Vector3.zero;

            // Strip unwanted components exported from Blender/Sketchfab FBX
            StripUnwantedComponents(instance);

            // Collect valid MeshRenderers (skipping any flat ground shadow planes)
            var renderers = CollectCarRenderers(instance, bodyRoot);
            if (renderers.Count == 0)
            {
                Debug.LogWarning($"[Turbo Apex] Custom car model '{modelPrefab.name}' had no MeshRenderers; falling back to procedural car.");
                Object.Destroy(bodyRoot.gameObject);
                return CarMeshBuilder.BuildCarVisuals(root, new Color(0.9f, 0.13f, 0.18f), Color.white);
            }

            // 0. Upright safety guard: if any imported car still stands vertically on its nose/tail, lay it flat!
            Bounds b = ComputeExactLocalBounds(bodyRoot, renderers);
            if (b.size.y > Mathf.Max(b.size.x, b.size.z) * 1.25f)
            {
                fitPivot.localRotation = Quaternion.Euler(-90f, 0f, 0f);
                b = ComputeExactLocalBounds(bodyRoot, renderers);
            }

            // 1. Align longest horizontal axis along Z
            if (b.size.x > b.size.z * 1.15f)
            {
                fitPivot.localRotation = Quaternion.Euler(0f, 90f, 0f) * fitPivot.localRotation;
                b = ComputeExactLocalBounds(bodyRoot, renderers);
            }

            // 2. Detect Front vs Rear so nose faces +Z
            if (ShouldFlip180(bodyRoot, renderers, b))
            {
                fitPivot.localRotation = Quaternion.Euler(0f, 180f, 0f) * fitPivot.localRotation;
            }

            if (Mathf.Abs(extraYawOffset) > 0.01f)
            {
                fitPivot.localRotation = Quaternion.Euler(0f, extraYawOffset, 0f) * fitPivot.localRotation;
            }

            // 3. Uniform scale to target car length
            b = ComputeExactLocalBounds(bodyRoot, renderers);
            float rawLength = Mathf.Max(0.01f, b.size.z);
            float scale = targetLength / rawLength;
            fitPivot.localScale = Vector3.one * scale;

            // 4. Center X/Z and place bottom of tires flush at Y = 0.01
            b = ComputeExactLocalBounds(bodyRoot, renderers);
            fitPivot.localPosition = new Vector3(
                -b.center.x,
                0.01f + verticalOffset - b.min.y,
                -b.center.z
            );

            Bounds finalBounds = ComputeExactLocalBounds(bodyRoot, renderers);

            // Sync BoxCollider dimensions on car root to match real car silhouette
            SyncPhysicsCollider(root, finalBounds);

            // 5. Polish imported materials, apply metallic flakes & carbon weave, capture brake lights & brake rotors
            if (enhanceMaterials)
            {
                Color paintCol = bodyPaintColor ?? new Color(0.43f, 0.46f, 0.50f, 1f);
                refs.BrakeEmissiveMaterials = EnhanceMaterialsAndFindLights(renderers, paintCol, out var rotorMats);
                refs.BrakeRotorMaterials = rotorMats;
            }

            // 6. Auto-detect 4 wheels with 3-level suspension/steer/camber/spin rig
            Vector3 rearLeftContact = new Vector3(-finalBounds.extents.x * 0.84f, 0.04f, -finalBounds.extents.z * 0.62f);
            Vector3 rearRightContact = new Vector3(finalBounds.extents.x * 0.84f, 0.04f, -finalBounds.extents.z * 0.62f);

            if (animateWheels)
            {
                TrySetupWheelAnimation(bodyRoot, renderers, finalBounds, frontCamberDeg, rearCamberDeg, ref refs, ref rearLeftContact, ref rearRightContact);
            }

            // 7. Attach Nitro Flames, Exhaust Backfire Pops, Skid Trails, Drift Smoke, Contact AO & Real-Time Graphics
            AttachNitroFlames(bodyRoot, finalBounds, ref refs);
            AttachBackfireFlashes(bodyRoot, finalBounds, ref refs);
            AttachRearTireEffects(root, rearLeftContact, rearRightContact, ref refs);
            AttachContactShadow(root, finalBounds);

            if (isPlayer)
            {
                AttachRealtimeReflectionProbe(root, finalBounds);
                AttachCarLighting(bodyRoot, finalBounds, ref refs);
            }

            if (buildCockpit || isPlayer)
            {
                CarCockpitBuilder.SetupCockpit(bodyRoot, renderers, finalBounds, catalogId, ref refs);
            }

            return refs;
        }

        private static void StripUnwantedComponents(GameObject instance)
        {
            // Use DestroyImmediate for colliders & rigidbodies so Unity never warns about concave MeshColliders under car Rigidbody
            foreach (var col in instance.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
            foreach (var rb in instance.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(rb);
            foreach (var cam in instance.GetComponentsInChildren<Camera>(true)) Object.DestroyImmediate(cam);
            foreach (var light in instance.GetComponentsInChildren<Light>(true)) Object.DestroyImmediate(light);
            foreach (var listener in instance.GetComponentsInChildren<AudioListener>(true)) Object.DestroyImmediate(listener);
            foreach (var anim in instance.GetComponentsInChildren<Animator>(true)) Object.DestroyImmediate(anim);
        }

        private static List<MeshRenderer> CollectCarRenderers(GameObject instance, Transform spaceRoot)
        {
            var all = instance.GetComponentsInChildren<MeshRenderer>(true);
            var valid = new List<MeshRenderer>(all.Length);

            for (int i = 0; i < all.Length; i++)
            {
                var r = all[i];
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || mf.sharedMesh.vertexCount == 0) continue;

                bool isGroundShadow = false;
                string objName = r.gameObject.name.ToLowerInvariant();

                // Check material names / textures for Sketchfab ground AO shadow planes
                var mats = r.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    var mat = mats[m];
                    if (mat == null) continue;
                    string mn = mat.name.ToLowerInvariant();
                    if (mn.Contains("ground_ao") || mn.Contains("shadow_plane"))
                    {
                        isGroundShadow = true;
                        break;
                    }
                    if (mat.HasProperty("_BaseMap"))
                    {
                        var tex = mat.GetTexture("_BaseMap");
                        if (tex != null && tex.name.ToLowerInvariant().Contains("ground_ao"))
                        {
                            isGroundShadow = true;
                            break;
                        }
                    }
                }

                // Also catch flat ground planes exported from Blender (e.g. Russian "Плоскость" / "shadow")
                if (!isGroundShadow && (objName.Contains("плоскость") || objName.Contains("shadow") || objName.Contains("ground")))
                {
                    Bounds rb = ComputeRendererLocalBounds(spaceRoot, r);
                    float maxHoriz = Mathf.Max(rb.size.x, rb.size.z);
                    if (maxHoriz > 0.001f && rb.size.y < maxHoriz * 0.03f)
                    {
                        isGroundShadow = true;
                    }
                }

                if (isGroundShadow)
                {
                    r.gameObject.SetActive(false);
                    continue;
                }

                valid.Add(r);
            }

            return valid;
        }

        private static Bounds ComputeExactLocalBounds(Transform spaceRoot, List<MeshRenderer> renderers)
        {
            Matrix4x4 worldToRoot = spaceRoot.worldToLocalMatrix;
            bool hasBounds = false;
            Bounds total = new Bounds();

            for (int i = 0; i < renderers.Count; i++)
            {
                var r = renderers[i];
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;

                Bounds meshBounds = mf.sharedMesh.bounds;
                Matrix4x4 localToRoot = worldToRoot * r.transform.localToWorldMatrix;

                Vector3 min = meshBounds.min;
                Vector3 max = meshBounds.max;

                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = new Vector3(
                        (c & 1) == 0 ? min.x : max.x,
                        (c & 2) == 0 ? min.y : max.y,
                        (c & 4) == 0 ? min.z : max.z
                    );
                    Vector3 p = localToRoot.MultiplyPoint3x4(corner);
                    if (!hasBounds)
                    {
                        total = new Bounds(p, Vector3.zero);
                        hasBounds = true;
                    }
                    else
                    {
                        total.Encapsulate(p);
                    }
                }
            }

            return total;
        }

        private static Bounds ComputeRendererLocalBounds(Transform spaceRoot, MeshRenderer r)
        {
            var mf = r.GetComponent<MeshFilter>();
            Bounds meshBounds = mf.sharedMesh.bounds;
            Matrix4x4 localToRoot = spaceRoot.worldToLocalMatrix * r.transform.localToWorldMatrix;

            Vector3 min = meshBounds.min;
            Vector3 max = meshBounds.max;
            Bounds b = new Bounds(localToRoot.MultiplyPoint3x4(min), Vector3.zero);

            for (int c = 1; c < 8; c++)
            {
                Vector3 corner = new Vector3(
                    (c & 1) == 0 ? min.x : max.x,
                    (c & 2) == 0 ? min.y : max.y,
                    (c & 4) == 0 ? min.z : max.z
                );
                b.Encapsulate(localToRoot.MultiplyPoint3x4(corner));
            }
            return b;
        }

        private static bool ShouldFlip180(Transform spaceRoot, List<MeshRenderer> renderers, Bounds carBounds)
        {
            float rearSumZ = 0f;
            int rearCount = 0;
            float frontSumZ = 0f;
            int frontCount = 0;

            for (int i = 0; i < renderers.Count; i++)
            {
                var r = renderers[i];
                string objName = GetHierarchyHintName(r.transform);

                bool isFront =
                    objName.Contains("front") ||
                    objName.Contains("headlight") ||
                    objName.Contains("cleaner") ||
                    objName.Contains("wiper") ||
                    objName.Contains("engine") ||
                    objName.Contains("hood") ||
                    objName.Contains("grille") ||
                    objName.Contains(" fl") || objName.EndsWith("_fl") ||
                    objName.Contains(" fr") || objName.EndsWith("_fr");

                bool isRear =
                    objName.Contains("rear") ||
                    objName.Contains("wing") ||
                    objName.Contains("spoiler") ||
                    objName.Contains("taillight") ||
                    objName.Contains("exhaust") ||
                    objName.Contains(" rl") || objName.EndsWith("_rl") ||
                    objName.Contains(" rr") || objName.EndsWith("_rr");

                if (isFront && isRear)
                {
                    isFront = false;
                    isRear = false;
                }

                if (!isRear && !isFront)
                {
                    var mats = r.sharedMaterials;
                    for (int m = 0; m < mats.Length; m++)
                    {
                        if (mats[m] == null) continue;
                        string matName = mats[m].name.ToLowerInvariant();
                        if (matName.Contains("red_light") || matName == "red_glass" ||
                            matName.Contains("red_car_light") || matName.Contains("taillight") || matName.Contains("tail_light"))
                        {
                            isRear = true;
                            break;
                        }
                        if (matName == "lightt" || matName.Contains("headlight") ||
                            matName.Contains("bulb_emmision") || matName.Contains("bulb_emission"))
                        {
                            isFront = true;
                            break;
                        }
                    }
                }

                if (isRear)
                {
                    rearSumZ += ComputeRendererLocalBounds(spaceRoot, r).center.z;
                    rearCount++;
                }
                else if (isFront)
                {
                    frontSumZ += ComputeRendererLocalBounds(spaceRoot, r).center.z;
                    frontCount++;
                }
            }

            if (frontCount > 0 && rearCount > 0)
            {
                float avgFrontZ = frontSumZ / frontCount;
                float avgRearZ = rearSumZ / rearCount;
                return avgFrontZ < avgRearZ;
            }

            if (rearCount > 0)
            {
                return (rearSumZ / rearCount) > carBounds.center.z;
            }

            if (frontCount > 0)
            {
                return (frontSumZ / frontCount) < carBounds.center.z;
            }

            return false;
        }

        private static string GetHierarchyHintName(Transform t)
        {
            string n = t.name.ToLowerInvariant();
            if (t.parent != null)
            {
                string p = t.parent.name.ToLowerInvariant();
                bool isGenericContainer =
                    p == "modelfitpivot" ||
                    p == "visualbody" ||
                    p == "rootnode" ||
                    p == "root" ||
                    p.Contains("sketchfab") ||
                    p.Contains("materialmerger") ||
                    p.Contains(".cleaner.") ||
                    p.Contains("gltf_sceneroot");
                if (!isGenericContainer)
                    n = p + " " + n;
            }
            return n;
        }

        private static void SyncPhysicsCollider(Transform root, Bounds carBounds)
        {
            var col = root.GetComponent<BoxCollider>();
            if (col == null) return;

            float w = Mathf.Clamp(carBounds.size.x * 0.95f, 1.75f, 2.35f);
            float h = Mathf.Clamp(carBounds.size.y * 0.82f, 0.95f, 1.35f);
            float l = Mathf.Clamp(carBounds.size.z * 0.96f, 4.0f, 5.0f);

            col.size = new Vector3(w, h, l);
            col.center = new Vector3(0f, h * 0.5f + 0.01f, 0f);
        }

        private static Material[] EnhanceMaterialsAndFindLights(
            List<MeshRenderer> renderers,
            Color bodyPaintColor,
            out Material[] brakeRotorMaterials)
        {
            var brakeMaterials = new List<Material>();
            var rotorMaterials = new List<Material>();
            var processed = new Dictionary<Material, Material>();

            for (int i = 0; i < renderers.Count; i++)
            {
                var r = renderers[i];
                var shared = r.sharedMaterials;
                bool changed = false;
                var updated = new Material[shared.Length];

                for (int m = 0; m < shared.Length; m++)
                {
                    var orig = shared[m];
                    if (orig == null) continue;

                    if (processed.TryGetValue(orig, out var cached))
                    {
                        updated[m] = cached;
                        changed = true;
                        continue;
                    }

                    var matInst = new Material(orig);
                    bool isBrake;
                    bool isRotor;
                    if (ApplyAuthenticBMWMaterial(matInst, orig.name, bodyPaintColor, out isBrake, out isRotor))
                    {
                        if (isBrake) brakeMaterials.Add(matInst);
                        if (isRotor) rotorMaterials.Add(matInst);
                        processed[orig] = matInst;
                        updated[m] = matInst;
                        changed = true;
                    }
                    else
                    {
                        Object.Destroy(matInst);
                        updated[m] = orig;
                    }
                }

                if (changed)
                {
                    r.sharedMaterials = updated;
                }
            }

            brakeRotorMaterials = rotorMaterials.ToArray();
            return brakeMaterials.ToArray();
        }

        public static bool ApplyAuthenticBMWMaterial(Material mat, string matName, Color bodyPaintColor, out bool isBrakeLight)
        {
            return ApplyAuthenticBMWMaterial(mat, matName, bodyPaintColor, out isBrakeLight, out _);
        }

        /// <summary>
        /// Restores authentic BMW M4 CSL colors & polishes PBR materials across all custom BMW FBX models
        /// (Clear Coat lacquer, metallic paint flakes, twill carbon fiber, tinted glass, hot brake rotors).
        /// </summary>
        public static bool ApplyAuthenticBMWMaterial(Material mat, string matName, Color bodyPaintColor, out bool isBrakeLight, out bool isBrakeRotor)
        {
            isBrakeLight = false;
            isBrakeRotor = false;
            string n = matName.Trim().ToLowerInvariant();
            bool hasBaseTex = mat.HasProperty("_BaseMap") && mat.GetTexture("_BaseMap") != null;
            bool hasBumpTex = mat.HasProperty("_BumpMap") && mat.GetTexture("_BumpMap") != null;

            // --- Specific fixes for BMW M4 CSL (Blender shader nodes exported as flat white/black) ---
            if (n == "car paint")
            {
                EnableAutomotiveClearCoat(mat, 1.0f, 0.96f);
                SetColor(mat, bodyPaintColor);
                SetPBR(mat, 0.60f, 0.85f);
                if (!hasBumpTex) ApplyMetallicFlakes(mat);
                return true;
            }
            if (n == "car plastic dark")
            {
                EnableAutomotiveClearCoat(mat, 0.55f, 0.86f);
                ApplyProceduralCarbon(mat);
                SetPBR(mat, 0.16f, 0.54f);
                return true;
            }
            if (n == "material #2125659471")
            {
                EnableAutomotiveClearCoat(mat, 0.75f, 0.92f);
                SetColor(mat, new Color(0.11f, 0.12f, 0.14f, 1f));
                SetPBR(mat, 0.62f, 0.82f);
                return true;
            }
            if (n == "material #2125684715")
            {
                SetColor(mat, new Color(0.09f, 0.10f, 0.12f, 1f));
                SetPBR(mat, 0.16f, 0.40f);
                return true;
            }
            if (n == "material #2125672888")
            {
                EnableAutomotiveClearCoat(mat, 0.85f, 0.94f);
                SetColor(mat, new Color(0.08f, 0.09f, 0.11f, 1f));
                SetPBR(mat, 0.42f, 0.85f);
                return true;
            }
            if (n == "iron clean distorted" || n.Contains("tire_disk") || n == "disk" || n.StartsWith("disk.00"))
            {
                if (!hasBaseTex) SetColor(mat, new Color(0.56f, 0.59f, 0.63f, 1f));
                SetPBR(mat, 0.88f, 0.64f);
                mat.EnableKeyword("_EMISSION");
                if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", Color.black);
                isBrakeRotor = true;
                return true;
            }
            if (n == "material #21256791443" || n == "red_glass")
            {
                SetTransparentGlass(mat, new Color(0.48f, 0.03f, 0.03f, 0.45f), 0.10f, 0.96f);
                mat.EnableKeyword("_EMISSION");
                if (mat.HasProperty("_EmissionColor"))
                    mat.SetColor("_EmissionColor", new Color(0.85f, 0.04f, 0.03f));
                isBrakeLight = true;
                return true;
            }
            if (n.Contains("red_light"))
            {
                SetColor(mat, new Color(0.95f, 0.05f, 0.05f, 1f));
                SetPBR(mat, 0.10f, 0.90f);
                mat.EnableKeyword("_EMISSION");
                if (mat.HasProperty("_EmissionColor"))
                    mat.SetColor("_EmissionColor", new Color(1.8f, 0.06f, 0.04f));
                isBrakeLight = true;
                return true;
            }
            if (n == "lightt")
            {
                SetColor(mat, new Color(1f, 0.94f, 0.72f, 1f));
                SetPBR(mat, 0.10f, 0.92f);
                mat.EnableKeyword("_EMISSION");
                if (mat.HasProperty("_EmissionColor"))
                    mat.SetColor("_EmissionColor", new Color(3.2f, 2.6f, 1.3f));
                return true;
            }

            // --- General automotive PBR + Clear Coat polish for M4 GT3 EVO, M2 ZACOE, E34 Stance ---

            // Glass & Windows (glossy tinted reflective glass)
            if ((n.Contains("glass") || n.Contains("window") || n == "win") && !n.Contains("surr") && !n.Contains("frame"))
            {
                Color tint = hasBaseTex ? new Color(0.75f, 0.80f, 0.86f, 0.46f) : new Color(0.04f, 0.06f, 0.10f, 0.54f);
                SetTransparentGlass(mat, tint, 0.15f, 0.98f);
                return true;
            }

            // Automotive Clear-Coat Metallic Paint with fine metallic flake sparkle
            if (n.Contains("car_paint") || n.Contains("paint") || n == "body paint")
            {
                EnableAutomotiveClearCoat(mat, 1.0f, 0.97f);
                if (!hasBaseTex && n == "bmw:mat_gt3_evo_car_paint1")
                {
                    SetColor(mat, new Color(0.04f, 0.28f, 0.26f, 1f));
                }
                else if (!hasBaseTex && n.Contains("painttnr"))
                {
                    SetColor(mat, new Color(0.26f, 0.09f, 0.46f, 1f));
                }
                SetPBR(mat, 0.64f, 0.86f);
                if (!hasBumpTex) ApplyMetallicFlakes(mat);
                return true;
            }

            // Clear-coated Carbon Fiber parts
            if (n.Contains("carbon"))
            {
                EnableAutomotiveClearCoat(mat, 0.88f, 0.94f);
                if (!hasBaseTex) ApplyProceduralCarbon(mat);
                SetPBR(mat, 0.28f, 0.72f);
                return true;
            }

            // Red accents & brake calipers with glossy clear coat
            if (!hasBaseTex && (n == "red" || n == "car chrome" || n.StartsWith("material.00")))
            {
                EnableAutomotiveClearCoat(mat, 0.90f, 0.95f);
                SetPBR(mat, 0.35f, 0.88f);
                return true;
            }

            // Chrome, mirror, aluminum, exhaust tips
            if (!hasBaseTex && (n.Contains("chrome1111") || n == "body chrome" || n == "mirror" || n == "steel2" || n == "alum"))
            {
                SetColor(mat, new Color(0.84f, 0.87f, 0.92f, 1f));
                SetPBR(mat, 0.96f, 0.96f);
                return true;
            }

            // Matte rubber tires without texture
            if (!hasBaseTex && (n == "tire" || n.StartsWith("tire.")))
            {
                SetColor(mat, new Color(0.08f, 0.08f, 0.09f, 1f));
                SetPBR(mat, 0.02f, 0.22f);
                return true;
            }

            // E34 headlights glow
            if (n == "headlight" || n == "headlight signal lights")
            {
                mat.EnableKeyword("_EMISSION");
                if (mat.HasProperty("_EmissionColor"))
                    mat.SetColor("_EmissionColor", new Color(2.2f, 2.0f, 1.5f));
                SetPBR(mat, 0.1f, 0.88f);
                return true;
            }

            return false;
        }

        private static void ApplyMetallicFlakes(Material mat)
        {
            var flake = MaterialLibrary.GetMetallicFlakeNormalMap();
            if (flake != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", flake);
                mat.SetTextureScale("_BumpMap", new Vector2(28f, 28f));
                if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 0.07f);
                mat.EnableKeyword("_NORMALMAP");
            }
        }

        private static void ApplyProceduralCarbon(Material mat)
        {
            MaterialLibrary.GetCarbonFiberTextures(out var albedo, out var normal);
            SetColor(mat, Color.white);
            if (mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", albedo);
                mat.SetTextureScale("_BaseMap", new Vector2(18f, 18f));
            }
            if (mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", normal);
                mat.SetTextureScale("_BumpMap", new Vector2(18f, 18f));
                if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 0.35f);
                mat.EnableKeyword("_NORMALMAP");
            }
        }

        private static void EnableAutomotiveClearCoat(Material mat, float coatMask, float coatSmoothness)
        {
            Shader complexLit = MaterialLibrary.ComplexLitShader;
            if (complexLit != null && mat.shader != complexLit)
            {
                // Preserve existing BaseColor, BaseMap, BumpMap when upgrading from URP Lit to Complex Lit
                Color savedColor = mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor") : Color.white;
                Texture savedBase = mat.HasProperty("_BaseMap") ? mat.GetTexture("_BaseMap") : null;
                Texture savedBump = mat.HasProperty("_BumpMap") ? mat.GetTexture("_BumpMap") : null;

                mat.shader = complexLit;

                SetColor(mat, savedColor);
                if (savedBase != null && mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", savedBase);
                if (savedBump != null && mat.HasProperty("_BumpMap"))
                {
                    mat.SetTexture("_BumpMap", savedBump);
                    mat.EnableKeyword("_NORMALMAP");
                }
            }

            mat.EnableKeyword("_CLEARCOAT");
            if (mat.HasProperty("_ClearCoat")) mat.SetFloat("_ClearCoat", 1f);
            if (mat.HasProperty("_ClearCoatMask")) mat.SetFloat("_ClearCoatMask", coatMask);
            if (mat.HasProperty("_ClearCoatSmoothness")) mat.SetFloat("_ClearCoatSmoothness", coatSmoothness);
        }

        private static void SetPBR(Material mat, float metallic, float smoothness)
        {
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);
        }

        private static void SetTransparentGlass(Material mat, Color tint, float metallic, float smoothness)
        {
            SetColor(mat, tint);
            SetPBR(mat, metallic, smoothness);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }

        private static void TrySetupWheelAnimation(
            Transform bodyRoot,
            List<MeshRenderer> renderers,
            Bounds carBounds,
            float frontCamberDeg,
            float rearCamberDeg,
            ref CarVisualRefs refs,
            ref Vector3 rearLeftContact,
            ref Vector3 rearRightContact)
        {
            // 0 = FL, 1 = FR, 2 = RL, 3 = RR
            var buckets = new List<MeshRenderer>[4];
            var bucketBounds = new Bounds[4];
            var hasBucketBounds = new bool[4];
            for (int i = 0; i < 4; i++) buckets[i] = new List<MeshRenderer>();

            // Pass 1: Explicit named wheel meshes (e.g. "3DWheel Front L", "wheel FL"), excluding static calipers
            for (int i = 0; i < renderers.Count; i++)
            {
                var r = renderers[i];
                string n = GetHierarchyHintName(r.transform);
                if (!n.Contains("wheel") || n.Contains("steering") || n.Contains("calliper") || n.Contains("caliper"))
                    continue;

                Bounds rb = ComputeRendererLocalBounds(bodyRoot, r);
                if (rb.size.x > carBounds.size.x * 0.40f || rb.size.z > carBounds.size.z * 0.30f) continue;

                int idx = (rb.center.z >= 0f ? 0 : 2) + (rb.center.x >= 0f ? 1 : 0);
                buckets[idx].Add(r);
                if (!hasBucketBounds[idx]) { bucketBounds[idx] = rb; hasBucketBounds[idx] = true; }
                else bucketBounds[idx].Encapsulate(rb);
            }

            bool allFourNamed = hasBucketBounds[0] && hasBucketBounds[1] && hasBucketBounds[2] && hasBucketBounds[3];

            // Pass 2: Geometric wheel-well cluster detection fallback for unnamed Blender meshes
            if (!allFourNamed)
            {
                for (int i = 0; i < 4; i++)
                {
                    buckets[i].Clear();
                    hasBucketBounds[i] = false;
                }

                float halfW = carBounds.extents.x;
                float halfL = carBounds.extents.z;
                float height = carBounds.size.y;

                for (int i = 0; i < renderers.Count; i++)
                {
                    var r = renderers[i];
                    string n = GetHierarchyHintName(r.transform);
                    if (n.Contains("wing") || n.Contains("interior") || n.Contains("logo") ||
                        n.Contains("cleaner") || n.Contains("calliper") || n.Contains("caliper") ||
                        n.Contains("brake") || n.Contains("body"))
                        continue;

                    Bounds rb = ComputeRendererLocalBounds(bodyRoot, r);

                    if (rb.size.x > carBounds.size.x * 0.34f) continue;
                    if (rb.size.z > carBounds.size.z * 0.24f) continue;
                    if (rb.size.y > height * 0.68f) continue;

                    if (rb.center.y > carBounds.min.y + height * 0.48f) continue;
                    if (Mathf.Abs(rb.center.x) < halfW * 0.45f) continue;

                    float absZ = Mathf.Abs(rb.center.z);
                    if (absZ < halfL * 0.36f || absZ > halfL * 0.84f) continue;

                    int idx = (rb.center.z >= 0f ? 0 : 2) + (rb.center.x >= 0f ? 1 : 0);
                    buckets[idx].Add(r);

                    if (!hasBucketBounds[idx])
                    {
                        bucketBounds[idx] = rb;
                        hasBucketBounds[idx] = true;
                    }
                    else
                    {
                        bucketBounds[idx].Encapsulate(rb);
                    }
                }
            }

            // Only animate if all 4 wheel clusters were cleanly detected
            for (int i = 0; i < 4; i++)
            {
                if (buckets[i].Count == 0) return;
            }

            // Use actual rear tire centers for skid trails & drift smoke placement
            rearLeftContact = new Vector3(bucketBounds[2].center.x, 0.04f, bucketBounds[2].center.z);
            rearRightContact = new Vector3(bucketBounds[3].center.x, 0.04f, bucketBounds[3].center.z);

            for (int i = 0; i < 4; i++)
            {
                bool isFront = i < 2;
                bool isRight = (i % 2) == 1;

                // Level 1: Suspension vertical travel pivot (moves up/down independently over curbs & bumps)
                var suspPivot = new GameObject($"CustomWheelSusp_{i}").transform;
                suspPivot.SetParent(bodyRoot, false);
                suspPivot.localPosition = bucketBounds[i].center;
                suspPivot.localRotation = Quaternion.identity;
                refs.WheelSuspensionPivots[i] = suspPivot;
                refs.WheelRestLocalPositions[i] = bucketBounds[i].center;

                // Level 2: Steering pivot (Ackermann front steer)
                var steerPivot = new GameObject($"CustomWheelSteer_{i}").transform;
                steerPivot.SetParent(suspPivot, false);
                steerPivot.localPosition = Vector3.zero;
                steerPivot.localRotation = Quaternion.identity;
                if (isFront) refs.FrontWheelSteerPivots[i] = steerPivot;

                // Level 3: Sport negative camber pivot (left tilts +X = negative Z rot; right tilts -X = positive Z rot)
                var camberPivot = new GameObject($"CustomWheelCamber_{i}").transform;
                camberPivot.SetParent(steerPivot, false);
                camberPivot.localPosition = Vector3.zero;
                float camber = isFront ? frontCamberDeg : rearCamberDeg;
                float zCamber = isRight ? -camber : camber;
                camberPivot.localRotation = Quaternion.Euler(0f, 0f, zCamber);

                // Level 4: True axle spin pivot (rotates smoothly around local X with zero wobble!)
                var spin = new GameObject($"CustomWheelSpin_{i}").transform;
                spin.SetParent(camberPivot, false);
                spin.localPosition = Vector3.zero;
                spin.localRotation = Quaternion.identity;
                refs.AllWheelSpinMeshes[i] = spin;

                for (int m = 0; m < buckets[i].Count; m++)
                {
                    buckets[i][m].transform.SetParent(spin, true);
                }
            }
        }

        private static void AttachNitroFlames(Transform bodyRoot, Bounds carBounds, ref CarVisualRefs refs)
        {
            Material outerFlameMat = MaterialLibrary.CreateExhaustFlameMaterial(new Color(0.18f, 0.78f, 1.00f, 0.85f));
            Material coreFlameMat = MaterialLibrary.CreateExhaustFlameMaterial(new Color(0.88f, 0.96f, 1.00f, 0.96f));

            float rearZ = carBounds.min.z + 0.02f;
            float exhaustY = Mathf.Max(0.24f, carBounds.min.y + 0.28f);
            float xOffset = carBounds.extents.x * 0.42f;

            for (int i = 0; i < 2; i++)
            {
                float x = (i == 0) ? -xOffset : xOffset;
                var rootGo = new GameObject($"NitroFlame_{i}");
                rootGo.transform.SetParent(bodyRoot, false);
                rootGo.transform.localPosition = new Vector3(x, exhaustY, rearZ);
                rootGo.transform.localRotation = Quaternion.identity;

                // Outer translucent plasma cone
                var outer = CreateVisualMeshObject("OuterJet", MaterialLibrary.ExhaustFlameMesh, outerFlameMat, rootGo.transform);
                outer.transform.localScale = new Vector3(0.11f, 0.11f, 0.82f);

                // Intense hot inner exhaust core
                var core = CreateVisualMeshObject("InnerCore", MaterialLibrary.ExhaustFlameMesh, coreFlameMat, rootGo.transform);
                core.transform.localScale = new Vector3(0.055f, 0.055f, 0.46f);

                rootGo.SetActive(false);
                refs.NitroFlames[i] = rootGo;
            }
        }

        private static void AttachBackfireFlashes(Transform bodyRoot, Bounds carBounds, ref CarVisualRefs refs)
        {
            Material outerPopMat = MaterialLibrary.CreateExhaustFlameMaterial(new Color(1.00f, 0.44f, 0.08f, 0.90f));
            Material corePopMat = MaterialLibrary.CreateExhaustFlameMaterial(new Color(1.00f, 0.90f, 0.52f, 0.98f));

            float rearZ = carBounds.min.z + 0.02f;
            float exhaustY = Mathf.Max(0.24f, carBounds.min.y + 0.28f);
            float xOffset = carBounds.extents.x * 0.42f;

            for (int i = 0; i < 2; i++)
            {
                float x = (i == 0) ? -xOffset : xOffset;
                var rootGo = new GameObject($"BackfireFlash_{i}");
                rootGo.transform.SetParent(bodyRoot, false);
                rootGo.transform.localPosition = new Vector3(x, exhaustY, rearZ);
                rootGo.transform.localRotation = Quaternion.identity;

                var outer = CreateVisualMeshObject("OuterPop", MaterialLibrary.ExhaustFlameMesh, outerPopMat, rootGo.transform);
                outer.transform.localScale = new Vector3(0.10f, 0.10f, 0.56f);

                var core = CreateVisualMeshObject("InnerPop", MaterialLibrary.ExhaustFlameMesh, corePopMat, rootGo.transform);
                core.transform.localScale = new Vector3(0.05f, 0.05f, 0.30f);

                rootGo.SetActive(false);
                refs.BackfireFlashes[i] = rootGo;
            }
        }

        private static GameObject CreateVisualMeshObject(string objName, Mesh mesh, Material mat, Transform parent)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(parent, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        private static void AttachRearTireEffects(Transform root, Vector3 rearLeftPos, Vector3 rearRightPos, ref CarVisualRefs refs)
        {
            Material skidMat = MaterialLibrary.CreateTransparentUnlit(new Color(0.05f, 0.05f, 0.06f, 0.55f));
            Material smokeMat = MaterialLibrary.CreateTransparentUnlit(
                new Color(0.88f, 0.9f, 0.94f, 0.42f), MaterialLibrary.CreateSoftCircleTexture());

            Vector3[] positions = { rearLeftPos, rearRightPos };
            for (int i = 0; i < 2; i++)
            {
                var trailGo = new GameObject($"SkidTrail_{i}");
                trailGo.transform.SetParent(root, false);
                trailGo.transform.localPosition = positions[i];

                var tr = trailGo.AddComponent<TrailRenderer>();
                tr.time = 2.8f;
                tr.startWidth = 0.34f;
                tr.endWidth = 0.28f;
                tr.minVertexDistance = 0.25f;
                tr.material = skidMat;
                tr.emitting = false;
                tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                refs.SkidTrails[i] = tr;

                var smokeGo = new GameObject($"DriftSmoke_{i}");
                smokeGo.transform.SetParent(root, false);
                smokeGo.transform.localPosition = positions[i] + new Vector3(0f, 0.14f, -0.25f);
                var ps = smokeGo.AddComponent<ParticleSystem>();
                CarMeshBuilder.ConfigureSmokeParticleSystem(ps, smokeMat);
                refs.DriftSmokeParticles[i] = ps;
            }
        }

        private static void AttachContactShadow(Transform root, Bounds carBounds)
        {
            // Zero-collider quad — prevents Unity "Concave Mesh Colliders are not supported" error on dynamic Rigidbody!
            var shadow = CreateVisualMeshObject(
                "UnderCarContactAO",
                MaterialLibrary.QuadMesh,
                MaterialLibrary.CreateUnderCarShadowMaterial(),
                root);
            shadow.transform.localPosition = new Vector3(0f, 0.028f, 0f);
            shadow.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            shadow.transform.localScale = new Vector3(carBounds.size.x * 1.18f, carBounds.size.z * 1.10f, 1f);
        }

        private static void AttachRealtimeReflectionProbe(Transform root, Bounds carBounds)
        {
            var probeGo = new GameObject("CarRealtimeReflectionProbe");
            probeGo.transform.SetParent(root, false);
            probeGo.transform.localPosition = new Vector3(0f, carBounds.center.y + 0.35f, 0f);

            var probe = probeGo.AddComponent<ReflectionProbe>();
            probe.mode = UnityEngine.Rendering.ReflectionProbeMode.Realtime;
            // OnAwake avoids per-frame cubemap stalls across dual-monitor cameras while keeping crisp reflections!
            probe.refreshMode = UnityEngine.Rendering.ReflectionProbeRefreshMode.OnAwake;
            probe.timeSlicingMode = UnityEngine.Rendering.ReflectionProbeTimeSlicingMode.IndividualFaces;
            probe.resolution = 128;
            probe.hdr = true;
            probe.nearClipPlane = 2.7f; // Clears own car body so it reflects track, sky, trees & rivals
            probe.farClipPlane = 1800f;
            probe.size = new Vector3(14f, 10f, 14f);
            probe.intensity = 1.25f;
            probe.importance = 2;
        }

        private static void AttachCarLighting(Transform bodyRoot, Bounds carBounds, ref CarVisualRefs refs)
        {
            float frontZ = carBounds.max.z - 0.1f;
            float rearZ = carBounds.min.z - 0.18f;
            float lightY = Mathf.Clamp(carBounds.min.y + 0.62f, 0.52f, 0.85f);
            float xOff = carBounds.extents.x * 0.62f;

            // Twin warm-white front Headlight SpotLights + subtle volumetric beam cones visible during Sunset & Night!
            var headLights = new Light[2];
            var beamCones = new GameObject[2];
            Material beamConeMat = MaterialLibrary.CreateVolumetricLightConeMaterial(new Color(0.95f, 0.96f, 1.0f, 0.075f));
            for (int i = 0; i < 2; i++)
            {
                float x = (i == 0) ? -xOff : xOff;
                var hlGo = new GameObject($"HeadlightSpot_{i}");
                hlGo.transform.SetParent(bodyRoot, false);
                hlGo.transform.localPosition = new Vector3(x, lightY, frontZ);
                hlGo.transform.localRotation = Quaternion.Euler(9f, 0f, 0f);

                var spot = hlGo.AddComponent<Light>();
                spot.type = LightType.Spot;
                spot.color = new Color(1f, 0.96f, 0.86f);
                spot.range = 42f;
                spot.spotAngle = 60f;
                spot.innerSpotAngle = 30f;
                spot.intensity = 24f;
                spot.shadows = LightShadows.None;
                headLights[i] = spot;

                var cone = CreateVisualMeshObject($"HeadlightVolCone_{i}", MaterialLibrary.LightConeMesh, beamConeMat, bodyRoot);
                cone.transform.localPosition = new Vector3(x, lightY - 0.02f, frontZ + 0.04f);
                cone.transform.localRotation = Quaternion.Euler(6.5f, 0f, 0f);
                cone.transform.localScale = new Vector3(1.0f, 1.0f, 11.5f);
                cone.SetActive(false);
                beamCones[i] = cone;
            }
            refs.HeadlightLights = headLights;
            refs.HeadlightBeamCones = beamCones;

            // Rear crimson Brake Glow PointLight (flares bright red onto asphalt when braking)
            var brakeGo = new GameObject("BrakeGlowLight");
            brakeGo.transform.SetParent(bodyRoot, false);
            brakeGo.transform.localPosition = new Vector3(0f, lightY * 0.9f, rearZ);
            var brakeLight = brakeGo.AddComponent<Light>();
            brakeLight.type = LightType.Point;
            brakeLight.color = new Color(1f, 0.08f, 0.06f);
            brakeLight.range = 5.5f;
            brakeLight.intensity = 1.2f;
            brakeLight.shadows = LightShadows.None;
            refs.BrakeGlowLight = brakeLight;

            // Rear cyan Nitro Exhaust Glow PointLight (casts vivid cyan boost wash onto road)
            var nitroGo = new GameObject("NitroGlowLight");
            nitroGo.transform.SetParent(bodyRoot, false);
            nitroGo.transform.localPosition = new Vector3(0f, 0.36f, rearZ - 0.25f);
            var nitroLight = nitroGo.AddComponent<Light>();
            nitroLight.type = LightType.Point;
            nitroLight.color = new Color(0.15f, 0.88f, 1f);
            nitroLight.range = 7.5f;
            nitroLight.intensity = 0f;
            nitroLight.shadows = LightShadows.None;
            refs.NitroGlowLight = nitroLight;
        }

        private static void SetColor(Material mat, Color col)
        {
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", col);
        }
    }
}
