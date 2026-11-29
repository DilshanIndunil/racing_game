using UnityEngine;

namespace RacingGame
{
    /// <summary>
    /// Real-world inspired physics & performance specification for each car in the roster.
    /// Drives Newtonian engine torque, gearing, aero drag/downforce, braking, tire grip, and suspension feel.
    /// </summary>
    public class CarPhysicsSpec
    {
        public int CatalogId;
        public string DisplayName;
        public string FullTitle;
        public string Tagline;
        public string FallbackFbxPath;
        public Color MinimapColor;

        // Real-world display specs
        public int Horsepower;
        public float MassKg;

        // Engine & Drivetrain
        public float PeakTorqueNm;       // Real peak engine torque (Nm)
        public float IdleRpm;
        public float RedlineRpm;
        public float UpshiftRpm;
        public float DownshiftRpm;
        public float ShiftDurationSec;   // Realistic brief torque cut on gear change
        public float ThrottleResponse;   // Engine/turbo responsiveness (1/sec)
        public float TurboBoostFactor;   // Extra mid-high RPM turbo surge (0..0.35)
        public float[] GearRatios;       // 6 forward gears
        public float FinalDriveRatio;
        public float WheelRadius;        // Meters
        public float EnginePitchOffset;  // Unique exhaust note per car

        // Aerodynamics
        public float DragCoeff;          // Cd (air resistance)
        public float FrontalArea;        // m^2
        public float DownforceCoeff;     // Cl (speed-squared vertical downforce)
        public float TopSpeedKmh;        // Approximate real top speed for telemetry/AI

        // Braking & Tires
        public float MaxBrakeForceN;     // Total braking force (Newtons)
        public float TireGripMu;         // Peak tire friction coefficient (μ)
        public float CorneringStiffness; // Lateral slip resistance
        public float DriftGripScale;     // Fraction of rear grip retained while drifting
        public float MaxSteerAngleDeg;   // Steering authority at low speed
        public float HighSpeedSteerDrop; // Stability taper at 250+ km/h

        // Suspension & Wheel Geometry
        public float SuspensionStiffness; // Higher = flatter cornering (GT3), lower = more body roll (E34)
        public float SuspensionTravel;    // Per-wheel vertical travel (m) over curbs & bumps
        public float FrontWeightBias;     // Static front axle weight share (e.g. 0.52 = 52/48)
        public float FrontAeroShare;      // Front downforce share (rear wing gets remainder)
        public float CenterOfGravityHeight; // Meters above ground (drives real weight transfer!)
        public float FrontCamberDeg;      // Negative camber (top of tire tilted inward)
        public float RearCamberDeg;
        public float NitroPowerBoost;     // Extra torque multiplier when boosting
        public float NitroDriftCharge;    // How fast drifting recharges Boost

        // Normalized UI Stat Bars (0..1)
        public float StatSpeed;
        public float StatAccel;
        public float StatBraking;
        public float StatHandling;

        public float TopSpeedMs => TopSpeedKmh / 3.6f;

        /// <summary>
        /// Evaluates realistic torque multiplier [0.45..1.0] across the RPM rev range.
        /// </summary>
        public float EvaluateTorqueCurve(float rpm)
        {
            float t = Mathf.Clamp01((rpm - IdleRpm) / Mathf.Max(100f, RedlineRpm - IdleRpm));
            // Smooth twin-turbo inline-6 torque plateau: builds from idle, strong mid-range, tapers slightly at redline
            float lowBuild = Mathf.SmoothStep(0.52f, 1.0f, Mathf.Clamp01(t / 0.34f));
            float topTaper = Mathf.Lerp(1.0f, 0.80f, Mathf.Clamp01((t - 0.78f) / 0.22f));
            float turboSurge = 1f + TurboBoostFactor * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 0.25f) / 0.35f));
            return lowBuild * topTaper * turboSurge;
        }

        public static CarPhysicsSpec[] CreateAllSpecs()
        {
            return new[]
            {
                // 0: BMW M4 CSL — Balanced Track-Focused Carbon GT
                new CarPhysicsSpec
                {
                    CatalogId = 0,
                    DisplayName = "M4 CSL",
                    FullTitle = "BMW M4 CSL",
                    Tagline = "Carbon-ceramic brakes, twin-turbo punch & razor-balanced track grip",
                    FallbackFbxPath = "Assets/Models/Cars/BMW_M4CSL/bmwm8CarSave001.fbx",
                    MinimapColor = new Color(0.92f, 0.16f, 0.22f),
                    Horsepower = 543,
                    MassKg = 1625f,
                    PeakTorqueNm = 690f,
                    IdleRpm = 950f,
                    RedlineRpm = 7600f,
                    UpshiftRpm = 7300f,
                    DownshiftRpm = 3400f,
                    ShiftDurationSec = 0.09f,
                    ThrottleResponse = 7.2f,
                    TurboBoostFactor = 0.14f,
                    GearRatios = new[] { 3.55f, 2.32f, 1.68f, 1.29f, 1.02f, 0.82f },
                    FinalDriveRatio = 3.38f,
                    WheelRadius = 0.34f,
                    EnginePitchOffset = 1.0f,
                    DragCoeff = 0.32f,
                    FrontalArea = 2.26f,
                    DownforceCoeff = 0.55f,
                    TopSpeedKmh = 307f,
                    MaxBrakeForceN = 28500f,
                    TireGripMu = 1.44f,
                    CorneringStiffness = 10.8f,
                    DriftGripScale = 0.28f,
                    MaxSteerAngleDeg = 106f,
                    HighSpeedSteerDrop = 0.52f,
                    SuspensionStiffness = 1.15f,
                    SuspensionTravel = 0.12f,
                    FrontWeightBias = 0.52f,
                    FrontAeroShare = 0.44f,
                    CenterOfGravityHeight = 0.48f,
                    FrontCamberDeg = -1.8f,
                    RearCamberDeg = -1.6f,
                    NitroPowerBoost = 1.42f,
                    NitroDriftCharge = 19f,
                    StatSpeed = 0.96f,
                    StatAccel = 0.88f,
                    StatBraking = 0.90f,
                    StatHandling = 0.88f
                },

                // 1: BMW M4 GT3 EVO — Pure FIA GT3 Race Car (Downforce & Braking King)
                new CarPhysicsSpec
                {
                    CatalogId = 1,
                    DisplayName = "M4 GT3 EVO",
                    FullTitle = "BMW M4 GT3 EVO",
                    Tagline = "Lightweight race chassis, huge wing downforce & endurance slick brakes",
                    FallbackFbxPath = "Assets/Models/Cars/BMW_M4_GT3_EVO/BMW_M4_GT3_EVO.fbx",
                    MinimapColor = new Color(0.04f, 0.78f, 0.72f),
                    Horsepower = 590,
                    MassKg = 1300f,
                    PeakTorqueNm = 710f,
                    IdleRpm = 1200f,
                    RedlineRpm = 8000f,
                    UpshiftRpm = 7700f,
                    DownshiftRpm = 3800f,
                    ShiftDurationSec = 0.055f, // Sequential race gearbox!
                    ThrottleResponse = 10.5f,
                    TurboBoostFactor = 0.10f,
                    GearRatios = new[] { 3.35f, 2.28f, 1.66f, 1.28f, 1.03f, 0.84f },
                    FinalDriveRatio = 3.45f,
                    WheelRadius = 0.34f,
                    EnginePitchOffset = 1.18f,
                    DragCoeff = 0.42f,          // Higher wing drag
                    FrontalArea = 2.34f,
                    DownforceCoeff = 1.42f,     // Massive GT3 aero downforce!
                    TopSpeedKmh = 296f,
                    MaxBrakeForceN = 32500f,    // Brutal late-braking power
                    TireGripMu = 1.68f,         // Racing slicks
                    CorneringStiffness = 13.5f,
                    DriftGripScale = 0.36f,     // Prefers clean grip racing lines
                    MaxSteerAngleDeg = 112f,
                    HighSpeedSteerDrop = 0.56f,
                    SuspensionStiffness = 1.65f, // Stiff race suspension, flat cornering
                    SuspensionTravel = 0.08f,
                    FrontWeightBias = 0.50f,
                    FrontAeroShare = 0.38f,     // Huge rear GT3 wing plants rear axle!
                    CenterOfGravityHeight = 0.41f,
                    FrontCamberDeg = -3.0f,     // Aggressive race camber
                    RearCamberDeg = -2.2f,
                    NitroPowerBoost = 1.38f,
                    NitroDriftCharge = 16f,
                    StatSpeed = 0.91f,
                    StatAccel = 0.96f,
                    StatBraking = 1.00f,
                    StatHandling = 1.00f
                },

                // 2: BMW M2 G87 ZACOE — Agile Widebody Launch & Cornering Tuner
                new CarPhysicsSpec
                {
                    CatalogId = 2,
                    DisplayName = "M2 ZACOE",
                    FullTitle = "BMW M2 G87 ZACOE",
                    Tagline = "Explosive low-end torque, short-wheelbase agility & crisp street drifts",
                    FallbackFbxPath = "Assets/Models/Cars/BMW_M2_G87_ZACOE/BMW_M2_G87_ZACOE.fbx",
                    MinimapColor = new Color(0.68f, 0.28f, 0.98f),
                    Horsepower = 525,
                    MassKg = 1660f,
                    PeakTorqueNm = 720f,        // Punchy tuned street torque!
                    IdleRpm = 900f,
                    RedlineRpm = 7400f,
                    UpshiftRpm = 7100f,
                    DownshiftRpm = 3100f,
                    ShiftDurationSec = 0.10f,
                    ThrottleResponse = 8.4f,
                    TurboBoostFactor = 0.20f,
                    GearRatios = new[] { 3.75f, 2.44f, 1.75f, 1.33f, 1.05f, 0.85f },
                    FinalDriveRatio = 3.48f,
                    WheelRadius = 0.335f,
                    EnginePitchOffset = 0.95f,
                    DragCoeff = 0.35f,
                    FrontalArea = 2.30f,
                    DownforceCoeff = 0.42f,
                    TopSpeedKmh = 288f,
                    MaxBrakeForceN = 26000f,
                    TireGripMu = 1.36f,
                    CorneringStiffness = 10.2f,
                    DriftGripScale = 0.24f,     // Snappy, controllable widebody drifts
                    MaxSteerAngleDeg = 118f,    // Short wheelbase = fastest turn-in!
                    HighSpeedSteerDrop = 0.48f,
                    SuspensionStiffness = 1.05f,
                    SuspensionTravel = 0.13f,
                    FrontWeightBias = 0.53f,
                    FrontAeroShare = 0.45f,
                    CenterOfGravityHeight = 0.50f,
                    FrontCamberDeg = -2.2f,
                    RearCamberDeg = -2.0f,
                    NitroPowerBoost = 1.46f,
                    NitroDriftCharge = 22f,
                    StatSpeed = 0.86f,
                    StatAccel = 0.92f,
                    StatBraking = 0.84f,
                    StatHandling = 0.90f
                },

                // 3: BMW E34 STANCE — Classic Turbo Sleeper & Drift Legend
                new CarPhysicsSpec
                {
                    CatalogId = 3,
                    DisplayName = "E34 STANCE",
                    FullTitle = "BMW E34 STANCE",
                    Tagline = "Classic turbo spool surge, plush suspension & effortless long drifts (+Boost)",
                    FallbackFbxPath = "Assets/Models/Cars/BMW_E34_Stance/BMW_E34_Stance.fbx",
                    MinimapColor = new Color(0.96f, 0.78f, 0.18f),
                    Horsepower = 470,
                    MassKg = 1560f,
                    PeakTorqueNm = 620f,
                    IdleRpm = 850f,
                    RedlineRpm = 7200f,
                    UpshiftRpm = 6900f,
                    DownshiftRpm = 2900f,
                    ShiftDurationSec = 0.14f,   // Classic manual-style shift pause!
                    ThrottleResponse = 5.4f,    // Classic turbo spool build-up
                    TurboBoostFactor = 0.30f,   // Big mid-range turbo kick!
                    GearRatios = new[] { 3.68f, 2.36f, 1.68f, 1.28f, 1.00f, 0.82f },
                    FinalDriveRatio = 3.42f,
                    WheelRadius = 0.33f,
                    EnginePitchOffset = 0.82f,  // Deeper classic inline-6 rumble
                    DragCoeff = 0.34f,
                    FrontalArea = 2.18f,
                    DownforceCoeff = 0.20f,
                    TopSpeedKmh = 274f,
                    MaxBrakeForceN = 22500f,    // Longer classic braking distance
                    TireGripMu = 1.22f,         // Playful rear-wheel slip
                    CorneringStiffness = 8.4f,
                    DriftGripScale = 0.21f,     // Long buttery powerslides!
                    MaxSteerAngleDeg = 114f,
                    HighSpeedSteerDrop = 0.45f,
                    SuspensionStiffness = 0.72f, // Noticeable classic body roll & squat
                    SuspensionTravel = 0.16f,
                    FrontWeightBias = 0.51f,
                    FrontAeroShare = 0.48f,
                    CenterOfGravityHeight = 0.54f,
                    FrontCamberDeg = -4.0f,     // Authentic Stance negative camber!
                    RearCamberDeg = -4.8f,
                    NitroPowerBoost = 1.54f,    // Huge sleeper Nitro surge!
                    NitroDriftCharge = 28f,     // Charges Boost fastest while drifting!
                    StatSpeed = 0.78f,
                    StatAccel = 0.80f,
                    StatBraking = 0.74f,
                    StatHandling = 0.82f
                }
            };
        }
    }
}
