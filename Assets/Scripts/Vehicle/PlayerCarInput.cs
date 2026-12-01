using UnityEngine;
using UnityEngine.InputSystem;

namespace RacingGame
{
    /// <summary>
    /// Reads Unity 6 New Input System (Keyboard + Gamepad) and feeds ArcadeCarController.
    /// </summary>
    [RequireComponent(typeof(ArcadeCarController))]
    public class PlayerCarInput : MonoBehaviour
    {
        /// <summary>
        /// Player-customizable steering sensitivity (1.0 = default). Persisted via RaceManager & Settings UI.
        /// </summary>
        public static float SteeringSensitivity = 1.0f;

        /// <summary>1 = Single Player / Multiplayer P1, 2 = Multiplayer P2.</summary>
        public int PlayerIndex = 1;
        public bool IsSinglePlayerMode = true;

        private ArcadeCarController _car;
        private CarCameraController _camera;

        private float _smoothSteer;

        private void Awake()
        {
            _car = GetComponent<ArcadeCarController>();
            ControlBindings.EnsureLoaded();
        }

        public void SetCamera(CarCameraController cam)
        {
            _camera = cam;
        }

        public void Configure(int playerIndex, bool singlePlayerMode, CarCameraController cam)
        {
            PlayerIndex = Mathf.Clamp(playerIndex, 1, 2);
            IsSinglePlayerMode = singlePlayerMode;
            _camera = cam;
        }

        private void Update()
        {
            if (_car == null) return;

            float throttle = 0f;
            float steerTarget = 0f;
            bool drift = false;
            bool boost = false;
            bool resetPressed = false;
            bool camPressed = false;
            bool firstPersonTogglePressed = false;

            var kb = Keyboard.current;
            if (kb != null)
            {
                if (ControlBindings.IsKeyPressed(kb, PlayerIndex, ControlAction.Accelerate, IsSinglePlayerMode)) throttle += 1f;
                if (ControlBindings.IsKeyPressed(kb, PlayerIndex, ControlAction.Brake, IsSinglePlayerMode)) throttle -= 1f;

                if (ControlBindings.IsKeyPressed(kb, PlayerIndex, ControlAction.SteerRight, IsSinglePlayerMode)) steerTarget += 1f;
                if (ControlBindings.IsKeyPressed(kb, PlayerIndex, ControlAction.SteerLeft, IsSinglePlayerMode)) steerTarget -= 1f;

                drift = ControlBindings.IsKeyPressed(kb, PlayerIndex, ControlAction.Drift, IsSinglePlayerMode);
                boost = ControlBindings.IsKeyPressed(kb, PlayerIndex, ControlAction.Boost, IsSinglePlayerMode);
                resetPressed = ControlBindings.WasKeyPressedThisFrame(kb, PlayerIndex, ControlAction.Reset, IsSinglePlayerMode);
                camPressed = ControlBindings.WasKeyPressedThisFrame(kb, PlayerIndex, ControlAction.Camera, IsSinglePlayerMode);

                // Dedicated single-button First-Person <-> Third-Person toggle: B key (P1 / Single Player), N / Num . (P2)
                if (PlayerIndex == 1 && !ControlBindings.IsKeyBoundAnywhere(Key.B) && kb.bKey.wasPressedThisFrame)
                {
                    firstPersonTogglePressed = true;
                }
                else if (PlayerIndex == 2 &&
                         ((!ControlBindings.IsKeyBoundAnywhere(Key.N) && kb.nKey.wasPressedThisFrame) ||
                          (!ControlBindings.IsKeyBoundAnywhere(Key.NumpadPeriod) && kb.numpadPeriodKey.wasPressedThisFrame)))
                {
                    firstPersonTogglePressed = true;
                }
            }

            // Assign Gamepad 0 to Player 1, Gamepad 1 to Player 2 when connected
            Gamepad pad = null;
            int padIdx = PlayerIndex - 1;
            if (Gamepad.all.Count > padIdx)
                pad = Gamepad.all[padIdx];
            else if (IsSinglePlayerMode && PlayerIndex == 1)
                pad = Gamepad.current;

            if (pad != null)
            {
                float rt = pad.rightTrigger.ReadValue();
                float lt = pad.leftTrigger.ReadValue();
                if (rt > 0.05f || lt > 0.05f) throttle = Mathf.Clamp(rt - lt, -1f, 1f);

                float stickX = pad.leftStick.x.ReadValue();
                if (Mathf.Abs(stickX) > 0.1f) steerTarget = stickX;

                if (pad.buttonSouth.isPressed || pad.buttonEast.isPressed) drift = true;
                if (pad.buttonWest.isPressed || pad.rightShoulder.isPressed) boost = true;
                if (pad.selectButton.wasPressedThisFrame) resetPressed = true;
                if (pad.buttonNorth.wasPressedThisFrame) camPressed = true;
            }

            // Smooth digital keyboard steering scaled by this player's own sensitivity (1.0 = exact default 10.5 / 14.0)
            float sens = PlayerTuningSettings.GetSteeringSensitivity(PlayerIndex);
            float steerResponsiveness = (Mathf.Abs(steerTarget) > 0.01f)
                ? (10.5f * sens)
                : (14f * Mathf.Clamp(sens, 0.72f, 1.35f));
            _smoothSteer = Mathf.MoveTowards(_smoothSteer, steerTarget, steerResponsiveness * Time.deltaTime);

            _car.ThrottleInput = throttle;
            _car.SteerInput = _smoothSteer;
            _car.DriftInput = drift;
            _car.BoostInput = boost;

            if (resetPressed && _car.ControlsEnabled)
            {
                _car.ResetToTrack();
            }

            if (firstPersonTogglePressed && _camera != null)
            {
                _camera.ToggleFirstPersonView();
            }
            else if (camPressed && _camera != null)
            {
                _camera.CycleCameraMode();
            }
        }
    }
}
