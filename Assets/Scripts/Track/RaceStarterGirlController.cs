using UnityEngine;

namespace RacingGame
{
    /// <summary>
    /// Controls the Race Starter Girl standing directly in front of the cars at the starting grid:
    /// - Counts 1, 2, 3 with progressive raised checkered flag choreography & energetic motion
    /// - On GO!, sweeps the checkered flag down and steps safely behind the sideline barrier
    /// - Waves the checkered flag from the sideline during the race and finish celebration
    /// </summary>
    public class RaceStarterGirlController : MonoBehaviour
    {
        public Vector3 StartGridPosition;
        public Quaternion StartGridRotation;
        public Vector3 SidelinePosition;
        public Quaternion SidelineRotation;

        public Transform FlagPivot;
        public Transform VisualRoot;

        private enum StarterPhase
        {
            IdleAtGrid,
            CountdownStep,
            FlagDropAndStepAside,
            SidelineWaving,
            FinishCelebration
        }

        private StarterPhase _phase = StarterPhase.IdleAtGrid;
        private int _countdownNumber = 0;
        private int _countdownTotal = 5;
        private float _phaseTimer;
        private float _pulseBump;

        public void ResetToStartGrid()
        {
            _phase = StarterPhase.IdleAtGrid;
            _countdownNumber = 0;
            _phaseTimer = 0f;
            _pulseBump = 0f;
            transform.SetPositionAndRotation(StartGridPosition, StartGridRotation);
            if (VisualRoot != null)
            {
                VisualRoot.localPosition = Vector3.zero;
                VisualRoot.localRotation = Quaternion.identity;
            }
        }

        /// <summary>
        /// Called on each countdown beat (stepIndex 1..totalSteps, e.g. 5-4-3-2-1 -> step 1..5).
        /// </summary>
        public void OnCountdownTick(int stepIndex, int totalSteps = 5)
        {
            _phase = StarterPhase.CountdownStep;
            _countdownNumber = Mathf.Clamp(stepIndex, 1, Mathf.Max(1, totalSteps));
            _countdownTotal = Mathf.Max(1, totalSteps);
            _phaseTimer = 0f;
            _pulseBump = 1f;
        }

        public void TriggerRaceGo()
        {
            _phase = StarterPhase.FlagDropAndStepAside;
            _phaseTimer = 0f;
        }

        public void TriggerFinishCelebration()
        {
            _phase = StarterPhase.FinishCelebration;
            _phaseTimer = 0f;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            _phaseTimer += dt;
            if (_pulseBump > 0f) _pulseBump = Mathf.Max(0f, _pulseBump - dt * 3.0f);

            switch (_phase)
            {
                case StarterPhase.IdleAtGrid:
                    transform.SetPositionAndRotation(StartGridPosition, StartGridRotation);
                    AnimateBodyPose(Mathf.Sin(Time.time * 2.5f) * 0.02f, Mathf.Sin(Time.time * 1.8f) * 3f);
                    SetFlagPose(16f + Mathf.Sin(Time.time * 2.4f) * 14f, Mathf.Sin(Time.time * 3.2f) * 12f);
                    break;

                case StarterPhase.CountdownStep:
                    transform.SetPositionAndRotation(StartGridPosition, StartGridRotation);
                    // Progressive 5 -> 4 -> 3 -> 2 -> 1 energy: flag rises higher and pose leans dynamically each beat!
                    float progress = Mathf.Clamp01((_countdownNumber - 1f) / Mathf.Max(1f, _countdownTotal - 1f));
                    float hopY = Mathf.Sin(_pulseBump * Mathf.PI) * 0.10f;
                    float swayYaw = (_countdownNumber == _countdownTotal) ? 0f : (((_countdownNumber & 1) == 1) ? -8f : 8f);
                    AnimateBodyPose(hopY, swayYaw);

                    float basePitch = Mathf.Lerp(-8f, -54f, progress);
                    float pulsePitch = basePitch - _pulseBump * 14f;
                    float waveRoll = Mathf.Sin(Time.time * (4.5f + progress * 6f)) * 10f;
                    SetFlagPose(pulsePitch, waveRoll);
                    break;

                case StarterPhase.FlagDropAndStepAside:
                    // Crisp downward flag sweep on GO!
                    float dropT = Mathf.Clamp01(_phaseTimer / 0.26f);
                    float flagPitch = Mathf.Lerp(-52f, 82f, Mathf.SmoothStep(0f, 1f, dropT));
                    AnimateBodyPose(Mathf.Sin(dropT * Mathf.PI) * 0.08f, 12f * dropT);
                    SetFlagPose(flagPitch, Mathf.Sin(_phaseTimer * 22f) * 12f);

                    // Swiftly step safely behind the right guardrail so launching BMWs clear the line cleanly
                    if (_phaseTimer > 0.14f)
                    {
                        float moveT = Mathf.Clamp01((_phaseTimer - 0.14f) / 0.85f);
                        float smooth = Mathf.SmoothStep(0f, 1f, moveT);
                        transform.position = Vector3.Lerp(StartGridPosition, SidelinePosition, smooth);
                        transform.rotation = Quaternion.Slerp(StartGridRotation, SidelineRotation, smooth);

                        if (moveT >= 1f)
                        {
                            _phase = StarterPhase.SidelineWaving;
                            _phaseTimer = 0f;
                        }
                    }
                    break;

                case StarterPhase.SidelineWaving:
                    transform.SetPositionAndRotation(SidelinePosition, SidelineRotation);
                    AnimateBodyPose(Mathf.Sin(Time.time * 3.5f) * 0.025f, 0f);
                    SetFlagPose(10f + Mathf.Sin(Time.time * 4.8f) * 24f, Mathf.Cos(Time.time * 5.2f) * 20f);
                    break;

                case StarterPhase.FinishCelebration:
                    transform.SetPositionAndRotation(SidelinePosition, SidelineRotation);
                    AnimateBodyPose(Mathf.Abs(Mathf.Sin(Time.time * 6.5f)) * 0.08f, Mathf.Sin(Time.time * 4f) * 8f);
                    SetFlagPose(-10f + Mathf.Sin(Time.time * 9.5f) * 34f, Mathf.Cos(Time.time * 8.5f) * 28f);
                    break;
            }
        }

        private void AnimateBodyPose(float yOffset, float yawDeg)
        {
            if (VisualRoot == null) return;
            VisualRoot.localPosition = new Vector3(0f, yOffset, 0f);
            VisualRoot.localRotation = Quaternion.Euler(0f, yawDeg, 0f);
        }

        private void SetFlagPose(float pitchDeg, float waveRollDeg)
        {
            if (FlagPivot == null) return;
            FlagPivot.localRotation = Quaternion.Euler(pitchDeg, 0f, -16f + waveRollDeg);
        }
    }
}
