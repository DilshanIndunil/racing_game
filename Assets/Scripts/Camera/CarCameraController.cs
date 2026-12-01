using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

namespace RacingGame
{
    /// <summary>
    /// Smooth chase camera with 3 camera modes (Close, Far, Hood), Alt + Mouse 360° free-look
    /// with automatic smooth return on release, speed/nitro dynamic FOV, impact shake, and showcase orbit.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class CarCameraController : MonoBehaviour
    {
        public enum CameraMode
        {
            ChaseClose = 0,
            ChaseFar = 1,
            FirstPerson = 2,
            HoodCam = 3
        }

        [Header("Alt + Mouse Free-Look")]
        public float MouseSensitivityX = 0.24f;
        public float MouseSensitivityY = 0.18f;
        public float ResetReturnSpeed = 9.5f;

        public ArcadeCarController Target { get; private set; }
        public CameraMode CurrentMode { get; private set; } = CameraMode.ChaseClose;
        public bool IsFirstPerson => CurrentMode == CameraMode.FirstPerson;
        public bool ShowcaseOrbit { get; set; } = true;
        public bool AllowMouseFreeLook { get; set; } = true;
        public bool IsFreeLooking { get; private set; }

        private CameraMode _lastThirdPersonMode = CameraMode.ChaseClose;
        private float _cockpitSteerLookYaw;
        private Vector3 _cockpitGOffset;
        private float _cockpitGRollDeg;
        private float _cockpitGPitchDeg;
        private Transform _countdownStarterFocus;

        // Shared URP post-process references driven smoothly by primary player camera
        private static ChromaticAberration _sharedChromAb;
        private static Vignette _sharedVignette;
        private static MotionBlur _sharedMotionBlur;

        public static void BindPostProcessEffects(ChromaticAberration chrom, Vignette vig, MotionBlur mb)
        {
            _sharedChromAb = chrom;
            _sharedVignette = vig;
            _sharedMotionBlur = mb;
        }
        private Camera _cam;
        private Vector3 _smoothedForward = Vector3.forward;
        private float _smoothedSlopeY;
        private float _shakeAmount;
        private float _orbitAngle = 25f;

        // Cinematic Race-Start Intro Sequence (Grid Establishing Glide -> Wheel Close-Up -> Rear Sweep -> Chase Cam)
        private bool _introActive;
        private float _introTimer;
        private float _introGridDuration = 2.35f;
        private float _introCountdownDuration = 4.50f;
        private Vector3 _introStartLinePos;
        private Vector3 _introGridForward = Vector3.forward;
        private Vector3 _introGridRight = Vector3.right;
        private bool _introSnapFirstFrame;
        private bool _introWheelCutApplied;

        // Alt + Mouse Free-Look state
        private float _freeLookYaw;
        private float _freeLookPitch;
        private float _freeLookZoom;
        private float _freeLookBlend;
        private bool _cursorLockedByFreeLook;

        private void Awake()
        {
            _cam = GetComponent<Camera>();
            _cam.nearClipPlane = 0.25f;
            _cam.farClipPlane = 4500f;
            _cam.fieldOfView = 64f;
        }

        private void OnDisable()
        {
            if (Target != null) Target.SetCockpitViewActive(false);
            ReleaseFreeLookCursor();
        }

        private void OnDestroy()
        {
            if (Target != null) Target.SetCockpitViewActive(false);
            ReleaseFreeLookCursor();
        }

        public void SetTarget(ArcadeCarController target)
        {
            if (Target != null)
            {
                Target.SetCockpitViewActive(false);
                Target.OnCollisionImpact -= HandleImpact;
                Target.OnBoostPadTriggered -= HandleBoostPad;
            }

            Target = target;

            if (Target != null)
            {
                Target.OnCollisionImpact += HandleImpact;
                Target.OnBoostPadTriggered += HandleBoostPad;
                _smoothedForward = Target.transform.forward;
                ResetFreeLookImmediate();
                SnapToTarget();
            }
        }

        public void SetCountdownFocus(Transform starterGirl)
        {
            _countdownStarterFocus = starterGirl;
            if (starterGirl == null)
            {
                StopStartIntro();
            }
        }

        /// <summary>
        /// Launches the 3-phase cinematic race-start camera choreography:
        /// Phase 1 (Grid Sweep): Front-left broadcast glide showing all lined-up cars on the grid.
        /// Phase 2 (5 -> 4): Crisp cut to low rear-left wheel & fender close-up gliding around the car.
        /// Phase 3 (3 -> 2 -> 1 -> GO!): Smooth rear-quarter orbit rising directly into the live driving Chase Cam.
        /// </summary>
        public void BeginStartIntro(Vector3 startLinePos, Vector3 gridForward, float gridSweepDuration = 2.35f, float countdownDuration = 4.50f)
        {
            _introActive = true;
            _introTimer = 0f;
            _introGridDuration = Mathf.Max(0.4f, gridSweepDuration);
            _introCountdownDuration = Mathf.Max(1.0f, countdownDuration);
            _introStartLinePos = startLinePos;

            Vector3 fwd = gridForward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            _introGridForward = fwd.normalized;
            _introGridRight = Vector3.Cross(Vector3.up, _introGridForward).normalized;

            _introSnapFirstFrame = true;
            _introWheelCutApplied = false;
            _countdownStarterFocus = null;
            ReleaseFreeLookCursor();
            IsFreeLooking = false;
        }

        public void StopStartIntro()
        {
            _introActive = false;
            _introWheelCutApplied = false;
            _introSnapFirstFrame = false;
            if (Target != null)
            {
                Vector3 fwd = Target.transform.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude > 0.001f) _smoothedForward = fwd.normalized;
            }
        }

        public void AddMicroShake(float amount)
        {
            _shakeAmount = Mathf.Max(_shakeAmount, amount);
        }

        public void CycleCameraMode()
        {
            if (CurrentMode == CameraMode.ChaseClose || CurrentMode == CameraMode.ChaseFar)
                _lastThirdPersonMode = CurrentMode;

            CurrentMode = (CameraMode)(((int)CurrentMode + 1) % 4);
            SyncCockpitState();
        }

        /// <summary>
        /// Dedicated single-button toggle (B key) between Third-Person view and First-Person Cockpit view!
        /// </summary>
        public void ToggleFirstPersonView()
        {
            if (CurrentMode == CameraMode.FirstPerson)
            {
                CurrentMode = _lastThirdPersonMode;
            }
            else
            {
                if (CurrentMode == CameraMode.ChaseClose || CurrentMode == CameraMode.ChaseFar)
                    _lastThirdPersonMode = CurrentMode;
                CurrentMode = CameraMode.FirstPerson;
            }
            SyncCockpitState();
        }

        private void SyncCockpitState()
        {
            bool cockpitNow = (CurrentMode == CameraMode.FirstPerson) && !ShowcaseOrbit && !_introActive && _countdownStarterFocus == null;
            if (Target != null) Target.SetCockpitViewActive(cockpitNow);
            if (_cam != null) _cam.nearClipPlane = cockpitNow ? 0.05f : 0.25f;
        }

        public void SnapToTarget()
        {
            if (Target == null) return;
            _smoothedForward = Target.transform.forward;
            Vector3 desiredPos = Target.transform.position - Target.transform.forward * 8.2f + Vector3.up * 3.5f;
            transform.position = desiredPos;
            transform.LookAt(Target.transform.position + Target.transform.forward * 6f + Vector3.up * 1.1f);
        }

        private void ResetFreeLookImmediate()
        {
            _freeLookYaw = 0f;
            _freeLookPitch = 0f;
            _freeLookZoom = 0f;
            _freeLookBlend = 0f;
            IsFreeLooking = false;
            ReleaseFreeLookCursor();
        }

        private void UpdateDynamicPostProcess(float dt)
        {
            // Only the primary Player 1 camera drives the shared global post-processing volume
            if (!AllowMouseFreeLook || Target == null) return;

            if (_sharedChromAb != null)
            {
                float speedFactor = Mathf.Clamp01((Target.SpeedKmh - 210f) / 110f);
                float targetChrom = (Target.IsBoosting ? 0.16f : 0f) + speedFactor * 0.04f + Target.SlipstreamIntensity * 0.05f;
                _sharedChromAb.intensity.value = Mathf.Lerp(_sharedChromAb.intensity.value, targetChrom, dt * 7f);
            }

            if (_sharedVignette != null)
            {
                float targetVig = 0.15f + Target.NormalizedSpeed * 0.05f + (Target.IsBoosting ? 0.05f : 0f);
                _sharedVignette.intensity.value = Mathf.Lerp(_sharedVignette.intensity.value, targetVig, dt * 6f);
            }

            if (_sharedMotionBlur != null)
            {
                float mbTarget = GraphicsQualitySettings.CurrentPreset == GraphicsPreset.Low
                    ? 0f
                    : (GraphicsQualitySettings.CurrentPreset == GraphicsPreset.Medium ? 0.16f : 0.24f);
                _sharedMotionBlur.intensity.value = mbTarget;
            }
        }

        private void ReleaseFreeLookCursor()
        {
            if (_cursorLockedByFreeLook)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                _cursorLockedByFreeLook = false;
            }
        }

        private void HandleImpact(float intensity)
        {
            _shakeAmount = Mathf.Max(_shakeAmount, intensity * 0.65f);
        }

        private void HandleBoostPad()
        {
            _shakeAmount = Mathf.Max(_shakeAmount, 0.28f);
        }

        private void LateUpdate()
        {
            if (Target == null) return;

            float dt = Time.deltaTime;

            if (ShowcaseOrbit || Time.timeScale < 0.01f)
            {
                if (ShowcaseOrbit && Target.IsCockpitViewActive) Target.SetCockpitViewActive(false);
                if (ShowcaseOrbit && _cam != null) _cam.nearClipPlane = 0.25f;
                ReleaseFreeLookCursor();
                IsFreeLooking = false;
                if (ShowcaseOrbit)
                {
                    _orbitAngle += dt * 14f;
                    float rad = _orbitAngle * Mathf.Deg2Rad;
                    Vector3 orbitOffset = new Vector3(Mathf.Sin(rad) * 9.5f, 3.4f, Mathf.Cos(rad) * 9.5f);
                    Vector3 desired = Target.transform.position + orbitOffset;
                    transform.position = Vector3.Lerp(transform.position, desired, dt * 4f);
                    transform.LookAt(Target.transform.position + Vector3.up * 1.1f);
                    _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, 56f, dt * 4f);
                }
                return;
            }

            // --- 3-Phase Cinematic Race-Start Intro Camera (Grid Sweep -> Wheel Close-Up -> Rear Orbit -> Chase Cam) ---
            if (_introActive)
            {
                if (Target.IsCockpitViewActive) Target.SetCockpitViewActive(false);
                if (_cam != null) _cam.nearClipPlane = 0.25f;
                UpdateStartIntroCamera(dt);
                return;
            }

            // Legacy fallback focus if ever set directly
            if (_countdownStarterFocus != null)
            {
                if (Target.IsCockpitViewActive) Target.SetCockpitViewActive(false);
                if (_cam != null) _cam.nearClipPlane = 0.25f;
                ReleaseFreeLookCursor();
                Vector3 fwd = Target.transform.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
                fwd.Normalize();

                // Frame from just behind front row looking straight at the Starter Girl with both cars & crowd in view
                Vector3 focusPos = _countdownStarterFocus.position;
                Vector3 camTargetPos = focusPos - fwd * 11.5f + Vector3.up * 2.65f;
                Vector3 lookTarget = focusPos + Vector3.up * 1.15f;

                transform.position = Vector3.Lerp(transform.position, camTargetPos, dt * 6.5f);
                Quaternion lookRot = Quaternion.LookRotation((lookTarget - transform.position).normalized, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, lookRot, dt * 8f);
                _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, 54f, dt * 5f);
                return;
            }

            // --- Alt + Mouse Free-Look Input (Player 1 / Single Player only) ---
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            bool altHeld = AllowMouseFreeLook && kb != null && (kb.leftAltKey.isPressed || kb.rightAltKey.isPressed);
            IsFreeLooking = altHeld;

            if (altHeld)
            {
                if (!_cursorLockedByFreeLook)
                {
                    Cursor.lockState = CursorLockMode.Locked;
                    Cursor.visible = false;
                    _cursorLockedByFreeLook = true;
                }

                if (mouse != null)
                {
                    Vector2 delta = mouse.delta.ReadValue();
                    _freeLookYaw = Mathf.Repeat(_freeLookYaw + delta.x * MouseSensitivityX + 180f, 360f) - 180f;
                    _freeLookPitch = Mathf.Clamp(_freeLookPitch - delta.y * MouseSensitivityY, -12f, 44f);

                    float scrollY = mouse.scroll.y.ReadValue();
                    if (Mathf.Abs(scrollY) > 0.01f)
                    {
                        _freeLookZoom = Mathf.Clamp(_freeLookZoom - Mathf.Sign(scrollY) * 0.75f, -3.2f, 4.5f);
                    }
                }

                _freeLookBlend = Mathf.Lerp(_freeLookBlend, 1f, dt * 12f);
            }
            else
            {
                ReleaseFreeLookCursor();

                // Smoothly glide yaw (shortest arc), pitch, zoom & blend back to default angle on Alt release!
                _freeLookYaw = Mathf.Lerp(_freeLookYaw, 0f, dt * ResetReturnSpeed);
                _freeLookPitch = Mathf.Lerp(_freeLookPitch, 0f, dt * ResetReturnSpeed);
                _freeLookZoom = Mathf.Lerp(_freeLookZoom, 0f, dt * ResetReturnSpeed);
                _freeLookBlend = Mathf.Lerp(_freeLookBlend, 0f, dt * ResetReturnSpeed);

                if (_freeLookBlend < 0.005f)
                {
                    _freeLookBlend = 0f;
                    _freeLookYaw = 0f;
                    _freeLookPitch = 0f;
                    _freeLookZoom = 0f;
                }
            }

            // --- Dedicated First-Person Cockpit View (inside the car behind the rotating steering wheel!) ---
            if (CurrentMode == CameraMode.FirstPerson)
            {
                if (!Target.IsCockpitViewActive) Target.SetCockpitViewActive(true);
                if (_cam.nearClipPlane > 0.06f) _cam.nearClipPlane = 0.05f;

                Transform anchor = Target.CockpitCameraAnchor;
                Vector3 eyePos;
                Quaternion baseEyeRot;

                if (anchor != null)
                {
                    eyePos = anchor.position;
                    baseEyeRot = anchor.rotation;
                }
                else
                {
                    Transform body = Target.VisualBodyTransform != null ? Target.VisualBodyTransform : Target.transform;
                    eyePos = body.TransformPoint(new Vector3(-0.35f, 1.07f, -0.14f));
                    baseEyeRot = body.rotation * Quaternion.Euler(5f, 0f, 0f);
                }

                // Subtle apex look-into-corner head turn + realistic G-force driver head sway, braking dive & curb rumble!
                float targetApexYaw = Target.ControlsEnabled ? (Target.SteerInput * 4.8f) : 0f;
                _cockpitSteerLookYaw = Mathf.Lerp(_cockpitSteerLookYaw, targetApexYaw, dt * 7f);

                float latG = Mathf.Clamp(Target.LateralAccelG, -2.2f, 2.2f);
                float lonG = Mathf.Clamp(Target.LongitudinalAccelG, -2.2f, 2.2f);
                Vector3 desiredGOffset = new Vector3(
                    Mathf.Clamp(-latG * 0.014f, -0.032f, 0.032f),
                    Mathf.Clamp(-Mathf.Abs(latG) * 0.004f, -0.010f, 0.010f),
                    Mathf.Clamp(-lonG * 0.018f, -0.042f, 0.036f));
                _cockpitGOffset = Vector3.Lerp(_cockpitGOffset, desiredGOffset, dt * 8.5f);
                _cockpitGRollDeg = Mathf.Lerp(_cockpitGRollDeg, Mathf.Clamp(-latG * 1.15f, -2.4f, 2.4f), dt * 8f);
                _cockpitGPitchDeg = Mathf.Lerp(_cockpitGPitchDeg, Mathf.Clamp(-lonG * 1.05f, -2.0f, 2.2f), dt * 8.5f);

                float cockpitFreeYaw = Mathf.Clamp(_freeLookYaw, -72f, 72f) * _freeLookBlend;
                float cockpitFreePitch = Mathf.Clamp(_freeLookPitch, -14f, 24f) * _freeLookBlend;

                // Subtle high-speed / curb / off-track chassis micro-vibration inside the cabin
                float rumble = Target.SurfaceRumbleAmount;
                float speedBuzz = Target.IsGrounded ? Mathf.Clamp01((Target.SpeedKmh - 140f) / 180f) * 0.0022f : 0f;
                float vibAmp = speedBuzz + rumble * 0.0095f;
                Vector3 microVib = Vector3.zero;
                if (vibAmp > 0.0002f && Target.CurrentSpeed > 4f)
                {
                    float t = Time.time * 42f;
                    microVib = new Vector3(Mathf.Sin(t * 1.3f) * vibAmp * 0.6f, Mathf.Cos(t * 1.9f) * vibAmp, 0f);
                }

                Transform bodyRef = Target.VisualBodyTransform != null ? Target.VisualBodyTransform : Target.transform;
                transform.position = eyePos + bodyRef.TransformVector(_cockpitGOffset + microVib);
                if (_shakeAmount > 0.001f)
                {
                    transform.position += Random.insideUnitSphere * (_shakeAmount * 0.25f);
                    _shakeAmount = Mathf.MoveTowards(_shakeAmount, 0f, dt * 2.4f);
                }

                transform.rotation = baseEyeRot * Quaternion.Euler(
                    cockpitFreePitch + _cockpitGPitchDeg,
                    _cockpitSteerLookYaw + cockpitFreeYaw,
                    _cockpitGRollDeg);

                float cockpitFov = 65f + Target.NormalizedSpeed * 8f + (Target.IsBoosting ? 6.5f : 0f) + Target.SlipstreamIntensity * 2.2f;
                _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, cockpitFov, dt * 7f);
                UpdateDynamicPostProcess(dt);
                return;
            }

            if (Target.IsCockpitViewActive) Target.SetCockpitViewActive(false);
            if (_cam.nearClipPlane < 0.20f) _cam.nearClipPlane = 0.25f;
            UpdateDynamicPostProcess(dt);

            // Compute desired forward reference + smoothed slope pitch for steep climbs & downhill drops
            Vector3 rawCarFwd = Target.transform.forward;
            float slopeY = Mathf.Clamp(rawCarFwd.y, -0.35f, 0.35f);
            _smoothedSlopeY = Mathf.Lerp(_smoothedSlopeY, slopeY, dt * 4.8f);

            Vector3 carFwd = rawCarFwd;
            carFwd.y = 0f;
            if (carFwd.sqrMagnitude < 0.001f) carFwd = Vector3.forward;
            carFwd.Normalize();

            _smoothedForward = Vector3.Slerp(_smoothedForward, carFwd, dt * 7.5f).normalized;

            // Slope-adaptive vertical offset: lifts gently on downhill drops so you clearly see the road below,
            // and tilts look-ahead up along mountain climbs so you clearly see upcoming crests & corners!
            float downhillCamLift = Mathf.Max(0f, -_smoothedSlopeY) * 5.2f;
            float uphillCamDrop = Mathf.Max(0f, _smoothedSlopeY) * 1.4f;
            float slopeLookShiftY = _smoothedSlopeY * 10.5f;

            // Default camera target position & look point for the active mode
            Vector3 defaultPos;
            Vector3 defaultLook;
            float baseFov;
            float freeOrbitDist;

            switch (CurrentMode)
            {
                case CameraMode.ChaseFar:
                    defaultPos = Target.transform.position - _smoothedForward * 11.2f + Vector3.up * (4.6f + downhillCamLift - uphillCamDrop);
                    defaultLook = Target.transform.position + _smoothedForward * 10f + Vector3.up * (1.3f + slopeLookShiftY);
                    baseFov = 66f;
                    freeOrbitDist = 11.2f;
                    break;

                case CameraMode.HoodCam:
                    defaultPos = Target.transform.TransformPoint(new Vector3(0f, 1.52f, 0.55f));
                    defaultLook = Target.transform.TransformPoint(new Vector3(0f, 1.35f, 25f));
                    baseFov = 72f;
                    freeOrbitDist = 7.6f;
                    break;

                default: // ChaseClose
                    defaultPos = Target.transform.position - _smoothedForward * 7.8f + Vector3.up * (3.25f + downhillCamLift - uphillCamDrop);
                    defaultLook = Target.transform.position + _smoothedForward * 9f + Vector3.up * (1.25f + slopeLookShiftY);
                    baseFov = 63f;
                    freeOrbitDist = 8.2f;
                    break;
            }

            // Blend between Default Camera and Alt + Mouse 360° Orbit Camera
            Vector3 finalPos;
            Vector3 finalLook;

            if (_freeLookBlend > 0.001f)
            {
                Vector3 pivotCenter = Target.transform.position + Vector3.up * 1.18f;
                float dist = Mathf.Max(4.2f, freeOrbitDist + _freeLookZoom);
                float basePitch = 17f;

                Quaternion baseBasis = Quaternion.LookRotation(_smoothedForward, Vector3.up);
                Quaternion orbitRot = baseBasis * Quaternion.Euler(basePitch + _freeLookPitch, _freeLookYaw, 0f);
                Vector3 freePos = pivotCenter - (orbitRot * Vector3.forward) * dist;

                // Keep camera cleanly above road surface
                if (freePos.y < Target.transform.position.y + 0.65f)
                    freePos.y = Target.transform.position.y + 0.65f;

                finalPos = Vector3.Lerp(defaultPos, freePos, _freeLookBlend);
                finalLook = Vector3.Lerp(defaultLook, pivotCenter, _freeLookBlend);
                transform.position = Vector3.Lerp(transform.position, finalPos, dt * 16f);
            }
            else
            {
                finalPos = defaultPos;
                finalLook = defaultLook;
                if (CurrentMode == CameraMode.HoodCam)
                    transform.position = finalPos;
                else
                    transform.position = Vector3.Lerp(transform.position, finalPos, dt * (CurrentMode == CameraMode.ChaseFar ? 10f : 12f));
            }

            // Camera shake decay
            if (_shakeAmount > 0.001f)
            {
                Vector3 shake = Random.insideUnitSphere * _shakeAmount;
                transform.position += shake;
                _shakeAmount = Mathf.MoveTowards(_shakeAmount, 0f, dt * 2.2f);
            }

            Quaternion desiredRot = Quaternion.LookRotation((finalLook - transform.position).normalized, Vector3.up);
            float rotSpeed = (_freeLookBlend > 0.01f) ? 20f : (CurrentMode == CameraMode.HoodCam ? 28f : 11f);
            transform.rotation = Quaternion.Slerp(transform.rotation, desiredRot, dt * rotSpeed);

            // Speed & Nitro dynamic FOV kick
            float speedFov = Target.NormalizedSpeed * 12f;
            float boostFov = Target.IsBoosting ? 11f : 0f;
            float desiredFov = baseFov + speedFov + boostFov;
            _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, desiredFov, dt * 6.5f);
        }

        private void UpdateStartIntroCamera(float dt)
        {
            ReleaseFreeLookCursor();
            IsFreeLooking = false;

            Vector3 carPos = Target.transform.position;
            Vector3 carFwd = Target.transform.forward;
            carFwd.y = 0f;
            if (carFwd.sqrMagnitude < 0.001f) carFwd = _introGridForward;
            carFwd.Normalize();
            Vector3 carRight = Vector3.Cross(Vector3.up, carFwd).normalized;
            _smoothedForward = carFwd;

            // Compute the exact target driving Chase Cam pose so Phase 3 lands on it with ZERO jump on GO!
            Vector3 chaseEndPos;
            Vector3 chaseEndLook;
            float chaseEndFov;
            switch (CurrentMode)
            {
                case CameraMode.ChaseFar:
                    chaseEndPos = carPos - carFwd * 11.2f + Vector3.up * 4.6f;
                    chaseEndLook = carPos + carFwd * 10f + Vector3.up * 1.3f;
                    chaseEndFov = 66f;
                    break;
                case CameraMode.HoodCam:
                    chaseEndPos = Target.transform.TransformPoint(new Vector3(0f, 1.52f, 0.55f));
                    chaseEndLook = Target.transform.TransformPoint(new Vector3(0f, 1.35f, 25f));
                    chaseEndFov = 72f;
                    break;
                default:
                    chaseEndPos = carPos - carFwd * 7.8f + Vector3.up * 3.25f;
                    chaseEndLook = carPos + carFwd * 9f + Vector3.up * 1.25f;
                    chaseEndFov = 63f;
                    break;
            }

            Vector3 desiredPos;
            Vector3 desiredLook;
            float desiredFov;
            bool hardCut = _introSnapFirstFrame;
            _introSnapFirstFrame = false;

            if (_introTimer < _introGridDuration)
            {
                // PHASE 1: Elevated Front-Left Broadcast Crane Glide looking diagonally across all lined-up cars!
                float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_introTimer / _introGridDuration));
                Vector3 pStart = _introStartLinePos + _introGridForward * 1.6f - _introGridRight * 5.6f + Vector3.up * 2.85f;
                Vector3 pEnd = _introStartLinePos - _introGridForward * 0.2f - _introGridRight * 1.8f + Vector3.up * 2.25f;
                desiredPos = Vector3.Lerp(pStart, pEnd, u);

                Vector3 lookStart = _introStartLinePos - _introGridForward * 13.5f + _introGridRight * 0.3f + Vector3.up * 1.00f;
                Vector3 lookEnd = _introStartLinePos - _introGridForward * 11.2f - _introGridRight * 0.6f + Vector3.up * 0.92f;
                desiredLook = Vector3.Lerp(lookStart, lookEnd, u);
                desiredFov = Mathf.Lerp(48f, 45f, u);
            }
            else
            {
                float cdTime = _introTimer - _introGridDuration;
                float wheelPhaseDur = _introCountdownDuration * 0.40f; // Covers 5 -> 4 (~1.80s)

                // Exact Phase 2 end pose (reused as Phase 3 Bezier start P0 for 100% seamless handoff!)
                Vector3 wheelEndPos = carPos - carRight * 2.35f + Vector3.up * 1.02f - carFwd * 3.15f;
                Vector3 wheelEndLook = carPos - carFwd * 0.40f + carRight * 0.20f + Vector3.up * 0.78f;

                if (cdTime < wheelPhaseDur)
                {
                    // PHASE 2 (5 -> 4): Crisp cinematic cut straight to low rear-left wheel & fender close-up!
                    if (!_introWheelCutApplied)
                    {
                        _introWheelCutApplied = true;
                        hardCut = true;
                    }

                    float w = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(cdTime / Mathf.Max(0.01f, wheelPhaseDur)));
                    Vector3 wheelStartPos = carPos - carRight * 2.55f + Vector3.up * 0.72f - carFwd * 1.15f;
                    Vector3 wheelStartLook = carPos - carFwd * 1.25f - carRight * 0.25f + Vector3.up * 0.54f;

                    desiredPos = Vector3.Lerp(wheelStartPos, wheelEndPos, w);
                    desiredLook = Vector3.Lerp(wheelStartLook, wheelEndLook, w);
                    desiredFov = Mathf.Lerp(45f, 50f, w);
                }
                else
                {
                    // PHASE 3 (3 -> 2 -> 1 -> GO!): Silky Cubic Bezier sweep around rear-left corner into exact Chase Cam!
                    float sweepDur = Mathf.Max(0.1f, _introCountdownDuration - wheelPhaseDur);
                    float rawS = Mathf.Clamp01((cdTime - wheelPhaseDur) / sweepDur);
                    float s = rawS * rawS * (3f - 2f * rawS);

                    Vector3 b0 = wheelEndPos;
                    Vector3 b1 = carPos - carRight * 2.15f + Vector3.up * 1.55f - carFwd * 5.45f; // Low rear-3/4 hero angle on "3"
                    Vector3 b2 = carPos - carRight * 0.55f + Vector3.up * 2.55f - carFwd * 6.95f; // Centering cleanly on "2"
                    Vector3 b3 = chaseEndPos;                                                     // Exact Chase Cam on "1" -> "GO!"

                    desiredPos = EvaluateCubicBezier(b0, b1, b2, b3, s);
                    desiredLook = Vector3.Lerp(wheelEndLook, chaseEndLook, Mathf.SmoothStep(0f, 1f, rawS));
                    desiredFov = Mathf.Lerp(50f, chaseEndFov, s);
                }
            }

            if (hardCut)
            {
                transform.position = desiredPos;
                transform.rotation = Quaternion.LookRotation((desiredLook - desiredPos).normalized, Vector3.up);
                _cam.fieldOfView = desiredFov;
            }
            else
            {
                transform.position = Vector3.Lerp(transform.position, desiredPos, Mathf.Clamp01(dt * 14f));
                Quaternion targetRot = Quaternion.LookRotation((desiredLook - transform.position).normalized, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Mathf.Clamp01(dt * 14f));
                _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, desiredFov, Mathf.Clamp01(dt * 10f));
            }

            if (_shakeAmount > 0.001f)
            {
                transform.position += Random.insideUnitSphere * _shakeAmount;
                _shakeAmount = Mathf.MoveTowards(_shakeAmount, 0f, dt * 2.6f);
            }

            _introTimer += dt;
        }

        private static Vector3 EvaluateCubicBezier(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float u = 1f - t;
            float tt = t * t;
            float uu = u * u;
            return (uu * u) * p0 + (3f * uu * t) * p1 + (3f * u * tt) * p2 + (tt * t) * p3;
        }
    }
}
