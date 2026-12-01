using System.Collections.Generic;
using UnityEngine;

namespace RacingGame
{
    public struct TrackSample
    {
        public Vector3 Position;
        public Vector3 Forward;
        public Vector3 Right;
        public Vector3 Up;
        public float Distance;
        public float NormalizedT;
        public float Curvature; // Signed yaw change rate (rad/m)
    }

    /// <summary>
    /// Closed Catmull-Rom spline representing the racing circuit with uniform arc-length LUT.
    /// </summary>
    public class TrackSpline : MonoBehaviour
    {
        [Header("Circuit Control Points")]
        public Vector3[] ControlPoints = new Vector3[]
        {
            new Vector3(0f,   0.3f,  40f),
            new Vector3(0f,   0.3f, 290f),
            new Vector3(85f,  3.5f, 445f),
            new Vector3(260f, 8.2f, 495f),
            new Vector3(445f, 5.8f, 410f),
            new Vector3(520f, 2.4f, 240f),
            new Vector3(390f, 1.0f,  95f),
            new Vector3(470f, 1.8f, -65f),
            new Vector3(520f, 4.2f, -250f),
            new Vector3(365f, 2.8f, -390f),
            new Vector3(165f, 1.2f, -360f),
            new Vector3(25f,  0.4f, -245f),
            new Vector3(0f,   0.3f, -100f),
        };

        [Header("Track Dimensions")]
        public float RoadWidth = 18f;
        public float CurbWidth = 1.6f;
        public float ShoulderWidth = 2.4f;
        public int SampleCount = 800;

        public TrackSample[] Samples { get; private set; }
        public float TotalLength { get; private set; }
        public float MinElevation { get; private set; }
        public float MaxElevation { get; private set; }

        public void ApplyPreset(TrackPreset preset)
        {
            if (preset == null || preset.ControlPoints == null || preset.ControlPoints.Length < 4)
                return;

            ControlPoints = (Vector3[])preset.ControlPoints.Clone();
            BuildSamples();
        }

        private void Awake()
        {
            if (Samples == null || Samples.Length == 0)
            {
                BuildSamples();
            }
        }

        public void BuildSamples()
        {
            int rawSteps = SampleCount * 4;
            var rawPoints = new List<Vector3>(rawSteps + 1);
            var rawLengths = new List<float>(rawSteps + 1);

            float accum = 0f;
            Vector3 prev = EvaluateRaw(0f);
            rawPoints.Add(prev);
            rawLengths.Add(0f);

            for (int i = 1; i <= rawSteps; i++)
            {
                float t = (float)i / rawSteps;
                Vector3 p = EvaluateRaw(t);
                accum += Vector3.Distance(prev, p);
                rawPoints.Add(p);
                rawLengths.Add(accum);
                prev = p;
            }

            TotalLength = accum;
            Samples = new TrackSample[SampleCount];
            MinElevation = float.MaxValue;
            MaxElevation = float.MinValue;

            int cursor = 0;
            for (int i = 0; i < SampleCount; i++)
            {
                float targetDist = ((float)i / SampleCount) * TotalLength;
                while (cursor < rawSteps - 1 && rawLengths[cursor + 1] < targetDist)
                {
                    cursor++;
                }

                float segLen = Mathf.Max(0.0001f, rawLengths[cursor + 1] - rawLengths[cursor]);
                float frac = Mathf.Clamp01((targetDist - rawLengths[cursor]) / segLen);
                Vector3 pos = Vector3.Lerp(rawPoints[cursor], rawPoints[cursor + 1], frac);
                if (pos.y < MinElevation) MinElevation = pos.y;
                if (pos.y > MaxElevation) MaxElevation = pos.y;

                Samples[i] = new TrackSample
                {
                    Position = pos,
                    Distance = targetDist,
                    NormalizedT = (float)i / SampleCount
                };
            }
            if (MinElevation > MaxElevation) { MinElevation = 0f; MaxElevation = 0f; }

            // Compute tangent frames and curvature
            float stepDist = TotalLength / SampleCount;
            for (int i = 0; i < SampleCount; i++)
            {
                int prevIdx = (i - 1 + SampleCount) % SampleCount;
                int nextIdx = (i + 1) % SampleCount;

                Vector3 fwd = (Samples[nextIdx].Position - Samples[prevIdx].Position).normalized;
                Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
                Vector3 up = Vector3.Cross(fwd, right).normalized;

                Samples[i].Forward = fwd;
                Samples[i].Right = right;
                Samples[i].Up = up;
            }

            for (int i = 0; i < SampleCount; i++)
            {
                int prevIdx = (i - 2 + SampleCount) % SampleCount;
                int nextIdx = (i + 2) % SampleCount;
                Vector3 f1 = Samples[prevIdx].Forward; f1.y = 0f; f1.Normalize();
                Vector3 f2 = Samples[nextIdx].Forward; f2.y = 0f; f2.Normalize();
                float signedAngle = Vector3.SignedAngle(f1, f2, Vector3.up) * Mathf.Deg2Rad;
                Samples[i].Curvature = signedAngle / (4f * stepDist);
            }

            // Apply smooth realistic corner banking (superelevation up to 5.0 deg inward) on sweeping bends,
            // keeping the Start/Finish straight perfectly level for the race grid!
            for (int i = 0; i < SampleCount; i++)
            {
                float tNorm = Samples[i].NormalizedT;
                float gridFlatFade = Mathf.Clamp01(Mathf.Min(tNorm, 1f - tNorm) / 0.045f);
                if (gridFlatFade <= 0.001f) continue;

                float avgCurv = 0f;
                const int smoothHalf = 9;
                for (int k = -smoothHalf; k <= smoothHalf; k++)
                {
                    avgCurv += Samples[(i + k + SampleCount) % SampleCount].Curvature;
                }
                avgCurv /= (smoothHalf * 2 + 1);

                // Positive curvature = turning RIGHT -> right edge tilts down (-bankDeg around +Forward)
                float bankDeg = Mathf.Clamp(avgCurv * 260f, -5.0f, 5.0f) * gridFlatFade;
                if (Mathf.Abs(bankDeg) < 0.05f) continue;

                Quaternion bankRot = Quaternion.AngleAxis(-bankDeg, Samples[i].Forward);
                Vector3 bankedRight = (bankRot * Samples[i].Right).normalized;
                Vector3 bankedUp = Vector3.Cross(Samples[i].Forward, bankedRight).normalized;
                Samples[i].Right = bankedRight;
                Samples[i].Up = bankedUp;
            }
        }

        private Vector3 EvaluateRaw(float t)
        {
            int n = ControlPoints.Length;
            float scaled = Mathf.Repeat(t, 1f) * n;
            int idx = Mathf.FloorToInt(scaled) % n;
            float u = scaled - Mathf.Floor(scaled);

            Vector3 p0 = ControlPoints[(idx - 1 + n) % n];
            Vector3 p1 = ControlPoints[idx];
            Vector3 p2 = ControlPoints[(idx + 1) % n];
            Vector3 p3 = ControlPoints[(idx + 2) % n];

            // Centripetal-ish smooth Catmull-Rom
            float u2 = u * u;
            float u3 = u2 * u;

            return 0.5f * (
                (2f * p1) +
                (-p0 + p2) * u +
                (2f * p0 - 5f * p1 + 4f * p2 - p3) * u2 +
                (-p0 + 3f * p1 - 3f * p2 + p3) * u3
            );
        }

        public TrackSample GetSampleAtDistance(float distance)
        {
            if (Samples == null || Samples.Length == 0) BuildSamples();

            float wrapped = Mathf.Repeat(distance, TotalLength);
            float fIdx = (wrapped / TotalLength) * SampleCount;
            int i0 = Mathf.FloorToInt(fIdx) % SampleCount;
            int i1 = (i0 + 1) % SampleCount;
            float frac = fIdx - Mathf.Floor(fIdx);

            TrackSample a = Samples[i0];
            TrackSample b = Samples[i1];

            Vector3 pos = Vector3.Lerp(a.Position, b.Position, frac);
            Vector3 fwd = Vector3.Slerp(a.Forward, b.Forward, frac).normalized;
            Vector3 up = Vector3.Slerp(a.Up, b.Up, frac).normalized;
            Vector3 right = Vector3.Cross(up, fwd).normalized;
            up = Vector3.Cross(fwd, right).normalized;

            return new TrackSample
            {
                Position = pos,
                Forward = fwd,
                Right = right,
                Up = up,
                Distance = wrapped,
                NormalizedT = wrapped / TotalLength,
                Curvature = Mathf.Lerp(a.Curvature, b.Curvature, frac)
            };
        }

        public TrackSample GetSampleAtNormalizedT(float t)
        {
            if (Samples == null || Samples.Length == 0) BuildSamples();
            return GetSampleAtDistance(Mathf.Repeat(t, 1f) * TotalLength);
        }

        /// <summary>
        /// Finds the closest track sample to a world position.
        /// Optionally searches near a hint index for speed, falling back to full scan if far.
        /// </summary>
        public int FindClosestSampleIndex(Vector3 worldPos, int hintIndex = -1)
        {
            if (Samples == null || Samples.Length == 0) BuildSamples();

            int bestIdx = 0;
            float bestSqr = float.MaxValue;

            if (hintIndex >= 0 && hintIndex < SampleCount)
            {
                int window = 36;
                for (int offset = -window; offset <= window; offset++)
                {
                    int idx = (hintIndex + offset + SampleCount) % SampleCount;
                    float sqr = (Samples[idx].Position - worldPos).sqrMagnitude;
                    if (sqr < bestSqr)
                    {
                        bestSqr = sqr;
                        bestIdx = idx;
                    }
                }
                if (bestSqr < 2025f) // Within 45m
                    return bestIdx;
            }

            // Full scan fallback
            for (int i = 0; i < SampleCount; i++)
            {
                float sqr = (Samples[i].Position - worldPos).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }

        /// <summary>
        /// Projects a world position onto the spline and returns distance along the loop [0, TotalLength).
        /// </summary>
        public float GetClosestDistance(Vector3 worldPos, ref int hintIndex)
        {
            hintIndex = FindClosestSampleIndex(worldPos, hintIndex);
            TrackSample s = Samples[hintIndex];
            float along = Vector3.Dot(worldPos - s.Position, s.Forward);
            return Mathf.Repeat(s.Distance + along, TotalLength);
        }

        /// <summary>
        /// Returns the signed lateral offset from the centerline (+right, -left).
        /// </summary>
        public float GetLateralOffset(Vector3 worldPos, int sampleIdx)
        {
            TrackSample s = Samples[sampleIdx];
            return Vector3.Dot(worldPos - s.Position, s.Right);
        }

        /// <summary>
        /// Computes the maximum absolute curvature ahead within a look-ahead window.
        /// </summary>
        public float GetMaxCurvatureAhead(float currentDistance, float lookAheadStart, float lookAheadEnd)
        {
            float maxCurv = 0f;
            int steps = 8;
            for (int i = 0; i <= steps; i++)
            {
                float d = currentDistance + Mathf.Lerp(lookAheadStart, lookAheadEnd, (float)i / steps);
                float c = Mathf.Abs(GetSampleAtDistance(d).Curvature);
                if (c > maxCurv) maxCurv = c;
            }
            return maxCurv;
        }
    }
}
