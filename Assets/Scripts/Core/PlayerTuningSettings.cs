using System;
using UnityEngine;

namespace RacingGame
{
    /// <summary>
    /// Stores independent driving tuning (Steering Sensitivity & Acceleration Sensitivity)
    /// for Player 1 (Single Player & Multiplayer Monitor 1) and Player 2 (Multiplayer Monitor 2).
    /// Persisted automatically in PlayerPrefs. Default 1.0 (100%) preserves exact factory BMW feel.
    /// </summary>
    public static class PlayerTuningSettings
    {
        public const float DefaultSteering = 1.0f;
        public const float MinSteering = 0.35f;
        public const float MaxSteering = 2.0f;

        public const float DefaultAcceleration = 1.0f;
        public const float MinAcceleration = 0.50f;
        public const float MaxAcceleration = 1.50f;

        private const string LegacyP1SteerKey = "TurboApex_SteeringSensitivity";
        private const string P1SteerKey = "TurboApex_P1_SteeringSensitivity";
        private const string P2SteerKey = "TurboApex_P2_SteeringSensitivity";
        private const string P1AccelKey = "TurboApex_P1_AccelerationSensitivity";
        private const string P2AccelKey = "TurboApex_P2_AccelerationSensitivity";

        private static bool _loaded;
        private static float _p1Steer = DefaultSteering;
        private static float _p2Steer = DefaultSteering;
        private static float _p1Accel = DefaultAcceleration;
        private static float _p2Accel = DefaultAcceleration;

        public static event Action OnTuningChanged;

        public static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;

            float legacySteer = PlayerPrefs.GetFloat(LegacyP1SteerKey, DefaultSteering);
            _p1Steer = Mathf.Clamp(PlayerPrefs.GetFloat(P1SteerKey, legacySteer), MinSteering, MaxSteering);
            _p2Steer = Mathf.Clamp(PlayerPrefs.GetFloat(P2SteerKey, DefaultSteering), MinSteering, MaxSteering);
            _p1Accel = Mathf.Clamp(PlayerPrefs.GetFloat(P1AccelKey, DefaultAcceleration), MinAcceleration, MaxAcceleration);
            _p2Accel = Mathf.Clamp(PlayerPrefs.GetFloat(P2AccelKey, DefaultAcceleration), MinAcceleration, MaxAcceleration);
        }

        public static float GetSteeringSensitivity(int playerIndex)
        {
            EnsureLoaded();
            if (playerIndex == 2) return _p2Steer;
            if (playerIndex == 1) return _p1Steer;
            return DefaultSteering;
        }

        public static float GetAccelerationSensitivity(int playerIndex)
        {
            EnsureLoaded();
            if (playerIndex == 2) return _p2Accel;
            if (playerIndex == 1) return _p1Accel;
            return DefaultAcceleration;
        }

        public static void SetSteeringSensitivity(int playerIndex, float value)
        {
            EnsureLoaded();
            float clamped = Mathf.Clamp(value, MinSteering, MaxSteering);
            if (playerIndex == 2)
            {
                _p2Steer = clamped;
                PlayerPrefs.SetFloat(P2SteerKey, clamped);
            }
            else
            {
                _p1Steer = clamped;
                PlayerPrefs.SetFloat(P1SteerKey, clamped);
                PlayerPrefs.SetFloat(LegacyP1SteerKey, clamped);
                PlayerCarInput.SteeringSensitivity = clamped;
            }
            PlayerPrefs.Save();
            OnTuningChanged?.Invoke();
        }

        public static void SetAccelerationSensitivity(int playerIndex, float value)
        {
            EnsureLoaded();
            float clamped = Mathf.Clamp(value, MinAcceleration, MaxAcceleration);
            if (playerIndex == 2)
            {
                _p2Accel = clamped;
                PlayerPrefs.SetFloat(P2AccelKey, clamped);
            }
            else
            {
                _p1Accel = clamped;
                PlayerPrefs.SetFloat(P1AccelKey, clamped);
            }
            PlayerPrefs.Save();
            OnTuningChanged?.Invoke();
        }

        public static void ResetPlayerDefaults(int playerIndex)
        {
            EnsureLoaded();
            if (playerIndex == 2)
            {
                _p2Steer = DefaultSteering;
                _p2Accel = DefaultAcceleration;
                PlayerPrefs.SetFloat(P2SteerKey, _p2Steer);
                PlayerPrefs.SetFloat(P2AccelKey, _p2Accel);
            }
            else
            {
                _p1Steer = DefaultSteering;
                _p1Accel = DefaultAcceleration;
                PlayerPrefs.SetFloat(P1SteerKey, _p1Steer);
                PlayerPrefs.SetFloat(LegacyP1SteerKey, _p1Steer);
                PlayerPrefs.SetFloat(P1AccelKey, _p1Accel);
                PlayerCarInput.SteeringSensitivity = _p1Steer;
            }
            PlayerPrefs.Save();
            OnTuningChanged?.Invoke();
        }
    }
}
