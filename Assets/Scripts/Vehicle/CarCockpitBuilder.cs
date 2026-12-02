using System.Collections.Generic;
using UnityEngine;

namespace RacingGame
{
    /// <summary>
    /// Builds a vehicle-specific First-Person Cockpit View for each BMW in the roster:
    ///  - CatalogId 0 (BMW M4 CSL): Flat-bottom Alcantara/Carbon M-Sport wheel, red 12-o'clock stripe, M1/M2 red paddles, BMW Live Cockpit curved display & live RPM LEDs
    ///  - CatalogId 1 (BMW M4 GT3 EVO): Uses the REAL imported FIA GT3 steering wheel (ANC_SteeringWheel_*) rotating live + FIA Green->Amber->Red shift LEDs (with carbon GT3 yoke fallback)
    ///  - CatalogId 2 (BMW M2 G87 ZACOE): Chunky widebody tuner wheel, violet/cyan drift 12-o'clock stripe, extended carbon paddles, top-rim & dash RPM LEDs
    ///  - CatalogId 3 (BMW E34 STANCE): Classic 1990s round M-Tech II deep-dish 3-spoke silver wheel + warm BMW amber-orange twin analog dials with live sweeping speedo & tach needles!
    /// Also prepares crystal-clear windshield toggling and hides obstructing static interior meshes only while in First-Person.
    /// </summary>
    public static class CarCockpitBuilder
    {
        public static void SetupCockpit(
            Transform bodyRoot,
            List<MeshRenderer> carRenderers,
            Bounds carBounds,
            int catalogId,
            ref CarVisualRefs refs)
        {
            refs.MaxSteeringWheelAngleDeg = (catalogId == 1) ? 125f : 155f;

            // 1. Collect all tinted window glass materials so First-Person makes the windshield crystal clear!
            CollectGlassMaterials(carRenderers, ref refs);

            // 2. Check if this imported FBX already has a separate high-detail steering wheel (e.g. BMW M4 GT3 EVO's ANC_SteeringWheel_*)
            if (!TryBindImportedSteeringWheel(bodyRoot, carRenderers, carBounds, catalogId, ref refs))
            {
                // 3. Otherwise build a crisp, vehicle-specific bespoke 3D cockpit + rotating steering wheel mounted inside the car's real cabin
                //    (visible ONLY in First-Person so the Third-Person exterior stays 100% untouched!)
                CollectObstructingInteriorRenderers(carRenderers, ref refs);
                BuildBespokeCockpitForCar(bodyRoot, carBounds, catalogId, ref refs);
            }

            // 4. Attach live Left & Right Side Wing Mirrors ("side kannadi") showing the road & rival cars behind in First-Person!
            BuildSideMirrors(bodyRoot, carBounds, catalogId, ref refs);
        }

        private static void CollectGlassMaterials(List<MeshRenderer> renderers, ref CarVisualRefs refs)
        {
            if (renderers == null || renderers.Count == 0) return;

            var glassList = new List<Material>();
            var origColors = new List<Color>();
            var seen = new HashSet<Material>();

            for (int i = 0; i < renderers.Count; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                var mats = r.sharedMaterials;
                if (mats == null) continue;

                for (int m = 0; m < mats.Length; m++)
                {
                    var mat = mats[m];
                    if (mat == null || seen.Contains(mat)) continue;
                    string n = mat.name.Trim().ToLowerInvariant();
                    bool isGlass = (n.Contains("glass") || n.Contains("window") || n == "win")
                                   && !n.Contains("surr") && !n.Contains("frame") && !n.Contains("red_glass") && !n.Contains("light");
                    if (!isGlass) continue;

                    seen.Add(mat);
                    glassList.Add(mat);
                    Color orig = mat.HasProperty("_BaseColor")
                        ? mat.GetColor("_BaseColor")
                        : (mat.HasProperty("_Color") ? mat.GetColor("_Color") : new Color(0.05f, 0.08f, 0.12f, 0.50f));
                    origColors.Add(orig);
                }
            }

            refs.WindowGlassMaterials = glassList.ToArray();
            refs.WindowGlassExteriorColors = origColors.ToArray();
        }

        private static void CollectObstructingInteriorRenderers(List<MeshRenderer> renderers, ref CarVisualRefs refs)
        {
            if (renderers == null) return;
            var hidden = new List<Renderer>();

            for (int i = 0; i < renderers.Count; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                string objName = r.gameObject.name.ToLowerInvariant();
                string parentName = r.transform.parent != null ? r.transform.parent.name.ToLowerInvariant() : "";
                string combined = parentName + " " + objName;

                bool hide = combined.Contains("interior") ||
                            combined.Contains("focus int") ||
                            combined.Contains("mirror int") ||
                            combined.Contains("windowinside") ||
                            combined.Contains("seatbelt") ||
                            combined.Contains("seat_belt");

                if (!hide)
                {
                    var mats = r.sharedMaterials;
                    for (int m = 0; m < mats.Length; m++)
                    {
                        if (mats[m] == null) continue;
                        string mn = mats[m].name.ToLowerInvariant();
                        if (mn.Contains("interiora") || mn.Contains("windowinside") || mn.Contains("seatbelt") || mn.Contains("mirror int"))
                        {
                            hide = true;
                            break;
                        }
                    }
                }

                if (hide) hidden.Add(r);
            }

            refs.InteriorHideInFirstPerson = hidden.ToArray();
        }

        /// <summary>
        /// Detects & rigs real imported steering wheel meshes (such as BMW M4 GT3 EVO's ANC_SteeringWheel_00..45)
        /// so the car's authentic 3D race steering wheel rotates live in First-Person Cockpit View!
        /// </summary>
        private static bool TryBindImportedSteeringWheel(
            Transform bodyRoot,
            List<MeshRenderer> carRenderers,
            Bounds carBounds,
            int catalogId,
            ref CarVisualRefs refs)
        {
            if (carRenderers == null || carRenderers.Count == 0) return false;

            var wheelRenderers = new List<MeshRenderer>();
            for (int i = 0; i < carRenderers.Count; i++)
            {
                var r = carRenderers[i];
                if (r == null) continue;
                string n = r.gameObject.name.ToLowerInvariant();
                string pn = r.transform.parent != null ? r.transform.parent.name.ToLowerInvariant() : "";
                if (n.Contains("steeringwheel") || n.Contains("steering_wheel") || n.Contains("steerwheel") ||
                    pn.Contains("steeringwheel") || pn.Contains("steering_wheel"))
                {
                    wheelRenderers.Add(r);
                }
            }

            if (wheelRenderers.Count == 0) return false;

            // Compute exact combined local bounds of the real steering wheel inside VisualBody
            Matrix4x4 worldToBody = bodyRoot.worldToLocalMatrix;
            Bounds wheelBounds = new Bounds();
            bool hasBounds = false;
            for (int i = 0; i < wheelRenderers.Count; i++)
            {
                var mf = wheelRenderers[i].GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                Bounds mb = mf.sharedMesh.bounds;
                Matrix4x4 l2b = worldToBody * wheelRenderers[i].transform.localToWorldMatrix;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = new Vector3(
                        (c & 1) == 0 ? mb.min.x : mb.max.x,
                        (c & 2) == 0 ? mb.min.y : mb.max.y,
                        (c & 4) == 0 ? mb.min.z : mb.max.z);
                    Vector3 p = l2b.MultiplyPoint3x4(corner);
                    if (!hasBounds) { wheelBounds = new Bounds(p, Vector3.zero); hasBounds = true; }
                    else wheelBounds.Encapsulate(p);
                }
            }

            if (!hasBounds || wheelBounds.size.x < 0.14f || wheelBounds.size.x > 0.70f)
                return false;

            // Create clean steering-column pivot centered on the real wheel and reparent the wheel parts preserving exact pose
            var wheelPivot = new GameObject("ImportedSteeringWheelPivot").transform;
            wheelPivot.SetParent(bodyRoot, false);
            wheelPivot.localPosition = wheelBounds.center;
            wheelPivot.localRotation = Quaternion.Euler(16f, 0f, 0f);

            var movedRoots = new HashSet<Transform>();
            for (int i = 0; i < wheelRenderers.Count; i++)
            {
                Transform t = wheelRenderers[i].transform;
                if (movedRoots.Contains(t)) continue;
                t.SetParent(wheelPivot, worldPositionStays: true);
                movedRoots.Add(t);
            }

            refs.SteeringWheelPivot = wheelPivot;
            refs.SteeringWheelRestLocalRot = wheelPivot.localRotation;

            // Position driver eye directly behind the real GT3 steering wheel looking cleanly out through the windshield
            float eyeX = wheelBounds.center.x;
            float eyeY = Mathf.Clamp(wheelBounds.center.y + 0.22f, carBounds.min.y + 0.85f, carBounds.max.y - 0.18f);
            float eyeZ = wheelBounds.center.z - 0.45f;

            var camAnchor = new GameObject("CockpitCameraAnchor").transform;
            camAnchor.SetParent(bodyRoot, false);
            camAnchor.localPosition = new Vector3(eyeX, eyeY, eyeZ);
            camAnchor.localRotation = Quaternion.Euler(4.5f, 0f, 0f);
            refs.CockpitCameraAnchor = camAnchor;

            // Add a sleek live FIA GT3 shift-LED bar right above the real steering wheel (visible only in First-Person)
            var hudStripRoot = new GameObject("CockpitGT3ShiftBar");
            hudStripRoot.transform.SetParent(bodyRoot, false);
            hudStripRoot.transform.localPosition = new Vector3(wheelBounds.center.x, wheelBounds.max.y + 0.055f, wheelBounds.center.z + 0.13f);
            hudStripRoot.transform.localRotation = Quaternion.Euler(14f, 0f, 0f);

            Material carbonDark = MaterialLibrary.CreateLit(new Color(0.08f, 0.09f, 0.11f), 0.25f, 0.55f);
            CreatePart(PrimitiveType.Cube, "ShiftHousing", hudStripRoot.transform,
                Vector3.zero, Vector3.zero, new Vector3(0.24f, 0.032f, 0.025f), carbonDark);
            refs.CockpitRpmLedMaterials = BuildRpmLedStrip(hudStripRoot.transform, new Vector3(0f, 0.002f, -0.014f), 0.21f, 10, catalogId);

            hudStripRoot.SetActive(false);
            refs.CockpitRigRoot = hudStripRoot;
            return true;
        }

        private static void BuildBespokeCockpitForCar(
            Transform bodyRoot,
            Bounds carBounds,
            int catalogId,
            ref CarVisualRefs refs)
        {
            // Driver left-seat coordinates fitted dynamically to this exact BMW's scaled dimensions
            float driverX = -carBounds.extents.x * 0.36f;
            float eyeY = Mathf.Clamp(carBounds.max.y - 0.24f, 0.96f, 1.18f);
            float eyeZ = carBounds.center.z - 0.14f;

            var camAnchor = new GameObject("CockpitCameraAnchor").transform;
            camAnchor.SetParent(bodyRoot, false);
            camAnchor.localPosition = new Vector3(driverX, eyeY, eyeZ);
            camAnchor.localRotation = Quaternion.Euler(5.2f, 0f, 0f);
            refs.CockpitCameraAnchor = camAnchor;

            var rigRoot = new GameObject($"CockpitRig_Car{catalogId}");
            rigRoot.transform.SetParent(bodyRoot, false);
            rigRoot.transform.localPosition = Vector3.zero;
            rigRoot.transform.localRotation = Quaternion.identity;
            refs.CockpitRigRoot = rigRoot;

            // Steering wheel center right in front of the driver's hands (~42cm ahead, ~20cm below eye level)
            Vector3 wheelCenter = new Vector3(driverX, eyeY - 0.205f, eyeZ + 0.42f);

            var wheelPivot = new GameObject("SteeringWheelPivot").transform;
            wheelPivot.SetParent(rigRoot.transform, false);
            wheelPivot.localPosition = wheelCenter;
            wheelPivot.localRotation = Quaternion.Euler(18f, 0f, 0f);
            refs.SteeringWheelPivot = wheelPivot;
            refs.SteeringWheelRestLocalRot = wheelPivot.localRotation;

            // Shared automotive cockpit materials
            Material leatherDark = MaterialLibrary.CreateLit(new Color(0.08f, 0.085f, 0.095f), 0.08f, 0.38f);
            Material alcantaraMat = MaterialLibrary.CreateLit(new Color(0.11f, 0.115f, 0.13f), 0.02f, 0.20f);
            Material carbonMat = MaterialLibrary.CreateLit(new Color(0.12f, 0.13f, 0.15f), 0.28f, 0.65f);
            Material brushedMetal = MaterialLibrary.CreateLit(new Color(0.74f, 0.77f, 0.82f), 0.88f, 0.80f);
            Material darkMetal = MaterialLibrary.CreateLit(new Color(0.22f, 0.24f, 0.28f), 0.72f, 0.68f);
            Material bmwBlue = MaterialLibrary.CreateLit(new Color(0.05f, 0.45f, 0.88f), 0.25f, 0.82f);
            Material bmwWhite = MaterialLibrary.CreateLit(new Color(0.95f, 0.96f, 0.98f), 0.15f, 0.82f);
            Material mCyan = MaterialLibrary.CreateLit(new Color(0.10f, 0.68f, 0.95f), 0.20f, 0.75f);
            Material mRed = MaterialLibrary.CreateLit(new Color(0.88f, 0.10f, 0.15f), 0.25f, 0.75f);
            Material zacoeViolet = MaterialLibrary.CreateLit(new Color(0.62f, 0.22f, 0.96f), 0.30f, 0.78f);

            // Steering column shaft disappearing cleanly into the dash behind the wheel
            CreatePart(PrimitiveType.Cylinder, "SteeringColumn", rigRoot.transform,
                wheelCenter + new Vector3(0f, -0.045f, 0.13f),
                new Vector3(108f, 0f, 0f),
                new Vector3(0.068f, 0.15f, 0.068f),
                leatherDark);

            // Build full-width dashboard shelf behind the wheel so lower cabin feels enclosed & authentic
            float dashWidth = Mathf.Clamp(carBounds.size.x * 0.82f, 1.35f, 1.75f);
            Vector3 dashBase = new Vector3(0f, wheelCenter.y - 0.04f, wheelCenter.z + 0.26f);
            CreatePart(PrimitiveType.Cube, "DashboardDeck", rigRoot.transform,
                dashBase, new Vector3(4f, 0f, 0f), new Vector3(dashWidth, 0.24f, 0.38f), leatherDark);

            // Driver-side instrument cluster hood directly behind the steering wheel
            Vector3 clusterCenter = new Vector3(driverX, wheelCenter.y + 0.075f, wheelCenter.z + 0.17f);

            if (catalogId == 4)
            {
                // ==================== McLaren 720S Spider: Pure Carbon Supercar Wheel + Papaya Stripe & Folding Display ====================
                Material papayaOrange = MaterialLibrary.CreateLit(new Color(1.00f, 0.42f, 0.05f), 0.30f, 0.80f);
                BuildWheelRim(wheelPivot, radius: 0.156f, thickness: 0.020f, flatBottom: true,
                    rimMat: alcantaraMat, topStripeMat: papayaOrange, segments: 26);

                // Minimalist sculptural McLaren carbon 3-spoke layout (zero buttons on spokes — pure driver focus!)
                CreatePart(PrimitiveType.Cube, "McSpokeL", wheelPivot,
                    new Vector3(-0.082f, 0.002f, 0.005f), new Vector3(0f, 0f, -10f), new Vector3(0.132f, 0.026f, 0.014f), carbonMat);
                CreatePart(PrimitiveType.Cube, "McSpokeR", wheelPivot,
                    new Vector3(0.082f, 0.002f, 0.005f), new Vector3(0f, 0f, 10f), new Vector3(0.132f, 0.026f, 0.014f), carbonMat);
                CreatePart(PrimitiveType.Cube, "McSpokeBot", wheelPivot,
                    new Vector3(0f, -0.082f, 0.006f), Vector3.zero, new Vector3(0.032f, 0.120f, 0.014f), carbonMat);

                // Signature brushed titanium rocker shift paddles
                CreatePart(PrimitiveType.Cube, "McPaddleL", wheelPivot,
                    new Vector3(-0.104f, 0.028f, 0.032f), new Vector3(0f, 12f, 8f), new Vector3(0.044f, 0.118f, 0.007f), brushedMetal);
                CreatePart(PrimitiveType.Cube, "McPaddleR", wheelPivot,
                    new Vector3(0.104f, 0.028f, 0.032f), new Vector3(0f, -12f, -8f), new Vector3(0.044f, 0.118f, 0.007f), brushedMetal);

                // Compact carbon hub + iconic McLaren papaya speedmark boomerang
                CreatePart(PrimitiveType.Cylinder, "McCenterHub", wheelPivot,
                    new Vector3(0f, -0.004f, 0.008f), new Vector3(90f, 0f, 0f), new Vector3(0.105f, 0.024f, 0.095f), leatherDark);
                CreatePart(PrimitiveType.Cube, "McSpeedmark", wheelPivot,
                    new Vector3(0f, 0.002f, -0.018f), new Vector3(0f, 0f, 16f), new Vector3(0.046f, 0.010f, 0.005f), papayaOrange);

                // McLaren Folding Driver Display slim carbon telemetry bar + live 10-LED shift strip
                BuildDigitalCluster(rigRoot.transform, clusterCenter, carbonMat, leatherDark, catalogId, out refs.CockpitRpmLedMaterials);
            }
            else if (catalogId == 3)
            {
                // ==================== BMW E34 STANCE: Classic 1990s M-Tech II Wheel + Amber Analog Dials ====================
                BuildWheelRim(wheelPivot, radius: 0.168f, thickness: 0.017f, flatBottom: false,
                    rimMat: leatherDark, topStripeMat: null, segments: 26);

                // 3 classic slotted brushed-silver vintage spokes (Left, Right, Bottom)
                CreatePart(PrimitiveType.Cube, "SpokeLeft", wheelPivot,
                    new Vector3(-0.088f, -0.008f, 0.012f), new Vector3(0f, -8f, 4f), new Vector3(0.145f, 0.032f, 0.010f), brushedMetal);
                CreatePart(PrimitiveType.Cube, "SpokeRight", wheelPivot,
                    new Vector3(0.088f, -0.008f, 0.012f), new Vector3(0f, 8f, -4f), new Vector3(0.145f, 0.032f, 0.010f), brushedMetal);
                CreatePart(PrimitiveType.Cube, "SpokeBottom", wheelPivot,
                    new Vector3(0f, -0.088f, 0.014f), new Vector3(8f, 0f, 0f), new Vector3(0.036f, 0.140f, 0.010f), brushedMetal);
                // Vintage dark spoke slots
                CreatePart(PrimitiveType.Cube, "SlotL", wheelPivot,
                    new Vector3(-0.088f, -0.008f, 0.006f), new Vector3(0f, -8f, 4f), new Vector3(0.068f, 0.011f, 0.006f), leatherDark);
                CreatePart(PrimitiveType.Cube, "SlotR", wheelPivot,
                    new Vector3(0.088f, -0.008f, 0.006f), new Vector3(0f, 8f, -4f), new Vector3(0.068f, 0.011f, 0.006f), leatherDark);

                // Deep-dish classic round horn boss + BMW roundel
                CreatePart(PrimitiveType.Cylinder, "DeepDishHub", wheelPivot,
                    new Vector3(0f, 0f, 0.025f), new Vector3(90f, 0f, 0f), new Vector3(0.092f, 0.028f, 0.092f), leatherDark);
                BuildBmwRoundel(wheelPivot, new Vector3(0f, 0f, -0.006f), 0.026f, bmwBlue, bmwWhite, brushedMetal);

                // Classic boxy 1990s E34 hooded dashboard binnacle + glowing BMW Amber-Orange twin analog dials!
                CreatePart(PrimitiveType.Cube, "E34DashHood", rigRoot.transform,
                    clusterCenter + new Vector3(0f, 0.065f, 0.04f), new Vector3(-4f, 0f, 0f), new Vector3(0.36f, 0.032f, 0.22f), leatherDark);
                CreatePart(PrimitiveType.Cube, "E34ClusterBack", rigRoot.transform,
                    clusterCenter + new Vector3(0f, -0.01f, 0.07f), Vector3.zero, new Vector3(0.34f, 0.14f, 0.04f), alcantaraMat);

                Material dialFace = MaterialLibrary.CreateLit(new Color(0.04f, 0.04f, 0.045f), 0.05f, 0.45f);
                Material amberGlow = MaterialLibrary.CreateEmissive(new Color(1f, 0.46f, 0.08f), new Color(2.6f, 0.95f, 0.12f), 0.6f);

                // Left Analog Speedometer Dial + Live Needle
                refs.CockpitSpeedNeedle = BuildAnalogDial(rigRoot.transform,
                    clusterCenter + new Vector3(-0.078f, -0.005f, 0.045f), 0.058f, dialFace, amberGlow, "Speedo");
                // Right Analog Tachometer Dial + Live Needle
                refs.CockpitTachNeedle = BuildAnalogDial(rigRoot.transform,
                    clusterCenter + new Vector3(0.078f, -0.005f, 0.045f), 0.058f, dialFace, amberGlow, "Tach");
            }
            else if (catalogId == 2)
            {
                // ==================== BMW M2 G87 ZACOE: Widebody Street-Tuner M-Performance Wheel ====================
                BuildWheelRim(wheelPivot, radius: 0.162f, thickness: 0.023f, flatBottom: true,
                    rimMat: alcantaraMat, topStripeMat: zacoeViolet, segments: 24);

                // Sculpted carbon left/right spokes + split brushed-titanium bottom spoke
                CreatePart(PrimitiveType.Cube, "SpokeL", wheelPivot,
                    new Vector3(-0.085f, 0.004f, 0.005f), new Vector3(0f, 0f, -8f), new Vector3(0.135f, 0.036f, 0.016f), carbonMat);
                CreatePart(PrimitiveType.Cube, "SpokeR", wheelPivot,
                    new Vector3(0.085f, 0.004f, 0.005f), new Vector3(0f, 0f, 8f), new Vector3(0.135f, 0.036f, 0.016f), carbonMat);
                CreatePart(PrimitiveType.Cube, "SpokeBotL", wheelPivot,
                    new Vector3(-0.024f, -0.082f, 0.006f), new Vector3(0f, 0f, -12f), new Vector3(0.018f, 0.125f, 0.014f), brushedMetal);
                CreatePart(PrimitiveType.Cube, "SpokeBotR", wheelPivot,
                    new Vector3(0.024f, -0.082f, 0.006f), new Vector3(0f, 0f, 12f), new Vector3(0.018f, 0.125f, 0.014f), brushedMetal);

                // Extended carbon drift paddle shifters behind wheel
                CreatePart(PrimitiveType.Cube, "PaddleL", wheelPivot,
                    new Vector3(-0.105f, 0.042f, 0.032f), new Vector3(0f, 12f, 10f), new Vector3(0.042f, 0.115f, 0.007f), carbonMat);
                CreatePart(PrimitiveType.Cube, "PaddleR", wheelPivot,
                    new Vector3(0.105f, 0.042f, 0.032f), new Vector3(0f, -12f, -10f), new Vector3(0.042f, 0.115f, 0.007f), carbonMat);
                // Electric cyan/violet drift accent tabs on paddles
                CreatePart(PrimitiveType.Cube, "PaddleAccentL", wheelPivot,
                    new Vector3(-0.105f, 0.095f, 0.029f), new Vector3(0f, 12f, 10f), new Vector3(0.038f, 0.014f, 0.009f), mCyan);
                CreatePart(PrimitiveType.Cube, "PaddleAccentR", wheelPivot,
                    new Vector3(0.105f, 0.095f, 0.029f), new Vector3(0f, -12f, -10f), new Vector3(0.038f, 0.014f, 0.009f), zacoeViolet);

                // Compact hexagonal M-sport center hub + BMW roundel
                CreatePart(PrimitiveType.Cylinder, "CenterHub", wheelPivot,
                    new Vector3(0f, -0.004f, 0.008f), new Vector3(90f, 0f, 0f), new Vector3(0.115f, 0.026f, 0.102f), leatherDark);
                BuildBmwRoundel(wheelPivot, new Vector3(0f, -0.004f, -0.020f), 0.028f, bmwBlue, bmwWhite, brushedMetal);

                // Widebody curved digital sport cluster + live violet/cyan RPM shift bar
                BuildDigitalCluster(rigRoot.transform, clusterCenter, carbonMat, leatherDark, catalogId, out refs.CockpitRpmLedMaterials);
            }
            else if (catalogId == 1)
            {
                // ==================== BMW M4 GT3 EVO (Fallback Carbon FIA Butterfly Yoke Wheel) ====================
                // Twin ergonomic vertical carbon racing grips (open top & bottom Formula/GT3 style!)
                CreatePart(PrimitiveType.Capsule, "GripL", wheelPivot,
                    new Vector3(-0.138f, -0.005f, 0f), new Vector3(0f, 0f, 6f), new Vector3(0.032f, 0.095f, 0.032f), alcantaraMat);
                CreatePart(PrimitiveType.Capsule, "GripR", wheelPivot,
                    new Vector3(0.138f, -0.005f, 0f), new Vector3(0f, 0f, -6f), new Vector3(0.032f, 0.095f, 0.032f), alcantaraMat);
                CreatePart(PrimitiveType.Cube, "YokePlate", wheelPivot,
                    new Vector3(0f, 0f, 0.008f), Vector3.zero, new Vector3(0.26f, 0.125f, 0.018f), carbonMat);
                // Color-coded FIA TC / ABS / MAP rotary encoder knobs
                CreatePart(PrimitiveType.Cylinder, "KnobTC", wheelPivot,
                    new Vector3(-0.072f, 0.022f, -0.008f), new Vector3(90f, 0f, 0f), new Vector3(0.022f, 0.010f, 0.022f), mCyan);
                CreatePart(PrimitiveType.Cylinder, "KnobABS", wheelPivot,
                    new Vector3(0.072f, 0.022f, -0.008f), new Vector3(90f, 0f, 0f), new Vector3(0.022f, 0.010f, 0.022f), mRed);
                CreatePart(PrimitiveType.Cylinder, "KnobMAP", wheelPivot,
                    new Vector3(0f, -0.032f, -0.008f), new Vector3(90f, 0f, 0f), new Vector3(0.022f, 0.010f, 0.022f), brushedMetal);
                BuildBmwRoundel(wheelPivot, new Vector3(0f, 0.012f, -0.006f), 0.022f, bmwBlue, bmwWhite, brushedMetal);

                // Live FIA shift-LED strip integrated directly onto the top of the GT3 yoke!
                refs.CockpitRpmLedMaterials = BuildRpmLedStrip(wheelPivot, new Vector3(0f, 0.056f, -0.008f), 0.16f, 10, catalogId);
                CreatePart(PrimitiveType.Cube, "GT3DashCowl", rigRoot.transform,
                    clusterCenter + new Vector3(0f, 0.02f, 0.06f), Vector3.zero, new Vector3(0.38f, 0.11f, 0.22f), carbonMat);
            }
            else
            {
                // ==================== BMW M4 CSL (CatalogId 0): Alcantara + Carbon Flat-Bottom M-Sport Wheel ====================
                BuildWheelRim(wheelPivot, radius: 0.164f, thickness: 0.021f, flatBottom: true,
                    rimMat: alcantaraMat, topStripeMat: mRed, segments: 26);

                // Sculpted carbon 3-spoke layout with authentic M tricolor lower trim
                CreatePart(PrimitiveType.Cube, "SpokeL", wheelPivot,
                    new Vector3(-0.088f, 0.005f, 0.005f), new Vector3(0f, 0f, -6f), new Vector3(0.142f, 0.034f, 0.015f), carbonMat);
                CreatePart(PrimitiveType.Cube, "SpokeR", wheelPivot,
                    new Vector3(0.088f, 0.005f, 0.005f), new Vector3(0f, 0f, 6f), new Vector3(0.142f, 0.034f, 0.015f), carbonMat);
                CreatePart(PrimitiveType.Cube, "SpokeBottom", wheelPivot,
                    new Vector3(0f, -0.085f, 0.005f), Vector3.zero, new Vector3(0.044f, 0.132f, 0.015f), carbonMat);

                // Signature BMW M tricolor stripes on the bottom spoke
                CreatePart(PrimitiveType.Cube, "MStripe1", wheelPivot,
                    new Vector3(-0.011f, -0.105f, -0.004f), Vector3.zero, new Vector3(0.008f, 0.038f, 0.004f), mCyan);
                CreatePart(PrimitiveType.Cube, "MStripe2", wheelPivot,
                    new Vector3(0f, -0.105f, -0.004f), Vector3.zero, new Vector3(0.008f, 0.038f, 0.004f), bmwBlue);
                CreatePart(PrimitiveType.Cube, "MStripe3", wheelPivot,
                    new Vector3(0.011f, -0.105f, -0.004f), Vector3.zero, new Vector3(0.008f, 0.038f, 0.004f), mRed);

                // Signature M4 CSL red M1 & M2 thumb buttons + metallic crimson paddle shifters!
                CreatePart(PrimitiveType.Cube, "M1Btn", wheelPivot,
                    new Vector3(-0.068f, 0.032f, -0.004f), Vector3.zero, new Vector3(0.020f, 0.024f, 0.010f), mRed);
                CreatePart(PrimitiveType.Cube, "M2Btn", wheelPivot,
                    new Vector3(0.068f, 0.032f, -0.004f), Vector3.zero, new Vector3(0.020f, 0.024f, 0.010f), mRed);
                CreatePart(PrimitiveType.Cube, "PaddleL", wheelPivot,
                    new Vector3(-0.102f, 0.038f, 0.030f), new Vector3(0f, 10f, 8f), new Vector3(0.036f, 0.105f, 0.007f), mRed);
                CreatePart(PrimitiveType.Cube, "PaddleR", wheelPivot,
                    new Vector3(0.102f, 0.038f, 0.030f), new Vector3(0f, -10f, -8f), new Vector3(0.036f, 0.105f, 0.007f), mRed);

                // Round leather airbag hub with metallic ring & BMW emblem
                CreatePart(PrimitiveType.Cylinder, "CenterHub", wheelPivot,
                    new Vector3(0f, -0.002f, 0.008f), new Vector3(90f, 0f, 0f), new Vector3(0.118f, 0.028f, 0.112f), leatherDark);
                CreatePart(PrimitiveType.Cylinder, "HubTrim", wheelPivot,
                    new Vector3(0f, -0.002f, -0.005f), new Vector3(90f, 0f, 0f), new Vector3(0.122f, 0.005f, 0.116f), darkMetal);
                BuildBmwRoundel(wheelPivot, new Vector3(0f, -0.002f, -0.022f), 0.028f, bmwBlue, bmwWhite, brushedMetal);

                // Curved BMW Live Cockpit digital cluster + glowing live RPM shift-LED bar
                BuildDigitalCluster(rigRoot.transform, clusterCenter, carbonMat, leatherDark, catalogId, out refs.CockpitRpmLedMaterials);
            }

            // Hidden by default until the player presses B to switch into First-Person View!
            rigRoot.SetActive(false);
        }

        private static void BuildWheelRim(
            Transform wheelPivot,
            float radius,
            float thickness,
            bool flatBottom,
            Material rimMat,
            Material topStripeMat,
            int segments)
        {
            float segLen = (2f * Mathf.PI * radius / segments) * 1.18f;
            float flatY = -radius * 0.80f;

            for (int i = 0; i < segments; i++)
            {
                float a0 = (i / (float)segments) * Mathf.PI * 2f;
                float a1 = ((i + 1) / (float)segments) * Mathf.PI * 2f;

                Vector3 p0 = new Vector3(Mathf.Sin(a0) * radius, Mathf.Cos(a0) * radius, 0f);
                Vector3 p1 = new Vector3(Mathf.Sin(a1) * radius, Mathf.Cos(a1) * radius, 0f);
                if (flatBottom)
                {
                    if (p0.y < flatY) p0.y = flatY;
                    if (p1.y < flatY) p1.y = flatY;
                }

                Vector3 mid = (p0 + p1) * 0.5f;
                Vector3 dir = p1 - p0;
                float len = Mathf.Max(segLen * 0.6f, dir.magnitude * 1.12f);
                float angleDeg = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;

                bool isTopStripe = topStripeMat != null && (i == 0 || i == segments - 1);
                var seg = CreatePart(PrimitiveType.Cube, $"RimSeg_{i}", wheelPivot,
                    mid, new Vector3(0f, 0f, angleDeg), new Vector3(len, thickness, thickness * 1.08f),
                    isTopStripe ? topStripeMat : rimMat);
                seg.transform.localScale = new Vector3(len, thickness, thickness * 1.08f);
            }
        }

        private static void BuildBmwRoundel(Transform parent, Vector3 localPos, float radius, Material blueMat, Material whiteMat, Material chromeMat)
        {
            var root = new GameObject("BMWRoundel").transform;
            root.SetParent(parent, false);
            root.localPosition = localPos;

            CreatePart(PrimitiveType.Cylinder, "OuterChrome", root,
                new Vector3(0f, 0f, 0.002f), new Vector3(90f, 0f, 0f), new Vector3(radius * 2.15f, 0.004f, radius * 2.15f), chromeMat);
            CreatePart(PrimitiveType.Cylinder, "InnerWhite", root,
                Vector3.zero, new Vector3(90f, 0f, 0f), new Vector3(radius * 1.72f, 0.005f, radius * 1.72f), whiteMat);

            // Iconic BMW diagonal blue quadrants
            float qSize = radius * 0.68f;
            float qOff = radius * 0.36f;
            CreatePart(PrimitiveType.Cube, "QuadTL", root,
                new Vector3(-qOff, qOff, -0.004f), Vector3.zero, new Vector3(qSize, qSize, 0.004f), blueMat);
            CreatePart(PrimitiveType.Cube, "QuadBR", root,
                new Vector3(qOff, -qOff, -0.004f), Vector3.zero, new Vector3(qSize, qSize, 0.004f), blueMat);
        }

        private static void BuildDigitalCluster(
            Transform parent,
            Vector3 clusterCenter,
            Material carbonMat,
            Material leatherMat,
            int catalogId,
            out Material[] ledMaterials)
        {
            // Sleek hooded carbon cowl + glowing curved digital screen
            CreatePart(PrimitiveType.Cube, "ClusterCowl", parent,
                clusterCenter + new Vector3(0f, 0.068f, 0.04f), new Vector3(-6f, 0f, 0f), new Vector3(0.38f, 0.026f, 0.22f), carbonMat);
            CreatePart(PrimitiveType.Cube, "ClusterFrame", parent,
                clusterCenter + new Vector3(0f, -0.005f, 0.065f), new Vector3(8f, 0f, 0f), new Vector3(0.36f, 0.135f, 0.032f), leatherMat);

            Color screenTint = (catalogId == 2)
                ? new Color(0.08f, 0.04f, 0.16f)
                : new Color(0.03f, 0.07f, 0.14f);
            Color screenEmit = (catalogId == 2)
                ? new Color(0.24f, 0.10f, 0.45f)
                : new Color(0.08f, 0.22f, 0.42f);
            Material screenMat = MaterialLibrary.CreateEmissive(screenTint, screenEmit, 0.85f);

            CreatePart(PrimitiveType.Cube, "DigitalScreen", parent,
                clusterCenter + new Vector3(0f, -0.005f, 0.048f), new Vector3(8f, 0f, 0f), new Vector3(0.33f, 0.112f, 0.008f), screenMat);

            // Live 10-segment glowing RPM Shift-LED strip across top of digital cluster
            ledMaterials = BuildRpmLedStrip(parent, clusterCenter + new Vector3(0f, 0.032f, 0.040f), 0.27f, 10, catalogId);
        }

        private static Material[] BuildRpmLedStrip(Transform parent, Vector3 localPos, float totalWidth, int count, int catalogId)
        {
            var mats = new Material[count];
            float step = totalWidth / Mathf.Max(1, count);
            float ledW = step * 0.74f;
            float startX = -totalWidth * 0.5f + step * 0.5f;

            for (int i = 0; i < count; i++)
            {
                var ledMat = MaterialLibrary.CreateEmissive(new Color(0.06f, 0.08f, 0.10f), Color.black, 0.7f);
                mats[i] = ledMat;

                CreatePart(PrimitiveType.Cube, $"RpmLed_{i}", parent,
                    localPos + new Vector3(startX + i * step, 0f, 0f),
                    Vector3.zero,
                    new Vector3(ledW, 0.015f, 0.008f),
                    ledMat);
            }
            return mats;
        }

        private static Transform BuildAnalogDial(
            Transform parent,
            Vector3 localPos,
            float radius,
            Material faceMat,
            Material amberMat,
            string dialName)
        {
            var dialRoot = new GameObject($"AnalogDial_{dialName}").transform;
            dialRoot.SetParent(parent, false);
            dialRoot.localPosition = localPos;

            // Circular black dial face + warm glowing amber bezel ticks
            CreatePart(PrimitiveType.Cylinder, "DialFace", dialRoot,
                Vector3.zero, new Vector3(90f, 0f, 0f), new Vector3(radius * 2f, 0.006f, radius * 2f), faceMat);

            for (int t = 0; t < 9; t++)
            {
                float angDeg = Mathf.Lerp(130f, -130f, t / 8f);
                float rad = angDeg * Mathf.Deg2Rad;
                Vector3 tickPos = new Vector3(-Mathf.Sin(rad) * radius * 0.80f, Mathf.Cos(rad) * radius * 0.80f, -0.005f);
                CreatePart(PrimitiveType.Cube, $"Tick_{t}", dialRoot,
                    tickPos, new Vector3(0f, 0f, angDeg), new Vector3(0.004f, 0.012f, 0.003f), amberMat);
            }

            // Rotating pivot for the live glowing amber needle
            var needlePivot = new GameObject($"{dialName}NeedlePivot").transform;
            needlePivot.SetParent(dialRoot, false);
            needlePivot.localPosition = new Vector3(0f, 0f, -0.009f);
            needlePivot.localRotation = Quaternion.Euler(0f, 0f, 128f);

            CreatePart(PrimitiveType.Cube, "NeedleBlade", needlePivot,
                new Vector3(0f, radius * 0.36f, 0f), Vector3.zero, new Vector3(0.0045f, radius * 0.72f, 0.003f), amberMat);
            CreatePart(PrimitiveType.Cylinder, "NeedleCap", needlePivot,
                Vector3.zero, new Vector3(90f, 0f, 0f), new Vector3(0.016f, 0.006f, 0.016f), faceMat);

            return needlePivot;
        }

        /// <summary>
        /// Builds sleek Left & Right BMW M-style side wing mirrors positioned cleanly inside the First-Person driver's
        /// field of view, powered by ultra-lightweight staggered rear-facing RenderTexture cameras (SideMirrorController).
        /// </summary>
        private static void BuildSideMirrors(Transform bodyRoot, Bounds carBounds, int catalogId, ref CarVisualRefs refs)
        {
            if (refs.CockpitCameraAnchor == null) return;

            Vector3 eyePos = refs.CockpitCameraAnchor.localPosition;

            // Dedicated root toggled on/off with First-Person View (works for ALL 4 BMWs including M4 GT3 EVO!)
            var mirrorsRoot = new GameObject("CockpitSideMirrors");
            mirrorsRoot.transform.SetParent(bodyRoot, false);
            mirrorsRoot.transform.localPosition = Vector3.zero;
            mirrorsRoot.transform.localRotation = Quaternion.identity;

            Material housingMat = (catalogId == 3)
                ? MaterialLibrary.CreateLit(new Color(0.14f, 0.14f, 0.16f), 0.25f, 0.55f)
                : MaterialLibrary.CreateLit(new Color(0.08f, 0.09f, 0.11f), 0.35f, 0.72f);
            Material trimMat = MaterialLibrary.CreateLit(new Color(0.24f, 0.27f, 0.32f), 0.70f, 0.75f);

            // Left Wing Mirror (driver door side, angled directly toward driver's eyes)
            Vector3 leftMirrorPos = eyePos + new Vector3(-0.46f, -0.095f, 0.66f);
            Renderer leftGlass = BuildSingleWingMirror(
                mirrorsRoot.transform, "SideMirror_Left", leftMirrorPos, eyePos,
                glassW: 0.185f, glassH: 0.112f, isLeft: true, housingMat, trimMat);

            // Right Wing Mirror (passenger door side, scaled slightly larger for crisp readability across cabin)
            Vector3 rightMirrorPos = eyePos + new Vector3(0.62f, -0.095f, 0.84f);
            Renderer rightGlass = BuildSingleWingMirror(
                mirrorsRoot.transform, "SideMirror_Right", rightMirrorPos, eyePos,
                glassW: 0.225f, glassH: 0.132f, isLeft: false, housingMat, trimMat);

            // Top-Center Frameless Interior Rear-View Mirror at upper windshield (realistic 3-mirror BMW cockpit!)
            Vector3 centerMirrorPos = eyePos + new Vector3(0.18f, 0.205f, 0.58f);
            Renderer centerGlass = BuildCenterRearMirror(
                mirrorsRoot.transform, centerMirrorPos, eyePos, housingMat, trimMat);

            // Rear-facing side mirror cameras mounted cleanly outside left & right doors (zero self-body obstruction!)
            float camX = Mathf.Max(0.95f, carBounds.extents.x + 0.14f);
            float camY = Mathf.Clamp(eyePos.y - 0.06f, 0.78f, 1.15f);
            float camZ = eyePos.z + 0.34f;

            var leftCamGo = new GameObject("SideMirrorCamera_Left");
            leftCamGo.transform.SetParent(bodyRoot, false);
            leftCamGo.transform.localPosition = new Vector3(-camX, camY, camZ);
            leftCamGo.transform.localRotation = Quaternion.Euler(2.5f, 191f, 0f); // Backward + slightly outward left
            var leftCam = leftCamGo.AddComponent<Camera>();

            var rightCamGo = new GameObject("SideMirrorCamera_Right");
            rightCamGo.transform.SetParent(bodyRoot, false);
            rightCamGo.transform.localPosition = new Vector3(camX, camY, camZ);
            rightCamGo.transform.localRotation = Quaternion.Euler(2.5f, 169f, 0f); // Backward + slightly outward right
            var rightCam = rightCamGo.AddComponent<Camera>();

            // Center rear-view camera mounted cleanly just behind the roof edge looking straight back!
            var centerCamGo = new GameObject("CenterMirrorCamera");
            centerCamGo.transform.SetParent(bodyRoot, false);
            centerCamGo.transform.localPosition = new Vector3(0f, carBounds.max.y + 0.06f, carBounds.min.z + 0.72f);
            centerCamGo.transform.localRotation = Quaternion.Euler(3.2f, 180f, 0f);
            var centerCam = centerCamGo.AddComponent<Camera>();

            var ctrl = bodyRoot.gameObject.AddComponent<SideMirrorController>();
            ctrl.Initialize(leftCam, rightCam, leftGlass, rightGlass, mirrorsRoot, centerCam, centerGlass);
            refs.SideMirrors = ctrl;

            // Subtle warm Nighttime Cabin Ambient Backlight so steering wheel & gauges glow cleanly at Night!
            var dashGlowGo = new GameObject("CockpitNightGlow");
            dashGlowGo.transform.SetParent(bodyRoot, false);
            dashGlowGo.transform.localPosition = eyePos + new Vector3(0.02f, -0.04f, 0.26f);
            var dashGlow = dashGlowGo.AddComponent<Light>();
            dashGlow.type = LightType.Point;
            dashGlow.range = 1.35f;
            dashGlow.intensity = 0f;
            dashGlow.shadows = LightShadows.None;
            dashGlow.enabled = false;
            dashGlow.color = (catalogId == 3)
                ? new Color(1.0f, 0.56f, 0.18f) // Warm classic BMW E34 amber cabin glow
                : (catalogId == 2
                    ? new Color(0.55f, 0.78f, 1.0f) // Cool tuner violet-blue glow
                    : new Color(0.88f, 0.93f, 1.0f)); // Crisp M-Sport cockpit glow
            refs.CockpitNightGlowLight = dashGlow;
        }

        private static Renderer BuildCenterRearMirror(
            Transform parent,
            Vector3 mirrorPos,
            Vector3 eyePos,
            Material housingMat,
            Material trimMat)
        {
            var root = new GameObject("CenterRearViewMirror").transform;
            root.SetParent(parent, false);
            root.localPosition = mirrorPos;
            root.localRotation = Quaternion.LookRotation((mirrorPos - eyePos).normalized, Vector3.up);

            float glassW = 0.215f;
            float glassH = 0.064f;

            CreatePart(PrimitiveType.Cube, "CenterMirrorHousing", root,
                new Vector3(0f, 0f, 0.012f), Vector3.zero, new Vector3(glassW + 0.014f, glassH + 0.012f, 0.018f), housingMat);
            CreatePart(PrimitiveType.Cube, "CenterMirrorBezel", root,
                new Vector3(0f, 0f, 0.003f), Vector3.zero, new Vector3(glassW + 0.006f, glassH + 0.006f, 0.004f), trimMat);
            // Windshield roof mount stem
            CreatePart(PrimitiveType.Cylinder, "CenterMirrorStem", root,
                new Vector3(0f, glassH * 0.5f + 0.028f, 0.022f), new Vector3(-28f, 0f, 0f), new Vector3(0.014f, 0.032f, 0.014f), housingMat);

            var glassGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            glassGo.name = "CenterMirrorGlass";
            glassGo.transform.SetParent(root, false);
            glassGo.transform.localPosition = new Vector3(0f, 0f, -0.001f);
            glassGo.transform.localRotation = Quaternion.identity;
            glassGo.transform.localScale = new Vector3(glassW, glassH, 1f);
            var col = glassGo.GetComponent<Collider>();
            if (col != null) Object.DestroyImmediate(col);
            return glassGo.GetComponent<Renderer>();
        }

        private static Renderer BuildSingleWingMirror(
            Transform parent,
            string mirrorName,
            Vector3 mirrorPos,
            Vector3 eyePos,
            float glassW,
            float glassH,
            bool isLeft,
            Material housingMat,
            Material trimMat)
        {
            var root = new GameObject(mirrorName).transform;
            root.SetParent(parent, false);
            root.localPosition = mirrorPos;
            // Unity's Quad front face is -Z, so pointing +Z along (mirrorPos - eyePos) aims the glass directly at the driver's eye!
            root.localRotation = Quaternion.LookRotation((mirrorPos - eyePos).normalized, Vector3.up);

            // Sleek dark carbon/gloss outer BMW M-style housing shell behind the mirror glass
            CreatePart(PrimitiveType.Cube, "MirrorHousing", root,
                new Vector3(0f, 0f, 0.015f), Vector3.zero, new Vector3(glassW + 0.024f, glassH + 0.022f, 0.024f), housingMat);

            // Subtle crisp metallic inner bezel frame around the mirror glass
            CreatePart(PrimitiveType.Cube, "MirrorBezel", root,
                new Vector3(0f, 0f, 0.004f), Vector3.zero, new Vector3(glassW + 0.010f, glassH + 0.010f, 0.006f), trimMat);

            // Aerodynamic wing-mirror mounting arm tucking down toward the door sill
            float armDirX = isLeft ? 1f : -1f;
            CreatePart(PrimitiveType.Cube, "MirrorArm", root,
                new Vector3(armDirX * (glassW * 0.48f), -glassH * 0.42f, 0.018f),
                new Vector3(0f, 0f, isLeft ? 22f : -22f),
                new Vector3(0.065f, 0.022f, 0.022f),
                housingMat);

            // Mirror reflective glass quad (faces -Z straight toward driver's eyes; UV horizontally flipped by SideMirrorController)
            var glassGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            glassGo.name = "MirrorGlass";
            glassGo.transform.SetParent(root, false);
            glassGo.transform.localPosition = new Vector3(0f, 0f, -0.001f);
            glassGo.transform.localRotation = Quaternion.identity;
            glassGo.transform.localScale = new Vector3(glassW, glassH, 1f);
            var col = glassGo.GetComponent<Collider>();
            if (col != null) Object.DestroyImmediate(col);

            return glassGo.GetComponent<Renderer>();
        }

        private static GameObject CreatePart(
            PrimitiveType type,
            string name,
            Transform parent,
            Vector3 localPos,
            Vector3 localEuler,
            Vector3 localScale,
            Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(localEuler);
            go.transform.localScale = localScale;

            var col = go.GetComponent<Collider>();
            if (col != null) Object.DestroyImmediate(col);

            var r = go.GetComponent<Renderer>();
            if (r != null)
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            return go;
        }
    }
}
