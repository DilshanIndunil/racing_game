using UnityEngine;

namespace RacingGame
{
    /// <summary>
    /// Autonomous spline-pursuit AI racer with curvature-based corner braking,
    /// dynamic racing line offsets, strategic nitro use, subtle rubber-banding, and stuck recovery.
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

        private int _splineHint = -1;
        private float _stuckTimer;
        private float _reverseRecoveryTimer;
        private float _laneNoisePhase;

        public void Initialize(TrackSpline spline, ArcadeCarController playerCar, float skillMultiplier, float laneOffset, ArcadeCarController player2Car = null)
        {
            _car = GetComponent<ArcadeCarController>();
            _spline = spline;
            _playerCar = playerCar;
            _player2Car = player2Car;
            SkillMultiplier = skillMultiplier;
            PreferredLaneOffset = laneOffset;
            _laneNoisePhase = Random.Range(0f, 100f);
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

            // Dynamic gentle racing line drift
            float dynamicLane = PreferredLaneOffset + Mathf.Sin(Time.time * 0.45f + _laneNoisePhase) * 1.4f;
            float maxLane = _spline.RoadWidth * 0.36f;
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

            // Subtle rubber-banding relative to the leading human player (supports 1P & 2P multiplayer!)
            float rubberBand = 1f;
            ArcadeCarController leadHuman = _playerCar;
            if (_player2Car != null && !_player2Car.HasFinished)
            {
                if (leadHuman == null || leadHuman.HasFinished || _player2Car.TotalProgress > leadHuman.TotalProgress)
                    leadHuman = _player2Car;
            }
            if (leadHuman != null && !_car.HasFinished && !leadHuman.HasFinished)
            {
                float gap = leadHuman.TotalProgress - _car.TotalProgress; // > 0 means human leader is ahead
                if (gap > 25f) rubberBand = Mathf.Lerp(1f, 1.10f, Mathf.Clamp01((gap - 25f) / 140f));
                else if (gap < -35f) rubberBand = Mathf.Lerp(1f, 0.90f, Mathf.Clamp01((-gap - 35f) / 140f));
            }

            float gripCornerBonus = _car.Spec != null ? Mathf.Lerp(0.88f, 1.15f, Mathf.InverseLerp(1.15f, 1.7f, _car.Spec.TireGripMu)) : 1f;
            float cornerTargetSpeed = 26f * gripCornerBonus;
            float desiredSpeed = Mathf.Lerp(_car.MaxSpeed * SkillMultiplier * rubberBand, cornerTargetSpeed, cornerSeverity);
            float throttle;
            if (_car.CurrentSpeed > desiredSpeed + 6f)
                throttle = -0.85f;
            else if (_car.CurrentSpeed > desiredSpeed + 1.5f)
                throttle = -0.25f;
            else if (_car.CurrentSpeed > desiredSpeed)
                throttle = 0.2f;
            else
                throttle = 1f;

            // Drift through sharp corners at high speed
            bool shouldDrift = cornerSeverity > 0.65f && _car.CurrentSpeed > 32f && Mathf.Abs(steerInput) > 0.55f;

            // Fire nitro on straight sections when gauge is healthy
            bool shouldBoost = cornerSeverity < 0.18f && _car.Nitro > 45f && Mathf.Abs(steerInput) < 0.25f && throttle > 0.8f;

            _car.SteerInput = steerInput;
            _car.ThrottleInput = throttle;
            _car.DriftInput = shouldDrift;
            _car.BoostInput = shouldBoost;
        }
    }
}
