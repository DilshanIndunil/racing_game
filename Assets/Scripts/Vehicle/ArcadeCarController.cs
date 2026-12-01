using System;
using System.Collections.Generic;
using UnityEngine;

namespace RacingGame
{
    /// <summary>
    /// Realistic sim-cade Newtonian vehicle physics controller driven by per-car CarPhysicsSpec:
    /// - Real mass, torque curve, 6-speed gearbox with shift torque-cut & exhaust backfire pops
    /// - Aerodynamic drag & front/rear downforce split (v^2)
    /// - Dynamic 4-corner weight transfer (trail braking, launch squat, cornering roll)
    /// - Pacejka-inspired front/rear slip-angle grip (natural understeer & RWD power-oversteer)
    /// - Per-wheel 4-corner raycast suspension travel, Ackermann steering, sport camber,
    ///   per-wheel spin velocity (RWD wheelspin, differential, ABS pulses), and glowing hot brake rotors
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class ArcadeCarController : MonoBehaviour
    {
        [Header("Identity & Spec")]
        public string RacerName = "M4 CSL";
        public Color BodyColor = new Color(0.90f, 0.14f, 0.18f);
        public Color StripeColor = Color.white;
        public bool IsPlayer = false;
        public int PlayerIndex = 0; // 0 = AI, 1 = Player 1, 2 = Player 2
        public CarPhysicsSpec Spec { get; private set; }

        [Header("Nitro")]
        public float MaxNitro = 100f;
        public float NitroDrainRate = 28f;
        public float NitroPassiveChargeRate = 2.0f;

        public float MaxSpeed => Spec != null ? Spec.TopSpeedMs : 80f;

        // Smooth runtime catch-up multipliers managed by RubberBandingManager (1.0 = exact base pace)
        public float RubberBandSpeedMultiplier { get; set; } = 1f;
        public float RubberBandAccelMultiplier { get; set; } = 1f;

        // Control inputs (set by PlayerCarInput or AICarDriver)
        public float ThrottleInput { get; set; }   // -1..1
        public float SteerInput { get; set; }      // -1..1
        public bool DriftInput { get; set; }
        public bool BoostInput { get; set; }
        public bool ControlsEnabled { get; set; } = false;

        // Live Telemetry
        public float CurrentSpeed { get; private set; }
        public float SpeedKmh => Mathf.Abs(CurrentSpeed) * 3.6f;
        public float NormalizedSpeed => Mathf.Clamp01(Mathf.Abs(CurrentSpeed) / Mathf.Max(1f, MaxSpeed));
        public float Nitro { get; private set; } = 60f;
        public float NormalizedNitro => Nitro / MaxNitro;
        public bool IsGrounded { get; private set; }
        public bool IsDrifting { get; private set; }
        public bool IsBoosting { get; private set; }
        public bool IsBraking { get; private set; }
        public bool IsShifting => _shiftTimer > 0f;
        public float DriftDuration { get; private set; }
        public int CurrentGear { get; private set; } = 1;
        public float CurrentRpm { get; private set; } = 950f;
        public float NormalizedRPM { get; private set; }
        public Transform CockpitCameraAnchor => _visuals.CockpitCameraAnchor;
        public Transform VisualBodyTransform => _visuals.VisualBody;
        public bool IsCockpitViewActive { get; private set; }
        public float LongitudinalAccelG => _longitudinalAccel / Gravity;
        public float LateralAccelG => _lateralAccel / Gravity;
        public float SurfaceRumbleAmount { get; private set; }
        public bool IsOnCurbSurface { get; private set; }
        public bool IsOffTrackSurface { get; private set; }
        public float SlipstreamIntensity { get; private set; }
        public void SetSlipstreamIntensity(float value) => SlipstreamIntensity = Mathf.Clamp01(value);

        // Race Progress (updated by RaceManager)
        public int CurrentLap { get; set; } = 1;
        public int LastCheckpointIndex { get; set; } = 0;
        public float TrackDistance { get; set; } = 0f;
        public float TotalProgress { get; set; } = 0f;
        public int RacePosition { get; set; } = 1;
        public bool HasFinished { get; set; } = false;
        public float FinishTime { get; set; } = 0f;
        public float BestLapTime { get; set; } = float.MaxValue;
        public float CurrentLapStartTime { get; set; } = 0f;
        public List<float> CompletedLapTimes { get; } = new List<float>();
        public bool IsWrongWay { get; set; } = false;

        // Events for audio/camera feedback
        public event Action<float> OnCollisionImpact;
        public event Action OnBoostPadTriggered;
        public event Action OnExhaustBackfire;

        private Rigidbody _rb;
        private CarVisualRefs _visuals;
        private TrackSpline _spline;
        private int _splineHint = -1;

        // Physics state
        private float _smoothedThrottle;
        private float _prevSmoothedThrottle;
        private float _smoothedBrake;
        private float _shiftTimer;
        private float _shiftCooldown;
        private float _prevForwardSpeed;
        private float _longitudinalAccel;
        private float _lateralAccel;
        private float _currentYawRateRad;
        private float _rearWheelspinExtraMs;
        private float _brakeHeat;              // 0..1 hot brake rotor glow
        private float _backfireTimer;
        private float _boostPadTimer;
        private Vector3 _groundNormal = Vector3.up;

        // Per-wheel suspension & angular spin state (0=FL, 1=FR, 2=RL, 3=RR)
        private readonly float[] _wheelSuspOffsets = new float[4];
        private readonly float[] _wheelSuspTarget = new float[4];
        private readonly float[] _wheelSpinAngles = new float[4];

        // Visual state
        private float _currentSteerVisual;
        private float _currentRollVisual;
        private float _currentPitchVisual;
        private float _curbBumpHeave;

        private readonly RaycastHit[] _rayBuffer = new RaycastHit[8];
        private const float AirDensity = 1.225f;
        private const float Gravity = 9.81f;
        private const float DrivetrainEfficiency = 0.88f;
        private const float RollingResistanceCoeff = 0.015f;
        private const float WheelbaseMeters = 2.82f;
        private const float HalfTrackMeters = 0.88f;
        private const float ProbeOriginHeight = 0.62f;

        private static readonly Vector3[] GroundProbeOffsets =
        {
            new Vector3(-0.86f, ProbeOriginHeight,  1.35f), // FL
            new Vector3( 0.86f, ProbeOriginHeight,  1.35f), // FR
            new Vector3(-0.86f, ProbeOriginHeight, -1.35f), // RL
            new Vector3( 0.86f, ProbeOriginHeight, -1.35f), // RR
        };

        public void Initialize(TrackSpline spline, CarPhysicsSpec spec, bool isPlayer, int playerIndex = -1, bool enableRealtimeProbe = true)
        {
            _spline = spline;
            Spec = spec ?? CarPhysicsSpec.CreateAllSpecs()[0];
            RacerName = Spec.DisplayName;
            BodyColor = Spec.MinimapColor;
            StripeColor = Color.white;
            PlayerIndex = (playerIndex >= 0) ? playerIndex : (isPlayer ? 1 : 0);
            IsPlayer = PlayerIndex > 0;

            SetupPhysicsBody();
            _visuals = BuildVisualsForSpec(Spec, IsPlayer && enableRealtimeProbe, IsPlayer);
            Nitro = MaxNitro * 0.6f;
            CurrentRpm = Spec.IdleRpm;
        }

        /// <summary>
        /// Toggles interior First-Person cockpit visibility: shows this BMW's vehicle-specific steering wheel & dashboard,
        /// hides obstructing static interior shells, and makes the tinted windshield crystal-clear from inside.
        /// </summary>
        public void SetCockpitViewActive(bool active)
        {
            if (IsCockpitViewActive == active) return;
            IsCockpitViewActive = active;

            if (_visuals.CockpitRigRoot != null)
            {
                _visuals.CockpitRigRoot.SetActive(active);
            }

            if (_visuals.SideMirrors != null)
            {
                _visuals.SideMirrors.SetActive(active);
            }

            if (_visuals.InteriorHideInFirstPerson != null)
            {
                for (int i = 0; i < _visuals.InteriorHideInFirstPerson.Length; i++)
                {
                    if (_visuals.InteriorHideInFirstPerson[i] != null)
                        _visuals.InteriorHideInFirstPerson[i].enabled = !active;
                }
            }

            if (_visuals.WindowGlassMaterials != null && _visuals.WindowGlassExteriorColors != null)
            {
                for (int i = 0; i < _visuals.WindowGlassMaterials.Length && i < _visuals.WindowGlassExteriorColors.Length; i++)
                {
                    var mat = _visuals.WindowGlassMaterials[i];
                    if (mat == null) continue;
                    Color c = _visuals.WindowGlassExteriorColors[i];
                    if (active)
                    {
                        // Crystal-clear glass from driver seat so the road ahead is 100% sharp & bright
                        c = new Color(0.85f, 0.92f, 0.98f, 0.05f);
                    }
                    if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c);
                    if (mat.HasProperty("_Color")) mat.SetColor("_Color", c);
                }
            }
        }

        private CarVisualRefs BuildVisualsForSpec(CarPhysicsSpec spec, bool enableRealtimeProbe, bool buildCockpit)
        {
            var cfg = Resources.Load<PlayerCarModelConfig>("PlayerCarModelConfig");

            if (spec.CatalogId == 0)
            {
                if (cfg != null && cfg.CarModelPrefab != null)
                {
                    Color paintCol = cfg.BodyPaintColor.a > 0.01f
                        ? cfg.BodyPaintColor
                        : new Color(0.43f, 0.46f, 0.50f, 1f);
                    return CustomCarModelBuilder.BuildFromPrefab(
                        transform,
                        cfg.CarModelPrefab,
                        cfg.TargetLength > 1f ? cfg.TargetLength : 4.55f,
                        cfg.ExtraYawOffset,
                        cfg.VerticalOffset,
                        cfg.AnimateDetectedWheels,
                        cfg.EnhanceImportedMaterials,
                        paintCol,
                        enableRealtimeProbe,
                        spec.FrontCamberDeg,
                        spec.RearCamberDeg,
                        spec.CatalogId,
                        buildCockpit);
                }
            }
            else
            {
                int rivalArrIdx = spec.CatalogId - 1;
                if (cfg != null && cfg.RivalCars != null && rivalArrIdx >= 0 && rivalArrIdx < cfg.RivalCars.Length)
                {
                    var entry = cfg.RivalCars[rivalArrIdx];
                    if (entry != null && entry.CarModelPrefab != null)
                    {
                        return CustomCarModelBuilder.BuildFromPrefab(
                            transform,
                            entry.CarModelPrefab,
                            entry.TargetLength > 1f ? entry.TargetLength : 4.55f,
                            entry.ExtraYawOffset,
                            entry.VerticalOffset,
                            entry.AnimateDetectedWheels,
                            entry.EnhanceImportedMaterials,
                            null,
                            enableRealtimeProbe,
                            spec.FrontCamberDeg,
                            spec.RearCamberDeg,
                            spec.CatalogId,
                            buildCockpit);
                    }
                }
            }

#if UNITY_EDITOR
            if (!string.IsNullOrEmpty(spec.FallbackFbxPath))
            {
                var fallbackFbx = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(spec.FallbackFbxPath);
                if (fallbackFbx != null)
                {
                    return CustomCarModelBuilder.BuildFromPrefab(
                        transform, fallbackFbx, isPlayer: enableRealtimeProbe,
                        frontCamberDeg: spec.FrontCamberDeg, rearCamberDeg: spec.RearCamberDeg,
                        catalogId: spec.CatalogId, buildCockpit: buildCockpit);
                }
            }
#endif

            var fallbackRefs = CarMeshBuilder.BuildCarVisuals(transform, spec.MinimapColor, Color.white);
            if (buildCockpit && fallbackRefs.VisualBody != null)
            {
                CarCockpitBuilder.SetupCockpit(
                    fallbackRefs.VisualBody, null, new Bounds(new Vector3(0f, 0.65f, 0f), new Vector3(1.9f, 1.3f, 4.5f)),
                    spec.CatalogId, ref fallbackRefs);
            }
            return fallbackRefs;
        }

        private void SetupPhysicsBody()
        {
            _rb = GetComponent<Rigidbody>();
            _rb.mass = Spec != null ? Spec.MassKg : 1550f;
            _rb.linearDamping = 0.02f;
            _rb.angularDamping = 4.2f;
            _rb.centerOfMass = new Vector3(0f, 0.34f, 0.12f);
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;

            var col = GetComponent<BoxCollider>();
            if (col == null) col = gameObject.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.56f, 0f);
            col.size = new Vector3(2.05f, 1.10f, 4.35f);
            col.sharedMaterial = new PhysicsMaterial("CarBodyPhysics")
            {
                dynamicFriction = 0.02f,
                staticFriction = 0.02f,
                bounciness = 0.12f,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounceCombine = PhysicsMaterialCombine.Average
            };
        }

        public void ResetRaceState()
        {
            CurrentLap = 1;
            LastCheckpointIndex = 0;
            TotalProgress = 0f;
            HasFinished = false;
            FinishTime = 0f;
            BestLapTime = float.MaxValue;
            CurrentLapStartTime = 0f;
            CompletedLapTimes.Clear();
            IsWrongWay = false;
            RubberBandSpeedMultiplier = 1f;
            RubberBandAccelMultiplier = 1f;
            SlipstreamIntensity = 0f;
            SurfaceRumbleAmount = 0f;
            IsOnCurbSurface = false;
            IsOffTrackSurface = false;
            Nitro = MaxNitro * 0.65f;
            _boostPadTimer = 0f;
            _smoothedThrottle = 0f;
            _prevSmoothedThrottle = 0f;
            _smoothedBrake = 0f;
            _shiftTimer = 0f;
            _shiftCooldown = 0f;
            _prevForwardSpeed = 0f;
            _longitudinalAccel = 0f;
            _lateralAccel = 0f;
            _currentYawRateRad = 0f;
            _rearWheelspinExtraMs = 0f;
            _brakeHeat = 0f;
            _backfireTimer = 0f;
            CurrentGear = 1;
            CurrentRpm = Spec != null ? Spec.IdleRpm : 950f;
            DriftDuration = 0f;
            IsDrifting = false;
            IsBoosting = false;
            IsBraking = false;
            for (int i = 0; i < 4; i++) { _wheelSuspOffsets[i] = 0f; _wheelSuspTarget[i] = 0f; }
            ClearSkidTrails();
        }

        public void PlaceAt(Vector3 position, Quaternion rotation)
        {
            if (_rb == null) _rb = GetComponent<Rigidbody>();
            _rb.linearVelocity = Vector3.zero;
            _rb.angularVelocity = Vector3.zero;
            transform.SetPositionAndRotation(position, rotation);
            _rb.position = position;
            _rb.rotation = rotation;
            _prevForwardSpeed = 0f;
            ClearSkidTrails();
        }

        public void ResetToTrack()
        {
            if (_spline == null) return;
            _splineHint = _spline.FindClosestSampleIndex(transform.position, _splineHint);
            TrackSample s = _spline.Samples[_splineHint];
            PlaceAt(s.Position + Vector3.up * 0.45f, Quaternion.LookRotation(s.Forward, Vector3.up));
        }

        public void TriggerBoostPad(float speedImpulse, float nitroGrant)
        {
            Nitro = Mathf.Min(MaxNitro, Nitro + nitroGrant);
            _boostPadTimer = 1.0f;

            if (_rb != null)
            {
                Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, _groundNormal).normalized;
                _rb.linearVelocity += fwd * (speedImpulse * 0.72f);
            }

            OnBoostPadTriggered?.Invoke();
        }

        private void FixedUpdate()
        {
            if (_rb == null || Spec == null) return;

            UpdateFourCornerSuspension();
            ApplyRealisticHandlingPhysics(Time.fixedDeltaTime);
        }

        private void Update()
        {
            UpdateVisuals(Time.deltaTime);
        }

        private void UpdateFourCornerSuspension()
        {
            Vector3 normalSum = Vector3.zero;
            int hits = 0;
            float maxTravel = Spec != null ? Spec.SuspensionTravel : 0.12f;
            float avgBump = 0f;

            for (int i = 0; i < GroundProbeOffsets.Length; i++)
            {
                Vector3 origin = transform.TransformPoint(GroundProbeOffsets[i]);
                int count = Physics.RaycastNonAlloc(origin, -transform.up, _rayBuffer, 1.65f, ~0, QueryTriggerInteraction.Ignore);

                float closestDist = float.MaxValue;
                Vector3 bestNormal = Vector3.up;
                bool found = false;

                for (int h = 0; h < count; h++)
                {
                    var hit = _rayBuffer[h];
                    if (hit.collider == null || hit.collider.transform.IsChildOf(transform)) continue;
                    if (hit.distance < closestDist)
                    {
                        closestDist = hit.distance;
                        bestNormal = hit.normal;
                        found = true;
                    }
                }

                if (found)
                {
                    normalSum += bestNormal;
                    hits++;
                    // Exact per-wheel vertical displacement over bumps & curbs!
                    float compression = Mathf.Clamp(ProbeOriginHeight - closestDist, -maxTravel, maxTravel);
                    _wheelSuspTarget[i] = compression;
                    avgBump += compression;
                }
                else
                {
                    // Airborne wheel droops down to full extension
                    _wheelSuspTarget[i] = -maxTravel * 0.85f;
                }
            }

            IsGrounded = hits > 0;
            if (IsGrounded)
            {
                Vector3 avgNormal = (normalSum / hits).normalized;
                if (avgNormal.y > 0.65f)
                {
                    _groundNormal = Vector3.Slerp(_groundNormal, avgNormal, Time.fixedDeltaTime * 12f);
                }
                _curbBumpHeave = Mathf.Lerp(_curbBumpHeave, (avgBump / hits) * 0.45f, Time.fixedDeltaTime * 16f);
            }
            else
            {
                _groundNormal = Vector3.Slerp(_groundNormal, Vector3.up, Time.fixedDeltaTime * 4f);
                _curbBumpHeave = Mathf.Lerp(_curbBumpHeave, 0f, Time.fixedDeltaTime * 6f);
            }
        }

        private void ApplyRealisticHandlingPhysics(float dt)
        {
            float rawThrottle = ControlsEnabled ? Mathf.Clamp(ThrottleInput, -1f, 1f) : 0f;
            float steer = ControlsEnabled ? Mathf.Clamp(SteerInput, -1f, 1f) : 0f;
            bool wantDrift = ControlsEnabled && DriftInput;
            bool wantBoost = ControlsEnabled && BoostInput;

            if (_boostPadTimer > 0f) _boostPadTimer -= dt;
            if (_shiftTimer > 0f) _shiftTimer -= dt;
            if (_shiftCooldown > 0f) _shiftCooldown -= dt;
            if (_backfireTimer > 0f) _backfireTimer -= dt;

            Vector3 vel = _rb.linearVelocity;
            Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, _groundNormal).normalized;
            if (fwd.sqrMagnitude < 0.001f) fwd = transform.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;

            float forwardSpeed = Vector3.Dot(vel, fwd);
            float lateralSpeed = Vector3.Dot(vel, right);
            CurrentSpeed = forwardSpeed;

            // Smooth engine/turbo throttle & progressive brake pedal
            float targetAccel = rawThrottle > 0.02f ? rawThrottle : 0f;
            float targetBrake = (rawThrottle < -0.02f && forwardSpeed > 1.2f) ? Mathf.Abs(rawThrottle) : 0f;
            bool wantReverse = rawThrottle < -0.05f && forwardSpeed <= 1.2f;

            _prevSmoothedThrottle = _smoothedThrottle;
            // Per-player customizable acceleration tuning (1.0 = exact factory BMW response & torque)
            float accelRampMult = 1.0f;
            float accelPowerMult = 1.0f;
            if (IsPlayer)
            {
                float accelSetting = PlayerTuningSettings.GetAccelerationSensitivity(PlayerIndex);
                accelRampMult = Mathf.Lerp(0.55f, 1.45f, Mathf.InverseLerp(0.50f, 1.50f, accelSetting));
                accelPowerMult = Mathf.Lerp(0.68f, 1.32f, Mathf.InverseLerp(0.50f, 1.50f, accelSetting));
            }

            // Apply smooth rubber-banding acceleration scaling (AI lead slowdown or subtle trailing player assist)
            accelPowerMult *= Mathf.Clamp(RubberBandAccelMultiplier, 0.70f, 1.15f);

            _smoothedThrottle = Mathf.MoveTowards(_smoothedThrottle, targetAccel, Spec.ThrottleResponse * accelRampMult * dt);
            _smoothedBrake = Mathf.MoveTowards(_smoothedBrake, targetBrake, 8.5f * dt);
            IsBraking = ControlsEnabled && (targetBrake > 0.05f || (wantReverse && forwardSpeed > 0.2f));

            // Aggressive high-RPM throttle lift-off triggers realistic exhaust overrun crackle/pop!
            if (_prevSmoothedThrottle > 0.72f && targetAccel < 0.05f && CurrentRpm > Spec.RedlineRpm * 0.72f && _backfireTimer <= 0f)
            {
                TriggerBackfire(0.11f);
            }

            // Nitro / Boost management
            bool padBoosting = _boostPadTimer > 0f;
            bool manualBoosting = wantBoost && Nitro > 2f && !IsBraking && ControlsEnabled;
            IsBoosting = manualBoosting || padBoosting;

            if (manualBoosting)
                Nitro = Mathf.Max(0f, Nitro - NitroDrainRate * dt);
            else if (ControlsEnabled)
                Nitro = Mathf.Min(MaxNitro, Nitro + NitroPassiveChargeRate * dt);

            // Detect road surface zone (Asphalt vs Red/White Curb vs Off-Track Gravel/Grass)
            if (_spline != null && _spline.Samples != null && _spline.Samples.Length > 0)
            {
                _splineHint = _spline.FindClosestSampleIndex(transform.position, _splineHint);
                TrackSample nearest = _spline.Samples[_splineHint];
                float latDist = Mathf.Abs(Vector3.Dot(transform.position - nearest.Position, nearest.Right));
                float halfRoad = _spline.RoadWidth * 0.5f;
                float curbOuter = halfRoad + _spline.CurbWidth + 0.15f;
                IsOnCurbSurface = IsGrounded && latDist > (halfRoad - 0.35f) && latDist <= curbOuter;
                IsOffTrackSurface = IsGrounded && latDist > curbOuter;
                float targetRumble = IsOffTrackSurface ? 0.78f : (IsOnCurbSurface ? 0.48f : 0f);
                SurfaceRumbleAmount = Mathf.Lerp(SurfaceRumbleAmount, targetRumble, dt * 14f);
            }
            else
            {
                IsOnCurbSurface = false;
                IsOffTrackSurface = false;
                SurfaceRumbleAmount = 0f;
            }

            // Real aerodynamic forces: F = 0.5 * rho * C * A * v^2 (reduced smoothly while drafting in a rival's slipstream!)
            float vAbs = Mathf.Abs(forwardSpeed);
            float v2 = vAbs * vAbs;
            float slipstreamDragMult = 1f - SlipstreamIntensity * 0.22f;
            float aeroDragN = 0.5f * AirDensity * Spec.DragCoeff * slipstreamDragMult * Spec.FrontalArea * v2;
            float aeroDownforceN = 0.5f * AirDensity * Spec.DownforceCoeff * Spec.FrontalArea * v2;

            // --- Dynamic Front / Rear Weight Transfer ---
            float staticWeightN = Spec.MassKg * Gravity;
            float longitudinalTransferN = (Spec.MassKg * _longitudinalAccel * Spec.CenterOfGravityHeight) / WheelbaseMeters;
            float frontLoadN = Mathf.Clamp(
                staticWeightN * Spec.FrontWeightBias + aeroDownforceN * Spec.FrontAeroShare - longitudinalTransferN,
                staticWeightN * 0.22f, staticWeightN * 0.82f);
            float rearLoadN = Mathf.Clamp(
                staticWeightN * (1f - Spec.FrontWeightBias) + aeroDownforceN * (1f - Spec.FrontAeroShare) + longitudinalTransferN,
                staticWeightN * 0.22f, staticWeightN * 0.82f);

            float totalNormalLoadN = frontLoadN + rearLoadN;
            // Realistic surface friction: gravel/grass shoulder reduces grip while asphalt stays sharp
            float surfaceGripMult = IsOffTrackSurface ? 0.74f : (IsOnCurbSurface ? 0.94f : 1.0f);
            float frontMaxGripN = frontLoadN * Spec.TireGripMu * surfaceGripMult;
            float rearMaxGripN = rearLoadN * Spec.TireGripMu * surfaceGripMult;

            // Update 6-speed gearbox & RPM
            UpdateTransmissionAndRpm(forwardSpeed, wantReverse, dt);

            // Drift / Slip-Angle detection
            float slipAngleDeg = (vAbs > 4f) ? Mathf.Abs(Mathf.Atan2(lateralSpeed, vAbs) * Mathf.Rad2Deg) : 0f;
            IsDrifting = IsGrounded && forwardSpeed > 12f &&
                ((wantDrift && (Mathf.Abs(steer) > 0.12f || slipAngleDeg > 5.5f)) || slipAngleDeg > 11.5f);

            if (IsDrifting && ControlsEnabled)
            {
                DriftDuration += dt;
                Nitro = Mathf.Min(MaxNitro, Nitro + Spec.NitroDriftCharge * dt);
            }
            else
            {
                DriftDuration = 0f;
            }

            if (IsGrounded)
            {
                float longitudinalForceN = 0f;
                float rearWheelspinTarget = 0f;

                // 1. RWD Engine Drive Force (limited by Rear Axle dynamic load -> real launch weight transfer!)
                if (wantReverse)
                {
                    if (forwardSpeed > -20f)
                    {
                        float revTorque = Spec.PeakTorqueNm * 0.55f * Mathf.Abs(rawThrottle);
                        float revForce = (revTorque * 3.1f * Spec.FinalDriveRatio * DrivetrainEfficiency) / Spec.WheelRadius;
                        longitudinalForceN -= Mathf.Min(revForce, rearMaxGripN * 0.85f);
                    }
                }
                else if (_smoothedThrottle > 0.01f || padBoosting)
                {
                    float effThrottle = padBoosting ? Mathf.Max(1f, _smoothedThrottle) : _smoothedThrottle;
                    float shiftCut = _shiftTimer > 0f ? 0.14f : 1.0f;
                    float gearRatio = Spec.GearRatios[Mathf.Clamp(CurrentGear - 1, 0, Spec.GearRatios.Length - 1)];
                    float torqueCurve = Spec.EvaluateTorqueCurve(CurrentRpm);
                    float boostMult = IsBoosting ? Spec.NitroPowerBoost : 1.0f;

                    float wheelTorqueNm = Spec.PeakTorqueNm * accelPowerMult * torqueCurve * effThrottle * shiftCut * boostMult *
                                          gearRatio * Spec.FinalDriveRatio * DrivetrainEfficiency;
                    float rawDriveForceN = wheelTorqueNm / Spec.WheelRadius;

                    float downhillSpeedBonus = Mathf.Clamp(-fwd.y, 0f, 0.30f) * 0.48f;
                    float slipstreamTopBonus = SlipstreamIntensity * 0.038f;
                    float rbSpeedMult = Mathf.Clamp(RubberBandSpeedMultiplier, 0.75f, 1.15f);
                    float speedCap = (IsBoosting ? Spec.TopSpeedMs * 1.16f : Spec.TopSpeedMs * 1.03f) * rbSpeedMult * (1f + downhillSpeedBonus + slipstreamTopBonus);
                    if (forwardSpeed > speedCap)
                    {
                        float over = Mathf.Clamp01((forwardSpeed - speedCap) / 6f);
                        rawDriveForceN *= (1f - over);
                    }

                    // RWD rear traction limit (scaled slightly for warm track tires)
                    float rwdTractionLimitN = rearMaxGripN * (IsBoosting ? 1.85f : 1.58f);
                    if (rawDriveForceN > rwdTractionLimitN)
                    {
                        // Real RWD wheelspin! Rear tires spin faster than road speed when torque exceeds tire grip
                        float excessRatio = (rawDriveForceN - rwdTractionLimitN) / Mathf.Max(1000f, rwdTractionLimitN);
                        rearWheelspinTarget = Mathf.Clamp(excessRatio * 18f, 0f, 16f);
                        longitudinalForceN += rwdTractionLimitN;
                    }
                    else
                    {
                        longitudinalForceN += rawDriveForceN;
                    }
                }
                else if (ControlsEnabled && forwardSpeed > 0.5f)
                {
                    float gearRatio = Spec.GearRatios[Mathf.Clamp(CurrentGear - 1, 0, Spec.GearRatios.Length - 1)];
                    longitudinalForceN -= (420f + CurrentRpm * 0.22f) * gearRatio * 0.35f;
                }

                // 2. Progressive Threshold Braking + Hot Brake Rotor Heating
                if (_smoothedBrake > 0.01f && forwardSpeed > 0.1f)
                {
                    float requestedBrakeN = Spec.MaxBrakeForceN * _smoothedBrake;
                    float absGripLimitN = totalNormalLoadN * Spec.TireGripMu * surfaceGripMult * 1.14f;
                    longitudinalForceN -= Mathf.Min(requestedBrakeN, absGripLimitN);

                    // Heat up brake rotors proportionally to braking power * speed!
                    float heatRate = _smoothedBrake * Mathf.Clamp01(forwardSpeed / 45f) * 0.95f;
                    _brakeHeat = Mathf.Clamp01(_brakeHeat + heatRate * dt);
                }
                else
                {
                    // Airflow cools brake rotors faster at high speed
                    float coolRate = Mathf.Lerp(0.14f, 0.38f, NormalizedSpeed);
                    _brakeHeat = Mathf.Max(0f, _brakeHeat - coolRate * dt);

                    if (!ControlsEnabled && vAbs > 0.05f)
                    {
                        longitudinalForceN -= Mathf.Sign(forwardSpeed) * Mathf.Min(Spec.MaxBrakeForceN * 0.7f, vAbs * Spec.MassKg * 8f);
                    }
                }

                // 3. Aero Drag + Surface Rolling Resistance (extra gravel/grass drag off-track!) + Real Slope Gravity
                if (vAbs > 0.05f)
                {
                    float surfaceRollMult = IsOffTrackSurface ? 2.45f : (IsOnCurbSurface ? 1.18f : 1.0f);
                    float rollResN = RollingResistanceCoeff * surfaceRollMult * totalNormalLoadN;
                    longitudinalForceN -= Mathf.Sign(forwardSpeed) * (aeroDragN + rollResN);
                }

                // Only apply slope gravity once race controls are live so parked cars stay steady on the grid
                if (ControlsEnabled)
                {
                    float slopeGravityForceN = -Spec.MassKg * Gravity * fwd.y * 1.22f;
                    longitudinalForceN += slopeGravityForceN;
                }

                float longAccel = longitudinalForceN / Spec.MassKg;
                float newForwardSpeed = forwardSpeed + longAccel * dt;

                if (_smoothedBrake > 0.01f && forwardSpeed > 0f && newForwardSpeed < 0f)
                    newForwardSpeed = 0f;
                if (!ControlsEnabled && Mathf.Abs(newForwardSpeed) < 0.15f)
                    newForwardSpeed = 0f;

                // 4. Pacejka-Inspired Front Turn-In (Trail-Braking Bite + Natural High-Speed Understeer)
                float yawRateDeg = 0f;
                if (vAbs > 0.35f)
                {
                    float lowSpeedRamp = Mathf.Clamp01(vAbs / 6.5f);
                    float highSpeedFactor = Mathf.Lerp(1f, Spec.HighSpeedSteerDrop, Mathf.Clamp01(vAbs / Spec.TopSpeedMs));

                    // Dynamic front axle load ratio: >1.0 during trail-braking = sharper turn-in! <1.0 on hard gas = slight understeer!
                    float staticFrontN = staticWeightN * Spec.FrontWeightBias;
                    float frontLoadRatio = Mathf.Clamp(frontLoadN / Mathf.Max(1f, staticFrontN), 0.72f, 1.32f);
                    float trailBrakeAuthority = Mathf.Lerp(0.84f, 1.18f, Mathf.InverseLerp(0.75f, 1.28f, frontLoadRatio));

                    // Subtle Pacejka front-tire understeer saturation when carrying excessive entry speed
                    float entryUndersteer = Mathf.Lerp(1.0f, 0.80f, Mathf.Clamp01((slipAngleDeg - 10f) / 22f));
                    float gripFactor = Mathf.Lerp(0.88f, 1.10f, Mathf.InverseLerp(1.1f, 1.7f, Spec.TireGripMu));
                    float driftSteerBonus = wantDrift ? 1.24f : 1.0f;
                    float reverseFlip = forwardSpeed >= 0f ? 1f : -1f;

                    // Smart keyboard-friendly counter-steer assist when sliding sideways
                    float counterSteerDamp = 0f;
                    if (Mathf.Abs(lateralSpeed) > 3f && forwardSpeed > 10f)
                    {
                        float slipSign = Mathf.Sign(lateralSpeed);
                        // Naturally aligns nose gently toward velocity vector to prevent uncontrollable snap-spins
                        counterSteerDamp = slipSign * Mathf.Clamp(Mathf.Abs(lateralSpeed) * 1.15f, 0f, 16f);
                    }

                    // Per-player customizable steering sensitivity multiplier (1.00x at default 100%)
                    float playerSteerSensMult = 1.0f;
                    if (IsPlayer)
                    {
                        float sens = PlayerTuningSettings.GetSteeringSensitivity(PlayerIndex);
                        playerSteerSensMult = (sens <= 1.0f)
                            ? Mathf.Lerp(0.50f, 1.00f, Mathf.InverseLerp(0.35f, 1.0f, sens))
                            : Mathf.Lerp(1.00f, 1.55f, Mathf.InverseLerp(1.0f, 2.0f, sens));
                    }

                    yawRateDeg = (steer * Spec.MaxSteerAngleDeg * playerSteerSensMult * lowSpeedRamp * highSpeedFactor * gripFactor *
                                  trailBrakeAuthority * entryUndersteer * driftSteerBonus * reverseFlip) + counterSteerDamp;

                    Quaternion yawedRot = _rb.rotation * Quaternion.Euler(0f, yawRateDeg * dt, 0f);
                    // Smoothly pitch/roll chassis to conform to uphill climbs and downhill drops!
                    Quaternion slopeAlign = Quaternion.FromToRotation(yawedRot * Vector3.up, _groundNormal) * yawedRot;
                    Quaternion finalRot = Quaternion.Slerp(yawedRot, slopeAlign, Mathf.Clamp01(dt * 10.5f));
                    _rb.MoveRotation(finalRot);

                    fwd = Vector3.ProjectOnPlane(finalRot * Vector3.forward, _groundNormal).normalized;
                    right = Vector3.Cross(_groundNormal, fwd).normalized;

                    // Progressive RWD Power-Oversteer: flooring throttle mid-corner breaks rear grip naturally!
                    bool rwdPowerOversteer = !wantDrift && _smoothedThrottle > 0.78f && Mathf.Abs(steer) > 0.55f &&
                                             vAbs > 16f && vAbs < 46f && Spec.TireGripMu < 1.52f;
                    if (wantDrift && vAbs > 13f)
                    {
                        lateralSpeed -= steer * (10.5f / Mathf.Max(0.7f, Spec.DriftGripScale * 3f)) * dt;
                        rearWheelspinTarget = Mathf.Max(rearWheelspinTarget, 9.5f * _smoothedThrottle);
                    }
                    else if (rwdPowerOversteer)
                    {
                        float oversteerStrength = Mathf.InverseLerp(1.52f, 1.15f, Spec.TireGripMu) * 5.2f;
                        lateralSpeed -= steer * oversteerStrength * dt;
                        rearWheelspinTarget = Mathf.Max(rearWheelspinTarget, 5.5f * _smoothedThrottle);
                    }
                }

                // 5. Lateral Tire Friction Circle (Pacejka peak & smooth slide falloff)
                float effectiveGripScale = wantDrift ? Spec.DriftGripScale : 1.0f;
                float rearLoadScale = Mathf.Clamp(rearLoadN / Mathf.Max(1f, staticWeightN * (1f - Spec.FrontWeightBias)), 0.72f, 1.35f);
                float maxLatAccel = (totalNormalLoadN * Spec.TireGripMu * effectiveGripScale * Mathf.Lerp(0.85f, 1.08f, rearLoadScale - 0.5f)) / Spec.MassKg;

                // Pacejka shape: strong crisp grip at small slip angles, smooth progressive slide at high slip angles
                float pacejkaLatForce = Mathf.Sin(1.35f * Mathf.Atan(0.28f * lateralSpeed)) * maxLatAccel * 1.15f;
                float desiredLatAccel = -Mathf.Clamp(lateralSpeed * Spec.CorneringStiffness * effectiveGripScale, -maxLatAccel, maxLatAccel);
                float blendedLatAccel = Mathf.Lerp(desiredLatAccel, -pacejkaLatForce, 0.35f);
                float newLateralSpeed = lateralSpeed + blendedLatAccel * dt;

                // Tire scrub drag during heavy slides
                if (Mathf.Abs(newLateralSpeed) > 5.5f && newForwardSpeed > 5f)
                {
                    newForwardSpeed -= Mathf.Min(Mathf.Abs(newLateralSpeed) * 0.22f, 4.5f) * dt;
                }

                // Preserve full 3D slope-aligned velocity so steep climbs never clamp/stutter and downhills stay planted!
                Vector3 planarVel = fwd * newForwardSpeed + right * newLateralSpeed;
                float normalVel = Mathf.Min(Vector3.Dot(vel, _groundNormal), 0.75f);
                _rb.linearVelocity = planarVel + _groundNormal * normalVel;

                _rb.AddForce(-_groundNormal * (aeroDownforceN * 0.42f + Spec.MassKg * 4.2f), ForceMode.Force);

                _currentYawRateRad = yawRateDeg * Mathf.Deg2Rad;
                _rearWheelspinExtraMs = Mathf.Lerp(_rearWheelspinExtraMs, rearWheelspinTarget, dt * 10f);

                float rawLongG = (newForwardSpeed - _prevForwardSpeed) / Mathf.Max(0.001f, dt);
                float rawLatG = newForwardSpeed * _currentYawRateRad;
                _longitudinalAccel = Mathf.Lerp(_longitudinalAccel, Mathf.Clamp(rawLongG, -22f, 18f), dt * 8f);
                _lateralAccel = Mathf.Lerp(_lateralAccel, Mathf.Clamp(rawLatG, -22f, 22f), dt * 8f);
                _prevForwardSpeed = newForwardSpeed;
            }
            else
            {
                _rb.AddForce(Vector3.down * 17f, ForceMode.Acceleration);
                _longitudinalAccel = Mathf.Lerp(_longitudinalAccel, 0f, dt * 4f);
                _lateralAccel = Mathf.Lerp(_lateralAccel, 0f, dt * 4f);
                _currentYawRateRad = 0f;
                _rearWheelspinExtraMs = Mathf.Lerp(_rearWheelspinExtraMs, 0f, dt * 6f);
                _prevForwardSpeed = forwardSpeed;
            }

            Vector3 angVel = _rb.angularVelocity;
            angVel.y = Mathf.Lerp(angVel.y, 0f, dt * 8f);
            _rb.angularVelocity = angVel;

            float minSafeY = (_spline != null ? _spline.MinElevation : 0f) - 18f;
            if (transform.position.y < minSafeY)
            {
                ResetToTrack();
            }
        }

        private void UpdateTransmissionAndRpm(float forwardSpeed, bool wantReverse, float dt)
        {
            if (wantReverse && forwardSpeed <= 1.2f)
            {
                CurrentGear = -1;
                float revRpm = Mathf.Lerp(Spec.IdleRpm, Spec.RedlineRpm * 0.72f, Mathf.Abs(forwardSpeed) / 18f);
                CurrentRpm = Mathf.Lerp(CurrentRpm, revRpm, dt * 12f);
                NormalizedRPM = Mathf.InverseLerp(Spec.IdleRpm, Spec.RedlineRpm, CurrentRpm);
                return;
            }

            if (CurrentGear < 1) CurrentGear = 1;

            int gearIdx = Mathf.Clamp(CurrentGear - 1, 0, Spec.GearRatios.Length - 1);
            // Include RWD wheelspin in rear wheel RPM!
            float effectiveRearSpeed = Mathf.Max(0f, forwardSpeed) + _rearWheelspinExtraMs * 0.55f;
            float wheelRpm = (effectiveRearSpeed / (2f * Mathf.PI * Spec.WheelRadius)) * 60f;
            float drivenRpm = wheelRpm * Spec.GearRatios[gearIdx] * Spec.FinalDriveRatio;

            float clutchFloor = Spec.IdleRpm + _smoothedThrottle * 2400f;
            float targetRpm = Mathf.Max(clutchFloor, drivenRpm);

            if (!ControlsEnabled && _backfireTimer > 0f)
                targetRpm = Mathf.Max(targetRpm, Spec.RedlineRpm * 0.82f);

            if (_shiftTimer > 0f)
                targetRpm *= 0.86f;

            CurrentRpm = Mathf.Lerp(CurrentRpm, Mathf.Clamp(targetRpm, Spec.IdleRpm, Spec.RedlineRpm), dt * 14f);

            if (_shiftCooldown <= 0f && IsGrounded)
            {
                if (CurrentGear < Spec.GearRatios.Length && drivenRpm > Spec.UpshiftRpm)
                {
                    CurrentGear++;
                    _shiftTimer = Spec.ShiftDurationSec;
                    _shiftCooldown = 0.35f;
                    // High-RPM upshift exhaust crackle/backfire!
                    if (_smoothedThrottle > 0.65f) TriggerBackfire(0.085f);
                }
                else if (CurrentGear > 1 && drivenRpm < Spec.DownshiftRpm)
                {
                    CurrentGear--;
                    _shiftTimer = Spec.ShiftDurationSec * 0.6f;
                    _shiftCooldown = 0.28f;
                }
            }

            NormalizedRPM = Mathf.Clamp01((CurrentRpm - Spec.IdleRpm) / Mathf.Max(100f, Spec.RedlineRpm - Spec.IdleRpm));
        }

        private void TriggerBackfire(float duration)
        {
            _backfireTimer = duration;
            OnExhaustBackfire?.Invoke();
        }

        /// <summary>
        /// Triggers a cinematic pre-launch exhaust flame pop & engine rev pulse during the race countdown (2, 1, GO!).
        /// </summary>
        public void TriggerLaunchRevPop(float flameDuration = 0.30f, float revNormalized = 0.72f)
        {
            if (Spec != null)
            {
                CurrentRpm = Mathf.Lerp(Spec.IdleRpm, Spec.RedlineRpm, Mathf.Clamp01(revNormalized));
                NormalizedRPM = Mathf.Clamp01(revNormalized);
            }
            TriggerBackfire(flameDuration);
        }

        private void UpdateVisuals(float dt)
        {
            if (_visuals.VisualBody == null) return;

            float wheelRadius = Spec != null ? Spec.WheelRadius : 0.34f;
            float wheelCircumference = 2f * Mathf.PI * wheelRadius;

            // --- 1. Per-Wheel Suspension Travel (independently moves over curbs, hills & dips!) ---
            if (_visuals.WheelSuspensionPivots != null && _visuals.WheelRestLocalPositions != null)
            {
                for (int i = 0; i < 4 && i < _visuals.WheelSuspensionPivots.Length; i++)
                {
                    var sp = _visuals.WheelSuspensionPivots[i];
                    if (sp == null) continue;
                    _wheelSuspOffsets[i] = Mathf.Lerp(_wheelSuspOffsets[i], _wheelSuspTarget[i], dt * 18f);
                    sp.localPosition = _visuals.WheelRestLocalPositions[i] + new Vector3(0f, _wheelSuspOffsets[i], 0f);
                }
            }

            // --- 2. Per-Wheel True Angular Spin (RWD Wheelspin + Corner Differential + ABS Braking!) ---
            bool absPulse = IsBraking && _smoothedBrake > 0.72f && CurrentSpeed > 16f;
            float absMod = absPulse ? (0.48f + 0.45f * Mathf.Abs(Mathf.Sin(Time.time * 36f))) : 1.0f;

            if (_visuals.AllWheelSpinMeshes != null)
            {
                for (int i = 0; i < 4 && i < _visuals.AllWheelSpinMeshes.Length; i++)
                {
                    var spinMesh = _visuals.AllWheelSpinMeshes[i];
                    if (spinMesh == null) continue;

                    bool isRear = i >= 2;
                    bool isRight = (i % 2) == 1;

                    // Cornering differential: outside wheel travels faster than inside wheel
                    float diffSign = isRight ? -1f : 1f;
                    float wheelGroundSpeed = CurrentSpeed + diffSign * _currentYawRateRad * HalfTrackMeters;

                    // Rear wheels spin faster than road speed during RWD wheelspin / throttle drifts
                    if (isRear) wheelGroundSpeed += _rearWheelspinExtraMs;

                    // Under heavy threshold braking, ABS pulses briefly slow wheel rotation
                    if (absPulse) wheelGroundSpeed *= absMod;

                    float degPerSec = (wheelGroundSpeed / wheelCircumference) * 360f;
                    _wheelSpinAngles[i] = Mathf.Repeat(_wheelSpinAngles[i] + degPerSec * dt, 360f);
                    spinMesh.localRotation = Quaternion.Euler(_wheelSpinAngles[i], 0f, 0f);
                }
            }

            // --- 3. Real Ackermann Front Wheel Steering (inside wheel turns sharper than outside wheel!) ---
            float targetSteer = ControlsEnabled ? SteerInput * 30f : 0f;
            _currentSteerVisual = Mathf.Lerp(_currentSteerVisual, targetSteer, dt * 13f);
            if (_visuals.FrontWheelSteerPivots != null && _visuals.FrontWheelSteerPivots.Length >= 2)
            {
                float leftAngle = _currentSteerVisual;
                float rightAngle = _currentSteerVisual;
                if (_currentSteerVisual < -0.5f) // Turning Left -> Left is inside (sharper!)
                {
                    leftAngle = _currentSteerVisual * 1.16f;
                    rightAngle = _currentSteerVisual * 0.88f;
                }
                else if (_currentSteerVisual > 0.5f) // Turning Right -> Right is inside (sharper!)
                {
                    rightAngle = _currentSteerVisual * 1.16f;
                    leftAngle = _currentSteerVisual * 0.88f;
                }

                if (_visuals.FrontWheelSteerPivots[0] != null)
                    _visuals.FrontWheelSteerPivots[0].localRotation = Quaternion.Euler(0f, leftAngle, 0f);
                if (_visuals.FrontWheelSteerPivots[1] != null)
                    _visuals.FrontWheelSteerPivots[1].localRotation = Quaternion.Euler(0f, rightAngle, 0f);
            }

            // --- 3b. First-Person Cockpit Steering Wheel Rotation & Live Interior Gauges ---
            if (_visuals.SteeringWheelPivot != null)
            {
                float maxDeg = _visuals.MaxSteeringWheelAngleDeg > 10f ? _visuals.MaxSteeringWheelAngleDeg : 150f;
                // Left steer (-1) rotates counter-clockwise (+Z); right steer (+1) rotates clockwise (-Z)
                float wheelAngleZ = -(_currentSteerVisual / 30f) * maxDeg;
                _visuals.SteeringWheelPivot.localRotation = _visuals.SteeringWheelRestLocalRot * Quaternion.Euler(0f, 0f, wheelAngleZ);
            }

            if (IsCockpitViewActive)
            {
                if (_visuals.CockpitRpmLedMaterials != null && _visuals.CockpitRpmLedMaterials.Length > 0)
                {
                    int totalLeds = _visuals.CockpitRpmLedMaterials.Length;
                    float litCount = NormalizedRPM * totalLeds;
                    bool redlineFlash = NormalizedRPM > 0.90f && (Mathf.Sin(Time.time * 32f) > 0f);
                    int catId = Spec != null ? Spec.CatalogId : 0;

                    for (int i = 0; i < totalLeds; i++)
                    {
                        var ledMat = _visuals.CockpitRpmLedMaterials[i];
                        if (ledMat == null) continue;
                        bool lit = (i + 0.35f) <= litCount || redlineFlash;
                        Color emit = Color.black;
                        if (lit)
                        {
                            if (IsBoosting) emit = new Color(0.15f, 2.6f, 3.6f);
                            else if (i >= totalLeds - 3) emit = new Color(3.4f, 0.18f, 0.16f);
                            else if (i >= totalLeds - 6) emit = new Color(2.8f, 1.8f, 0.12f);
                            else emit = (catId == 2) ? new Color(1.6f, 0.35f, 3.2f) : new Color(0.18f, 2.6f, 0.55f);
                        }
                        if (ledMat.HasProperty("_EmissionColor")) ledMat.SetColor("_EmissionColor", emit);
                    }
                }

                if (_visuals.CockpitSpeedNeedle != null)
                {
                    float speedAngle = Mathf.Lerp(128f, -128f, NormalizedSpeed);
                    _visuals.CockpitSpeedNeedle.localRotation = Quaternion.Euler(0f, 0f, speedAngle);
                }
                if (_visuals.CockpitTachNeedle != null)
                {
                    float tachAngle = Mathf.Lerp(128f, -128f, NormalizedRPM);
                    _visuals.CockpitTachNeedle.localRotation = Quaternion.Euler(0f, 0f, tachAngle);
                }
            }

            // --- 4. Weight-Transfer Pitch, Roll & Curb Bump Heave ---
            float stiffness = Spec != null ? Mathf.Max(0.45f, Spec.SuspensionStiffness) : 1.0f;
            float targetPitch = Mathf.Clamp(-_longitudinalAccel * (0.25f / stiffness), -4.4f, 5.2f);
            float targetRoll = Mathf.Clamp(_lateralAccel * (0.24f / stiffness), -6.4f, 6.4f);

            // Subtle curb unevenness adds natural left-right body jolt!
            float leftRightCurbTilt = ((_wheelSuspOffsets[0] + _wheelSuspOffsets[2]) - (_wheelSuspOffsets[1] + _wheelSuspOffsets[3])) * 14f;

            _currentPitchVisual = Mathf.Lerp(_currentPitchVisual, targetPitch, dt * 10f);
            _currentRollVisual = Mathf.Lerp(_currentRollVisual, targetRoll + leftRightCurbTilt, dt * 10f);

            Vector3 localNormal = transform.InverseTransformDirection(_groundNormal);
            float slopePitch = Mathf.Atan2(localNormal.z, Mathf.Max(0.01f, localNormal.y)) * Mathf.Rad2Deg;
            float slopeRoll = -Mathf.Atan2(localNormal.x, Mathf.Max(0.01f, localNormal.y)) * Mathf.Rad2Deg;

            _visuals.VisualBody.localPosition = new Vector3(0f, _curbBumpHeave, 0f);
            _visuals.VisualBody.localRotation = Quaternion.Euler(
                slopePitch + _currentPitchVisual,
                0f,
                slopeRoll + _currentRollVisual
            );

            // --- 5. Brake Lights, Glowing Hot Brake Rotors, Dynamic Road Lights, Nitro & Exhaust Backfires ---
            if (_visuals.BrakeLightRenderers != null)
            {
                Material mat = IsBraking ? _visuals.BrakeOnMat : _visuals.BrakeOffMat;
                for (int i = 0; i < _visuals.BrakeLightRenderers.Length; i++)
                {
                    if (_visuals.BrakeLightRenderers[i] != null)
                        _visuals.BrakeLightRenderers[i].sharedMaterial = mat;
                }
            }

            if (_visuals.BrakeEmissiveMaterials != null && _visuals.BrakeEmissiveMaterials.Length > 0)
            {
                Color brakeEmission = IsBraking
                    ? new Color(3.8f, 0.18f, 0.12f)
                    : new Color(0.85f, 0.05f, 0.04f);
                for (int i = 0; i < _visuals.BrakeEmissiveMaterials.Length; i++)
                {
                    var m = _visuals.BrakeEmissiveMaterials[i];
                    if (m != null && m.HasProperty("_EmissionColor"))
                        m.SetColor("_EmissionColor", brakeEmission);
                }
            }

            // Glowing hot cherry-orange brake discs under heavy braking!
            if (_visuals.BrakeRotorMaterials != null && _visuals.BrakeRotorMaterials.Length > 0)
            {
                float glow = Mathf.Clamp01((_brakeHeat - 0.25f) / 0.75f);
                Color rotorGlow = new Color(3.2f * glow * glow, 0.65f * glow * glow, 0.08f * glow);
                for (int i = 0; i < _visuals.BrakeRotorMaterials.Length; i++)
                {
                    var rm = _visuals.BrakeRotorMaterials[i];
                    if (rm != null && rm.HasProperty("_EmissionColor"))
                        rm.SetColor("_EmissionColor", rotorGlow);
                }
            }

            float nightFactor = TimeOfDayController.NightFactor;
            float sunsetFactor = TimeOfDayController.SunsetFactor;
            bool lowLightEnv = (nightFactor + sunsetFactor) >= 0.05f;

            if (_visuals.BrakeGlowLight != null)
            {
                float targetBrakeIntensity = IsBraking ? 6.5f : (lowLightEnv ? 1.0f : 0f);
                float nextBrake = Mathf.Lerp(_visuals.BrakeGlowLight.intensity, targetBrakeIntensity, dt * 16f);
                if (nextBrake < 0.04f && targetBrakeIntensity <= 0.01f) nextBrake = 0f;
                _visuals.BrakeGlowLight.intensity = nextBrake;
                bool brakeOn = nextBrake > 0.02f;
                if (_visuals.BrakeGlowLight.enabled != brakeOn) _visuals.BrakeGlowLight.enabled = brakeOn;
            }

            if (_visuals.NitroGlowLight != null)
            {
                float targetNitroIntensity = IsBoosting ? (8.5f + Mathf.Sin(Time.time * 48f) * 1.8f) : 0f;
                float nextNitro = Mathf.Lerp(_visuals.NitroGlowLight.intensity, targetNitroIntensity, dt * 14f);
                if (nextNitro < 0.05f && !IsBoosting) nextNitro = 0f;
                _visuals.NitroGlowLight.intensity = nextNitro;
                bool nitroOn = nextNitro > 0.02f;
                if (_visuals.NitroGlowLight.enabled != nitroOn) _visuals.NitroGlowLight.enabled = nitroOn;
            }

            // Automatic Headlights: disable real-time SpotLights completely during bright Daylight (saves Forward+ GPU cost!)
            // and brighten smoothly during Sunset and Night races.
            if (_visuals.HeadlightLights != null)
            {
                bool headlightsActive = lowLightEnv;
                float targetIntensity = headlightsActive ? (14f + sunsetFactor * 26f + nightFactor * 64f) : 0f;
                float targetRange = headlightsActive ? (28f + sunsetFactor * 16f + nightFactor * 42f) : 0f;
                for (int i = 0; i < _visuals.HeadlightLights.Length; i++)
                {
                    var hl = _visuals.HeadlightLights[i];
                    if (hl == null) continue;
                    if (hl.enabled != headlightsActive) hl.enabled = headlightsActive;
                    if (headlightsActive)
                    {
                        hl.intensity = targetIntensity;
                        hl.range = targetRange;
                    }
                }
            }

            if (_visuals.HeadlightBeamCones != null)
            {
                bool showCones = (nightFactor + sunsetFactor * 0.40f) >= 0.16f && !IsCockpitViewActive;
                for (int i = 0; i < _visuals.HeadlightBeamCones.Length; i++)
                {
                    var cone = _visuals.HeadlightBeamCones[i];
                    if (cone != null && cone.activeSelf != showCones) cone.SetActive(showCones);
                }
            }

            if (_visuals.CockpitNightGlowLight != null)
            {
                bool showDashGlow = IsCockpitViewActive && lowLightEnv;
                if (_visuals.CockpitNightGlowLight.enabled != showDashGlow)
                    _visuals.CockpitNightGlowLight.enabled = showDashGlow;
                if (showDashGlow)
                    _visuals.CockpitNightGlowLight.intensity = 0.25f + nightFactor * 0.65f + sunsetFactor * 0.25f;
            }

            if (_visuals.NitroFlames != null)
            {
                float flicker = 0.84f + Mathf.Sin(Time.time * 62f) * 0.18f + Mathf.Cos(Time.time * 97f) * 0.08f;
                for (int i = 0; i < _visuals.NitroFlames.Length; i++)
                {
                    var flame = _visuals.NitroFlames[i];
                    if (flame == null) continue;
                    if (flame.activeSelf != IsBoosting) flame.SetActive(IsBoosting);
                    if (IsBoosting)
                    {
                        float wPulse = 0.92f + Mathf.Sin(Time.time * 74f + i * 1.9f) * 0.12f;
                        flame.transform.localScale = new Vector3(wPulse, wPulse, flicker);
                    }
                }
            }

            // Brief fiery orange exhaust backfire cones on high-RPM shifts & throttle lift-off!
            if (_visuals.BackfireFlashes != null)
            {
                bool showPop = _backfireTimer > 0f && !IsBoosting;
                for (int i = 0; i < _visuals.BackfireFlashes.Length; i++)
                {
                    var pop = _visuals.BackfireFlashes[i];
                    if (pop == null) continue;
                    if (pop.activeSelf != showPop) pop.SetActive(showPop);
                    if (showPop)
                    {
                        float s = 0.72f + (_backfireTimer * 4.2f);
                        pop.transform.localScale = new Vector3(s * 0.9f, s * 0.9f, s * 1.15f);
                    }
                }
            }

            // Tire skid trails & surface-adaptive smoke (asphalt rubber smoke vs earthy gravel/grass dust!)
            bool hardBrakeLock = IsBraking && _smoothedBrake > 0.75f && CurrentSpeed > 18f;
            bool wheelspinSmoke = _rearWheelspinExtraMs > 3.2f;
            bool offTrackDust = IsGrounded && IsOffTrackSurface && Mathf.Abs(CurrentSpeed) > 10f;
            bool emitSkids = IsGrounded && !IsOffTrackSurface && (IsDrifting || hardBrakeLock || wheelspinSmoke);
            bool emitParticles = emitSkids || offTrackDust;

            if (_visuals.SkidTrails != null)
            {
                for (int i = 0; i < _visuals.SkidTrails.Length; i++)
                {
                    if (_visuals.SkidTrails[i] != null)
                        _visuals.SkidTrails[i].emitting = emitSkids;
                }
            }

            if (_visuals.DriftSmokeParticles != null)
            {
                Color particleTint = offTrackDust
                    ? new Color(0.54f, 0.45f, 0.32f, 0.48f) // Earthy gravel/dirt dust off-track!
                    : new Color(0.92f, 0.93f, 0.96f, 0.44f); // Crisp grey-white tire rubber smoke on asphalt!
                float rate = emitParticles
                    ? (offTrackDust ? Mathf.Lerp(16f, 42f, NormalizedSpeed) : (IsDrifting ? 38f : 24f))
                    : 0f;

                for (int i = 0; i < _visuals.DriftSmokeParticles.Length; i++)
                {
                    var ps = _visuals.DriftSmokeParticles[i];
                    if (ps == null) continue;
                    var main = ps.main;
                    main.startColor = particleTint;
                    var em = ps.emission;
                    em.rateOverTime = rate;
                }
            }
        }

        private void ClearSkidTrails()
        {
            if (_visuals.SkidTrails == null) return;
            for (int i = 0; i < _visuals.SkidTrails.Length; i++)
            {
                if (_visuals.SkidTrails[i] != null)
                {
                    _visuals.SkidTrails[i].emitting = false;
                    _visuals.SkidTrails[i].Clear();
                }
            }
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (collision.contactCount > 0 && collision.GetContact(0).normal.y > 0.65f)
                return;

            float impact = collision.relativeVelocity.magnitude;
            if (impact > 4.5f && _visuals.CollisionSparks != null && collision.contactCount > 0)
            {
                var contact = collision.GetContact(0);
                _visuals.CollisionSparks.transform.position = contact.point + contact.normal * 0.08f;
                _visuals.CollisionSparks.transform.rotation = Quaternion.LookRotation(
                    Vector3.Slerp(contact.normal, Vector3.up, 0.25f));
                int sparkCount = Mathf.Clamp(Mathf.RoundToInt(impact * 1.4f), 10, 32);
                _visuals.CollisionSparks.Emit(sparkCount);
            }
            if (impact > 6f)
            {
                OnCollisionImpact?.Invoke(Mathf.Clamp01((impact - 6f) / 35f));
            }
        }
    }
}
