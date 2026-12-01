using UnityEngine;

namespace RacingGame
{
    public struct CarVisualRefs
    {
        public Transform VisualBody;
        public Transform[] WheelSuspensionPivots;
        public Vector3[] WheelRestLocalPositions;
        public Transform[] FrontWheelSteerPivots;
        public Transform[] AllWheelSpinMeshes;
        public Renderer[] BrakeLightRenderers;
        public Material[] BrakeEmissiveMaterials;
        public Material[] BrakeRotorMaterials;
        public GameObject[] NitroFlames;
        public GameObject[] BackfireFlashes;
        public TrailRenderer[] SkidTrails;
        public ParticleSystem[] DriftSmokeParticles;
        public ParticleSystem CollisionSparks;
        public GameObject[] HeadlightBeamCones;
        public Light CockpitNightGlowLight;
        public Light BrakeGlowLight;
        public Light NitroGlowLight;
        public Light[] HeadlightLights;
        public Material BrakeOffMat;
        public Material BrakeOnMat;

        // First-Person Cockpit View (per-vehicle steering wheel, live gauges, & crystal-clear windshield toggle)
        public Transform CockpitCameraAnchor;
        public GameObject CockpitRigRoot;
        public Transform SteeringWheelPivot;
        public Quaternion SteeringWheelRestLocalRot;
        public float MaxSteeringWheelAngleDeg;
        public Material[] CockpitRpmLedMaterials;
        public Transform CockpitSpeedNeedle;
        public Transform CockpitTachNeedle;
        public Material[] WindowGlassMaterials;
        public Color[] WindowGlassExteriorColors;
        public Renderer[] InteriorHideInFirstPerson;
        public SideMirrorController SideMirrors;
    }

    /// <summary>
    /// Procedurally assembles a sleek stylized GT sports car with animated wheels,
    /// brake lights, nitro exhaust flames, tire skid trails, and drift smoke.
    /// </summary>
    public static class CarMeshBuilder
    {
        public static CarVisualRefs BuildCarVisuals(Transform root, Color bodyColor, Color stripeColor)
        {
            var refs = new CarVisualRefs
            {
                FrontWheelSteerPivots = new Transform[2],
                AllWheelSpinMeshes = new Transform[4],
                BrakeLightRenderers = new Renderer[2],
                NitroFlames = new GameObject[2],
                SkidTrails = new TrailRenderer[2],
                DriftSmokeParticles = new ParticleSystem[2]
            };

            Material paintMat = MaterialLibrary.CreateLit(bodyColor, 0.45f, 0.78f);
            Material stripeMat = MaterialLibrary.CreateLit(stripeColor, 0.2f, 0.7f);
            Material carbonMat = MaterialLibrary.CreateLit(new Color(0.11f, 0.12f, 0.14f), 0.3f, 0.45f);
            Material glassMat = MaterialLibrary.CreateLit(new Color(0.08f, 0.14f, 0.22f), 0.2f, 0.92f);
            Material tireMat = MaterialLibrary.CreateLit(new Color(0.09f, 0.09f, 0.1f), 0f, 0.15f);
            Material rimMat = MaterialLibrary.CreateLit(new Color(0.82f, 0.85f, 0.9f), 0.85f, 0.8f);
            Material headlightMat = MaterialLibrary.CreateEmissive(Color.white, new Color(2.4f, 2.3f, 1.9f), 0.9f);
            Material flameMat = MaterialLibrary.CreateEmissive(
                new Color(0.2f, 0.85f, 1f), new Color(0.4f, 2.2f, 3.2f), 0.5f);

            refs.BrakeOffMat = MaterialLibrary.CreateEmissive(
                new Color(0.55f, 0.05f, 0.05f), new Color(0.45f, 0.03f, 0.03f), 0.6f);
            refs.BrakeOnMat = MaterialLibrary.CreateEmissive(
                new Color(1f, 0.1f, 0.08f), new Color(3.2f, 0.25f, 0.15f), 0.8f);

            // Body container (tilts during acceleration/braking/cornering)
            var bodyRoot = new GameObject("VisualBody").transform;
            bodyRoot.SetParent(root, false);
            bodyRoot.localPosition = Vector3.zero;
            refs.VisualBody = bodyRoot;

            // Main lower chassis
            AddBox(bodyRoot, "LowerChassis", new Vector3(0f, 0.52f, 0f), new Vector3(1.96f, 0.52f, 4.35f), paintMat);

            // Sculpted hood (slightly lower & sloped forward)
            var hood = AddBox(bodyRoot, "Hood", new Vector3(0f, 0.74f, 1.15f), new Vector3(1.78f, 0.24f, 1.85f), paintMat);
            hood.transform.localRotation = Quaternion.Euler(5f, 0f, 0f);

            // Center racing stripe
            AddBox(bodyRoot, "RacingStripeHood", new Vector3(0f, 0.865f, 1.15f), new Vector3(0.36f, 0.03f, 1.82f), stripeMat)
                .transform.localRotation = Quaternion.Euler(5f, 0f, 0f);
            AddBox(bodyRoot, "RacingStripeRear", new Vector3(0f, 0.81f, -1.55f), new Vector3(0.36f, 0.03f, 1.15f), stripeMat);

            // Rear deck
            AddBox(bodyRoot, "RearDeck", new Vector3(0f, 0.76f, -1.48f), new Vector3(1.86f, 0.26f, 1.25f), paintMat);

            // Cabin / Cockpit
            AddBox(bodyRoot, "CabinRoof", new Vector3(0f, 1.14f, -0.22f), new Vector3(1.48f, 0.48f, 1.65f), glassMat);
            AddBox(bodyRoot, "RoofPanel", new Vector3(0f, 1.38f, -0.25f), new Vector3(1.38f, 0.07f, 1.28f), paintMat);
            AddBox(bodyRoot, "RoofStripe", new Vector3(0f, 1.42f, -0.25f), new Vector3(0.34f, 0.02f, 1.26f), stripeMat);

            // Sloped windshield
            var windshield = AddBox(bodyRoot, "Windshield", new Vector3(0f, 1.07f, 0.66f), new Vector3(1.44f, 0.44f, 0.52f), glassMat);
            windshield.transform.localRotation = Quaternion.Euler(-38f, 0f, 0f);

            // Front splitter, side skirts, rear diffuser
            AddBox(bodyRoot, "FrontSplitter", new Vector3(0f, 0.25f, 2.22f), new Vector3(2.04f, 0.1f, 0.48f), carbonMat);
            AddBox(bodyRoot, "LeftSkirt", new Vector3(-0.98f, 0.26f, 0f), new Vector3(0.14f, 0.14f, 2.5f), carbonMat);
            AddBox(bodyRoot, "RightSkirt", new Vector3(0.98f, 0.26f, 0f), new Vector3(0.14f, 0.14f, 2.5f), carbonMat);
            AddBox(bodyRoot, "RearDiffuser", new Vector3(0f, 0.27f, -2.18f), new Vector3(1.82f, 0.2f, 0.34f), carbonMat);

            // Rear GT Spoiler Wing
            AddBox(bodyRoot, "SpoilerStrutL", new Vector3(-0.66f, 1.04f, -1.92f), new Vector3(0.08f, 0.44f, 0.28f), carbonMat);
            AddBox(bodyRoot, "SpoilerStrutR", new Vector3(0.66f, 1.04f, -1.92f), new Vector3(0.08f, 0.44f, 0.28f), carbonMat);
            var wing = AddBox(bodyRoot, "SpoilerWing", new Vector3(0f, 1.26f, -1.98f), new Vector3(2.02f, 0.08f, 0.42f), carbonMat);
            wing.transform.localRotation = Quaternion.Euler(7f, 0f, 0f);
            AddBox(bodyRoot, "SpoilerEndL", new Vector3(-1.02f, 1.26f, -1.98f), new Vector3(0.05f, 0.28f, 0.48f), paintMat);
            AddBox(bodyRoot, "SpoilerEndR", new Vector3(1.02f, 1.26f, -1.98f), new Vector3(0.05f, 0.28f, 0.48f), paintMat);

            // Headlights
            AddBox(bodyRoot, "HeadlightL", new Vector3(-0.68f, 0.62f, 2.18f), new Vector3(0.42f, 0.16f, 0.12f), headlightMat);
            AddBox(bodyRoot, "HeadlightR", new Vector3(0.68f, 0.62f, 2.18f), new Vector3(0.42f, 0.16f, 0.12f), headlightMat);

            // Brake / Tail lights
            refs.BrakeLightRenderers[0] = AddBox(bodyRoot, "TaillightL", new Vector3(-0.66f, 0.66f, -2.18f), new Vector3(0.48f, 0.16f, 0.1f), refs.BrakeOffMat).GetComponent<Renderer>();
            refs.BrakeLightRenderers[1] = AddBox(bodyRoot, "TaillightR", new Vector3(0.66f, 0.66f, -2.18f), new Vector3(0.48f, 0.16f, 0.1f), refs.BrakeOffMat).GetComponent<Renderer>();

            // Exhaust pipes + Nitro Flames
            for (int i = 0; i < 2; i++)
            {
                float x = (i == 0) ? -0.45f : 0.45f;
                var pipe = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                pipe.name = $"Exhaust_{i}";
                pipe.transform.SetParent(bodyRoot, false);
                pipe.transform.localPosition = new Vector3(x, 0.30f, -2.22f);
                pipe.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                pipe.transform.localScale = new Vector3(0.16f, 0.14f, 0.16f);
                pipe.GetComponent<Renderer>().sharedMaterial = rimMat;
                RemoveCollider(pipe);

                var flame = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                flame.name = $"NitroFlame_{i}";
                flame.transform.SetParent(bodyRoot, false);
                flame.transform.localPosition = new Vector3(x, 0.30f, -2.75f);
                flame.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                flame.transform.localScale = new Vector3(0.22f, 0.55f, 0.22f);
                flame.GetComponent<Renderer>().sharedMaterial = flameMat;
                RemoveCollider(flame);
                flame.SetActive(false);
                refs.NitroFlames[i] = flame;
            }

            // 4 Wheels
            Vector3[] wheelOffsets =
            {
                new Vector3(-0.98f, 0.38f,  1.38f), // Front Left
                new Vector3( 0.98f, 0.38f,  1.38f), // Front Right
                new Vector3(-0.98f, 0.38f, -1.32f), // Rear Left
                new Vector3( 0.98f, 0.38f, -1.32f), // Rear Right
            };

            Material skidMat = MaterialLibrary.CreateTransparentUnlit(new Color(0.05f, 0.05f, 0.06f, 0.55f));
            Material smokeMat = MaterialLibrary.CreateTransparentUnlit(
                new Color(0.88f, 0.9f, 0.94f, 0.42f), MaterialLibrary.CreateSoftCircleTexture());

            for (int i = 0; i < 4; i++)
            {
                var pivot = new GameObject($"WheelPivot_{i}").transform;
                pivot.SetParent(root, false);
                pivot.localPosition = wheelOffsets[i];

                if (i < 2) refs.FrontWheelSteerPivots[i] = pivot;

                var spin = new GameObject($"WheelSpin_{i}").transform;
                spin.SetParent(pivot, false);
                refs.AllWheelSpinMeshes[i] = spin;

                // Tire cylinder rotated along X axis
                var tire = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                tire.name = "Tire";
                tire.transform.SetParent(spin, false);
                tire.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                tire.transform.localScale = new Vector3(0.76f, 0.22f, 0.76f);
                tire.GetComponent<Renderer>().sharedMaterial = tireMat;
                RemoveCollider(tire);

                // Rim
                var rim = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                rim.name = "Rim";
                rim.transform.SetParent(spin, false);
                rim.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                rim.transform.localScale = new Vector3(0.46f, 0.24f, 0.46f);
                rim.GetComponent<Renderer>().sharedMaterial = rimMat;
                RemoveCollider(rim);

                // Rim spoke bar so wheel spin is visibly noticeable!
                var spoke = GameObject.CreatePrimitive(PrimitiveType.Cube);
                spoke.name = "Spoke";
                spoke.transform.SetParent(spin, false);
                spoke.transform.localScale = new Vector3(0.50f, 0.11f, 0.44f);
                spoke.GetComponent<Renderer>().sharedMaterial = carbonMat;
                RemoveCollider(spoke);

                // Rear wheels get skid mark trails & drift smoke
                if (i >= 2)
                {
                    int rearIdx = i - 2;
                    var trailGo = new GameObject($"SkidTrail_{rearIdx}");
                    trailGo.transform.SetParent(pivot, false);
                    trailGo.transform.localPosition = new Vector3(0f, -0.34f, 0f);

                    var tr = trailGo.AddComponent<TrailRenderer>();
                    tr.time = 2.8f;
                    tr.startWidth = 0.34f;
                    tr.endWidth = 0.28f;
                    tr.minVertexDistance = 0.25f;
                    tr.material = skidMat;
                    tr.emitting = false;
                    tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    refs.SkidTrails[rearIdx] = tr;

                    var smokeGo = new GameObject($"DriftSmoke_{rearIdx}");
                    smokeGo.transform.SetParent(pivot, false);
                    smokeGo.transform.localPosition = new Vector3(0f, -0.22f, -0.25f);
                    var ps = smokeGo.AddComponent<ParticleSystem>();
                    ConfigureSmokeParticleSystem(ps, smokeMat);
                    refs.DriftSmokeParticles[rearIdx] = ps;
                }
            }

            return refs;
        }

        internal static void ConfigureSmokeParticleSystem(ParticleSystem ps, Material smokeMat)
        {
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.55f, 1.15f);
            main.startColor = new Color(0.92f, 0.93f, 0.96f, 0.45f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 60;

            var emission = ps.emission;
            emission.rateOverTime = 0f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.18f;

            var sizeOverLifetime = ps.sizeOverLifetime;
            sizeOverLifetime.enabled = true;
            sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 2.2f));

            var colorOverLifetime = ps.colorOverLifetime;
            colorOverLifetime.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.8f, 0.82f, 0.85f), 1f) },
                new[] { new GradientAlphaKey(0.45f, 0f), new GradientAlphaKey(0f, 1f) }
            );
            colorOverLifetime.color = grad;

            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = smokeMat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        internal static void ConfigureSparkParticleSystem(ParticleSystem ps, Material sparkMat)
        {
            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.48f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(6f, 18f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.045f, 0.10f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.92f, 0.55f, 1f),
                new Color(1.0f, 0.46f, 0.08f, 1f));
            main.gravityModifier = 1.65f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 80;

            var emission = ps.emission;
            emission.rateOverTime = 0f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Hemisphere;
            shape.radius = 0.16f;

            var colorOverLifetime = ps.colorOverLifetime;
            colorOverLifetime.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.96f, 0.72f), 0f), new GradientColorKey(new Color(1f, 0.35f, 0.04f), 0.7f), new GradientColorKey(new Color(0.5f, 0.1f, 0.02f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.85f, 0.65f), new GradientAlphaKey(0f, 1f) }
            );
            colorOverLifetime.color = grad;

            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = 0.065f;
            renderer.lengthScale = 2.2f;
            renderer.sharedMaterial = sparkMat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        private static GameObject AddBox(Transform parent, string name, Vector3 localPos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            RemoveCollider(go);
            return go;
        }

        private static void RemoveCollider(GameObject go)
        {
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Object.Destroy(col);
                else Object.DestroyImmediate(col);
            }
        }
    }
}
