using System.Collections.Generic;
using UnityEngine;

namespace RacingGame
{
    /// <summary>
    /// Autonomous spline-pursuit AI racer with curvature-based corner braking,
    /// dynamic racing line offsets, pack overtaking / collision avoidance, strategic nitro use,
    /// smooth rubber-banding integration, and stuck recovery.
    /// </summary>
    [RequireComponent(typeof(ArcadeCarController))]
    public class AICarDriver : MonoBehaviour
    {
        public float SkillMultiplier = 0.94f;
        public float PreferredLaneOffset = 0f;

        private ArcadeCarController _car;
        private TrackSpline _spline;
        private ArcadeCarController _playerCar;
        private ArcadeCarController _player2Car;
        private IReadOnlyList<ArcadeCarController> _allCars;

        private int _splineHint = -1;
        private float _stuckTimer;
        private float _reverseRecoveryTimer;
        private float _laneNoisePhase;
        private float _avoidLaneOffset;

        public void Initialize(
            TrackSpline spline,
            ArcadeCarController playerCar,
            float skillMultiplier,
            float laneOffset,
            ArcadeCarController player2Car = null,
            IReadOnlyList<ArcadeCarController> allCars = null)
        {
            _car = GetComponent<ArcadeCarController>();
            _spline = spline;
            _playerCar = playerCar;
            _player2Car = player2Car;
            _allCars = allCars;
            SkillMultiplier = skillMultiplier;
            PreferredLaneOffset = laneOffset;
            _laneNoisePhase = Random.Range(0f, 100f);
            _avoidLaneOffset = 0f;
        }

        private void Update()
        {
            if (_car == null || _spline == null || !_car.ControlsEnabled) return;

            float dt = Time.deltaTime;

            // Handle stuck recovery
            if (_reverseRecoveryTimer > 0f)
            {
                _reverseRecoveryTimer -= dt;
                _car.ThrottleInput = -0.8f;
                _car.SteerInput = -Mathf.Sign(_car.SteerInput == 0f ? 1f : _car.SteerInput);
                _car.DriftInput = false;
                _car.BoostInput = false;
                return;
            }

            if (Mathf.Abs(_car.CurrentSpeed) < 3.5f)
            {
                _stuckTimer += dt;
                if (_stuckTimer > 2.6f)
                {
                    _stuckTimer = 0f;
                    _car.ResetToTrack();
                    return;
                }
                else if (_stuckTimer > 1.5f)
                {
                    _reverseRecoveryTimer = 0.65f;
                    return;
                }
            }
            else
            {
                _stuckTimer = Mathf.Max(0f, _stuckTimer - dt * 2f);
            }

            float currentDist = _spline.GetClosestDistance(transform.position, ref _splineHint);

            // Speed-adaptive look-ahead distance
            float lookAhead = Mathf.Lerp(14f, 34f, _car.NormalizedSpeed);
            TrackSample targetSample = _spline.GetSampleAtDistance(currentDist + lookAhead);

            // Dynamic gentle racing line drift + clean multi-car pack overtaking & side-by-side separation!
            float targetAvoid = ComputePackAvoidanceOffset();
            _avoidLaneOffset = Mathf.Lerp(_avoidLaneOffset, targetAvoid, dt * 3.8f);

            float dynamicLane = PreferredLaneOffset + Mathf.Sin(Time.time * 0.45f + _laneNoisePhase) * 1.2f + _avoidLaneOffset;
            float maxLane = _spline.RoadWidth * 0.40f;
            dynamicLane = Mathf.Clamp(dynamicLane, -maxLane, maxLane);

            Vector3 targetPos = targetSample.Position + targetSample.Right * dynamicLane;
            Vector3 toTarget = targetPos - transform.position;
            toTarget.y = 0f;

            Vector3 carFwd = transform.forward;
            carFwd.y = 0f;
            carFwd.Normalize();

            float steerAngle = Vector3.SignedAngle(carFwd, toTarget.normalized, Vector3.up);
            float steerInput = Mathf.Clamp(steerAngle / 32f, -1f, 1f);

            // Corner curvature anticipation (adjusted for realistic braking distance & car tire grip)
            float aheadCurvature = _spline.GetMaxCurvatureAhead(currentDist, 12f, 76f);
            float cornerSeverity = Mathf.Clamp01((aheadCurvature - 0.0050f) / 0.016f);

            // Smooth rubber-banding multiplier computed from track progress by RubberBandingManager (1.0 = normal pace)
            float rubberBand = Mathf.Clamp(_car.RubberBandSpeedMultiplier, 0.75f, 1.15f);

            float gripCornerBonus = _car.Spec != null ? Mathf.Lerp(0.88f, 1.15f, Mathf.InverseLerp(1.15f, 1.7f, _car.Spec.TireGripMu)) : 1f;
            float cornerTargetSpeed = 26f * gripCornerBonus;
            float straightTargetSpeed = _car.MaxSpeed * SkillMultiplier * rubberBand;
            float desiredSpeed = Mathf.Lerp(straightTargetSpeed, cornerTargetSpeed, cornerSeverity);

            float throttle;
            if (cornerSeverity > 0.14f)
            {
                // Approaching a genuine corner: brake cleanly to hit corner entry speed
                if (_car.CurrentSpeed > desiredSpeed + 6f)
                    throttle = -0.85f;
                else if (_car.CurrentSpeed > desiredSpeed + 1.5f)
                    throttle = -0.25f;
                else if (_car.CurrentSpeed > desiredSpeed)
                    throttle = 0.20f;
                else
                    throttle = 1f;
            }
            else
            {
                // On straights / gentle sweeps: NEVER abruptly brake for rubber-banding — smoothly feather throttle & coast!
                if (_car.CurrentSpeed > desiredSpeed)
                    throttle = Mathf.InverseLerp(desiredSpeed + 4.5f, desiredSpeed - 0.5f, _car.CurrentSpeed) * 0.55f;
                else
                    throttle = 1f;
            }

            // Drift through sharp corners at high speed
            bool shouldDrift = cornerSeverity > 0.65f && _car.CurrentSpeed > 32f && Mathf.Abs(steerInput) > 0.55f;

            // Fire nitro on straights only when not currently being eased back ahead of a trailing player
            bool isLeadThrottled = rubberBand < 0.965f;
            bool shouldBoost = !isLeadThrottled && cornerSeverity < 0.18f && _car.Nitro > 45f && Mathf.Abs(steerInput) < 0.25f && throttle > 0.8f;

            _car.SteerInput = steerInput;
            _car.ThrottleInput = throttle;
            _car.DriftInput = shouldDrift;
            _car.BoostInput = shouldBoost;
        }

        /// <summary>
        /// Smoothly nudges this AI racer's target lane around slower cars ahead or side-by-side rivals
        /// so a 10-car pack races cleanly wheel-to-wheel without piling up into bumpers.
        /// </summary>
        private float ComputePackAvoidanceOffset()
        {
            if (_allCars == null || _allCars.Count <= 1) return 0f;

            Vector3 myPos = transform.position;
            Vector3 myFwd = transform.forward;
            myFwd.y = 0f;
            if (myFwd.sqrMagnitude < 0.001f) myFwd = Vector3.forward;
            myFwd.Normalize();
            Vector3 myRight = Vector3.Cross(Vector3.up, myFwd).normalized;

            float steerShift = 0f;
            for (int i = 0; i < _allCars.Count; i++)
            {
                var other = _allCars[i];
                if (other == null || other == _car) continue;

                Vector3 delta = other.transform.position - myPos;
                delta.y = 0f;
                float sqr = delta.sqrMagnitude;
                if (sqr > 256f || sqr < 0.01f) continue; // Only check cars within 16m

                float fwdDist = Vector3.Dot(delta, myFwd);
                float latDist = Vector3.Dot(delta, myRight);

                if (fwdDist > 1.5f && fwdDist < 15.0f && Mathf.Abs(latDist) < 2.5f)
                {
                    // Car directly ahead: shift smoothly to the clearer side to overtake!
                    float proximity = 1f - (fwdDist / 15.0f);
                    float passDir = (Mathf.Abs(latDist) > 0.35f) ? -Mathf.Sign(latDist) : (PreferredLaneOffset >= 0f ? -1f : 1f);
                    steerShift += passDir * proximity * 3.4f;
                }
                else if (Mathf.Abs(fwdDist) <= 4.8f && Mathf.Abs(latDist) < 2.8f)
                {
                    // Wheel-to-wheel side-by-side: give clean racing room
                    float sideProx = 1f - (Mathf.Abs(latDist) / 2.8f);
                    float pushDir = (latDist >= 0f) ? -1f : 1f;
                    steerShift += pushDir * sideProx * 2.0f;
                }
            }

            return Mathf.Clamp(steerShift, -4.5f, 4.5f);
        }
    }
}
