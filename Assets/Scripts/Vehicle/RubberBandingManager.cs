using System;
using System.Collections.Generic;
using UnityEngine;

namespace RacingGame
{
    /// <summary>
    /// Smooth, track-progress-based Rubber-Banding (Catch-Up) manager for Single Player and 2-Player Multiplayer.
    /// Calculates true lead/trail gaps along the race spline (CurrentLap + Checkpoint Sector + TrackDistance —
    /// never raw 3D Vector3.Distance) and smoothly dampens AI top-speed & acceleration multipliers so leading AI
    /// naturally ease pace without abrupt braking on straights, plus an optional subtle 5%-8% Player Catch-Up Assist.
    /// </summary>
    public class RubberBandingManager : MonoBehaviour
    {
        [Serializable]
        public struct RacerRubberBandStatus
        {
            public string RacerName;
            public string Role;
            public int Lap;
            public int CheckpointIndex;
            public float TrackProgressMeters;
            public float GapVsReferenceMeters;
            public float TargetSpeedMultiplier;
            public float CurrentSpeedMultiplier;
            public float CurrentAccelMultiplier;
            public string StateLabel;
        }

        private class SmoothChannel
        {
            public float CurrentSpeedMult = 1f;
            public float SpeedVel;
            public float CurrentAccelMult = 1f;
            public float AccelVel;
        }

        [Header("Master Toggle")]
        [Tooltip("Enable or disable the rubber-banding catch-up system at runtime.")]
        public bool enableRubberBanding = true;

        [Header("AI Lead Slowdown (Catch-Up Throttling)")]
        [Tooltip("Track-progress lead gap (meters) at which a leading AI racer begins subtly slowing down.")]
        [Min(5f)]
        public float catchUpStartThreshold = 45f;

        [Tooltip("Track-progress lead gap (meters) at which maximum AI slowdown is applied.")]
        [Min(20f)]
        public float maxGapThreshold = 220f;

        [Tooltip("Maximum AI speed/acceleration reduction (%) when far ahead. Capped at 20% so AI stays competitive.")]
        [Range(0f, 20f)]
        public float maxSpeedReductionPercent = 18f;

        [Tooltip("Smooth interpolation speed for multiplier transitions (lower = ultra-gradual coasting, never abrupt).")]
        [Range(0.2f, 6f)]
        public float smoothTransitionSpeed = 1.25f;

        [Tooltip("Optional gentle catch-up pace bump (%) when an AI racer falls far behind a leading player (0 = lead slowdown only).")]
        [Range(0f, 10f)]
        public float trailingAiMaxBoostPercent = 5f;

        [Header("Optional Subtle Player Catch-Up Assist")]
        [Tooltip("Gives a trailing human player a subtle 5%-8% top-speed & acceleration boost that tapers off smoothly near the pack.")]
        public bool enablePlayerAssist = true;

        [Tooltip("Track-progress gap (meters) behind the nearest AI car ahead where subtle player assist begins.")]
        [Min(10f)]
        public float playerAssistStartGap = 55f;

        [Tooltip("Track-progress gap (meters) behind the nearest AI car ahead where full player assist is reached.")]
        [Min(25f)]
        public float playerAssistMaxGap = 220f;

        [Tooltip("Maximum subtle player top-speed boost (%) when trailing far behind the pack (5%-8% recommended).")]
        [Range(0f, 8f)]
        public float playerAssistSpeedBoostPercent = 6.5f;

        [Tooltip("Maximum subtle player acceleration boost (%) when trailing far behind the pack (5%-8% recommended).")]
        [Range(0f, 8f)]
        public float playerAssistAccelBoostPercent = 7.0f;

        [Header("Debug & Live Inspector Readout")]
        [Tooltip("Draw color-coded Scene View gizmos and live speed-multiplier labels over each racer.")]
        public bool showDebugGizmos = true;

        [SerializeField]
        private List<RacerRubberBandStatus> _liveTelemetry = new List<RacerRubberBandStatus>(4);

        public IReadOnlyList<RacerRubberBandStatus> LiveTelemetry => _liveTelemetry;

        private RaceManager _race;
        private readonly Dictionary<ArcadeCarController, SmoothChannel> _channels =
            new Dictionary<ArcadeCarController, SmoothChannel>();
        private readonly List<ArcadeCarController> _activeHumans = new List<ArcadeCarController>(2);
        private readonly List<ArcadeCarController> _activeAis = new List<ArcadeCarController>(4);

        // Max multiplier change per second so even after a sudden player crash, AI pace eases smoothly without jerking
        private const float MaxMultiplierRatePerSec = 0.24f;

        public void BindRace(RaceManager race)
        {
            _race = race;
            ResetState();
        }

        public void ResetState()
        {
            _channels.Clear();
            _liveTelemetry.Clear();

            if (_race == null || _race.AllCars == null) return;
            for (int i = 0; i < _race.AllCars.Count; i++)
            {
                var car = _race.AllCars[i];
                if (car == null) continue;
                car.RubberBandSpeedMultiplier = 1f;
                car.RubberBandAccelMultiplier = 1f;
                _channels[car] = new SmoothChannel();
            }
        }

        /// <summary>
        /// Evaluates track-progress gaps for every AI and human racer and smoothly interpolates
        /// speed & acceleration multipliers. Called every frame by RaceManager right after UpdateRaceProgress().
        /// </summary>
        public void Tick(float dt)
        {
            if (_race == null || _race.AllCars == null || _race.AllCars.Count == 0 || dt <= 0f)
                return;

            // Keep thresholds logically ordered even if edited live in the Inspector
            float aiStartGap = Mathf.Max(5f, catchUpStartThreshold);
            float aiMaxGap = Mathf.Max(aiStartGap + 10f, maxGapThreshold);
            float plStartGap = Mathf.Max(5f, playerAssistStartGap);
            float plMaxGap = Mathf.Max(plStartGap + 10f, playerAssistMaxGap);
            float smoothTime = 1f / Mathf.Max(0.2f, smoothTransitionSpeed);

            TrackSpline spline = _race.Spline;
            var cars = _race.AllCars;

            _activeHumans.Clear();
            _activeAis.Clear();

            ArcadeCarController leadingHuman = null;
            float leadingHumanProgress = float.NegativeInfinity;

            for (int i = 0; i < cars.Count; i++)
            {
                var car = cars[i];
                if (car == null) continue;

                if (!_channels.ContainsKey(car))
                    _channels[car] = new SmoothChannel();

                if (car.IsPlayer)
                {
                    if (!car.HasFinished)
                    {
                        _activeHumans.Add(car);
                        float prog = GetTrackProgressMeters(car, spline);
                        if (prog > leadingHumanProgress)
                        {
                            leadingHumanProgress = prog;
                            leadingHuman = car;
                        }
                    }
                }
                else
                {
                    if (!car.HasFinished)
                        _activeAis.Add(car);
                }
            }

            bool raceActive = enableRubberBanding && _race.State == RaceState.Racing;
            _liveTelemetry.Clear();

            for (int i = 0; i < cars.Count; i++)
            {
                var car = cars[i];
                if (car == null) continue;

                SmoothChannel ch = _channels[car];
                float carProg = GetTrackProgressMeters(car, spline);

                float targetSpeedMult = 1f;
                float targetAccelMult = 1f;
                float gapMeters = 0f;
                string stateLabel = "Normal";

                if (raceActive && !car.HasFinished)
                {
                    if (!car.IsPlayer)
                    {
                        // --- AI SPEED THROTTLING (LEAD SLOWDOWN) ---
                        if (leadingHuman != null)
                        {
                            // Positive gap = this AI car is ahead of the leading human player along the track
                            gapMeters = carProg - leadingHumanProgress;

                            if (gapMeters > aiStartGap)
                            {
                                float t = SmoothStep01(aiStartGap, aiMaxGap, gapMeters);
                                float reduction = Mathf.Clamp(maxSpeedReductionPercent, 0f, 20f) * 0.01f * t;
                                targetSpeedMult = 1f - reduction;
                                // Slightly lighter acceleration scale matches natural throttle lift without sluggish shifts
                                targetAccelMult = 1f - reduction * 0.85f;
                                stateLabel = $"Lead Slowdown (-{reduction * 100f:F1}%)";
                            }
                            else if (trailingAiMaxBoostPercent > 0.01f && gapMeters < -aiStartGap)
                            {
                                float trailGap = -gapMeters;
                                float t = SmoothStep01(aiStartGap, aiMaxGap, trailGap);
                                float boost = Mathf.Clamp(trailingAiMaxBoostPercent, 0f, 10f) * 0.01f * t;
                                targetSpeedMult = 1f + boost;
                                targetAccelMult = 1f + boost * 0.90f;
                                stateLabel = $"Trailing Pace (+{boost * 100f:F1}%)";
                            }
                        }
                    }
                    else
                    {
                        // --- OPTIONAL SUBTLE PLAYER CATCH-UP ASSIST ---
                        // Find nearest AI car strictly ahead of THIS human player (works independently for P1 & P2!)
                        float nearestAiAheadGap = float.PositiveInfinity;
                        for (int a = 0; a < _activeAis.Count; a++)
                        {
                            float aiProg = GetTrackProgressMeters(_activeAis[a], spline);
                            float aheadBy = aiProg - carProg;
                            if (aheadBy > 0f && aheadBy < nearestAiAheadGap)
                            {
                                nearestAiAheadGap = aheadBy;
                            }
                        }

                        if (nearestAiAheadGap < float.PositiveInfinity)
                        {
                            gapMeters = -nearestAiAheadGap; // Negative = player is trailing behind nearest AI ahead
                            if (enablePlayerAssist && !car.IsWrongWay && nearestAiAheadGap > plStartGap)
                            {
                                float t = SmoothStep01(plStartGap, plMaxGap, nearestAiAheadGap);
                                float speedBonus = Mathf.Clamp(playerAssistSpeedBoostPercent, 0f, 8f) * 0.01f * t;
                                float accelBonus = Mathf.Clamp(playerAssistAccelBoostPercent, 0f, 8f) * 0.01f * t;
                                targetSpeedMult = 1f + speedBonus;
                                targetAccelMult = 1f + accelBonus;
                                stateLabel = $"Player Assist (+{speedBonus * 100f:F1}%)";
                            }
                        }
                    }
                }

                // Smoothly damp multipliers so AI and Player transitions feel completely natural and unscripted
                ch.CurrentSpeedMult = Mathf.SmoothDamp(
                    ch.CurrentSpeedMult,
                    targetSpeedMult,
                    ref ch.SpeedVel,
                    smoothTime,
                    MaxMultiplierRatePerSec,
                    dt);

                ch.CurrentAccelMult = Mathf.SmoothDamp(
                    ch.CurrentAccelMult,
                    targetAccelMult,
                    ref ch.AccelVel,
                    smoothTime,
                    MaxMultiplierRatePerSec,
                    dt);

                car.RubberBandSpeedMultiplier = ch.CurrentSpeedMult;
                car.RubberBandAccelMultiplier = ch.CurrentAccelMult;

                _liveTelemetry.Add(new RacerRubberBandStatus
                {
                    RacerName = car.RacerName,
                    Role = car.IsPlayer ? $"P{car.PlayerIndex}" : "AI",
                    Lap = car.CurrentLap,
                    CheckpointIndex = car.LastCheckpointIndex,
                    TrackProgressMeters = Mathf.Round(carProg * 10f) * 0.1f,
                    GapVsReferenceMeters = Mathf.Round(gapMeters * 10f) * 0.1f,
                    TargetSpeedMultiplier = Mathf.Round(targetSpeedMult * 1000f) * 0.001f,
                    CurrentSpeedMultiplier = Mathf.Round(ch.CurrentSpeedMult * 1000f) * 0.001f,
                    CurrentAccelMultiplier = Mathf.Round(ch.CurrentAccelMult * 1000f) * 0.001f,
                    StateLabel = stateLabel
                });
            }
        }

        /// <summary>
        /// Computes continuous track-progress distance in meters from Lap + sequential checkpoint/sector progress
        /// + arc-length spline distance (never raw 3D Euclidean distance).
        /// </summary>
        public static float GetTrackProgressMeters(ArcadeCarController car, TrackSpline spline)
        {
            if (car == null) return 0f;

            // RaceManager.UpdateRaceProgress keeps TotalProgress continuously updated using:
            // (CurrentLap - 1) * spline.TotalLength + effectiveSplineDistance (guarded by sequential checkpoints).
            if (Mathf.Abs(car.TotalProgress) > 0.001f || spline == null || spline.TotalLength <= 1f)
                return car.TotalProgress;

            // Fallback calculation if queried before the first racing progress tick
            float totalLen = spline.TotalLength;
            float effectiveDist = (car.CurrentLap == 1 && car.LastCheckpointIndex == 0 && car.TrackDistance > totalLen * 0.75f)
                ? (car.TrackDistance - totalLen)
                : car.TrackDistance;
            return (car.CurrentLap - 1) * totalLen + effectiveDist;
        }

        private static float SmoothStep01(float edge0, float edge1, float value)
        {
            float t = Mathf.Clamp01((value - edge0) / Mathf.Max(0.0001f, edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private void OnDrawGizmos()
        {
            if (!showDebugGizmos || _race == null || _race.AllCars == null || _race.AllCars.Count == 0)
                return;

            ArcadeCarController leadingHuman = null;
            float bestHumanProg = float.NegativeInfinity;
            for (int i = 0; i < _race.AllCars.Count; i++)
            {
                var c = _race.AllCars[i];
                if (c != null && c.IsPlayer && !c.HasFinished)
                {
                    float p = GetTrackProgressMeters(c, _race.Spline);
                    if (p > bestHumanProg)
                    {
                        bestHumanProg = p;
                        leadingHuman = c;
                    }
                }
            }

            for (int i = 0; i < _race.AllCars.Count; i++)
            {
                var car = _race.AllCars[i];
                if (car == null) continue;

                float spdMult = car.RubberBandSpeedMultiplier;
                Color markerColor;
                if (spdMult < 0.992f)
                    markerColor = Color.Lerp(Color.yellow, new Color(1f, 0.35f, 0.12f), Mathf.Clamp01((1f - spdMult) / 0.20f));
                else if (spdMult > 1.008f)
                    markerColor = car.IsPlayer ? Color.cyan : new Color(0.55f, 0.85f, 1f);
                else
                    markerColor = new Color(0.25f, 0.95f, 0.45f);

                Vector3 markerPos = car.transform.position + Vector3.up * 3.1f;
                Gizmos.color = markerColor;
                Gizmos.DrawSphere(markerPos, 0.45f);

                // Draw link line from throttled leading AI back toward the trailing human leader
                if (!car.IsPlayer && spdMult < 0.992f && leadingHuman != null)
                {
                    Gizmos.color = new Color(markerColor.r, markerColor.g, markerColor.b, 0.55f);
                    Gizmos.DrawLine(markerPos, leadingHuman.transform.position + Vector3.up * 2.5f);
                }

#if UNITY_EDITOR
                float deltaPct = (spdMult - 1f) * 100f;
                string sign = deltaPct >= 0f ? "+" : "";
                string role = car.IsPlayer ? $"P{car.PlayerIndex}" : "AI";
                float gap = leadingHuman != null ? (GetTrackProgressMeters(car, _race.Spline) - bestHumanProg) : 0f;
                string label = $"{role} {car.RacerName}\nSpd: {spdMult:F3}x ({sign}{deltaPct:F1}%) | Gap: {gap:+0.0;-0.0;0.0}m";
                UnityEditor.Handles.Label(markerPos + Vector3.up * 0.75f, label);
#endif
            }
        }
    }
}
