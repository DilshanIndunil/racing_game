using UnityEngine;

namespace RacingGame
{
    /// <summary>
    /// Lightweight 3D spatialized engine audio with real Doppler shift for AI rival BMWs.
    /// Shares one procedural harmonic AudioClip across all rivals so passing cars roar naturally past the player!
    /// </summary>
    [RequireComponent(typeof(ArcadeCarController))]
    public class AIEngineAudio : MonoBehaviour
    {
        private static AudioClip _sharedAiEngineClip;

        private ArcadeCarController _car;
        private AudioSource _source;

        private void Awake()
        {
            _car = GetComponent<ArcadeCarController>();
            if (_sharedAiEngineClip == null)
                _sharedAiEngineClip = BuildSharedAiEngineClip();

            _source = gameObject.AddComponent<AudioSource>();
            _source.clip = _sharedAiEngineClip;
            _source.loop = true;
            _source.playOnAwake = false;
            _source.spatialBlend = 1.0f;
            _source.dopplerLevel = 1.15f;
            _source.rolloffMode = AudioRolloffMode.Logarithmic;
            _source.minDistance = 4.0f;
            _source.maxDistance = 54f;
            _source.volume = 0f;
            _source.Play();
        }

        private void Update()
        {
            if (_car == null || _source == null) return;

            bool active = Time.timeScale > 0.01f && _car.ControlsEnabled;
            float dt = Time.unscaledDeltaTime;

            if (!active)
            {
                _source.volume = Mathf.Lerp(_source.volume, 0f, dt * 8f);
                return;
            }

            float pitchOffset = _car.Spec != null ? _car.Spec.EnginePitchOffset : 1.0f;
            float shiftDip = _car.IsShifting ? 0.89f : 1.0f;
            float targetPitch = Mathf.Lerp(0.75f, 2.30f, _car.NormalizedRPM) * pitchOffset * shiftDip;
            // Balanced per-car volume so a full 9-AI GT pack sounds muscular without audio mixer clipping!
            float targetVol = Mathf.Lerp(0.05f, 0.145f, Mathf.Max(_car.NormalizedRPM * 0.75f, _car.NormalizedSpeed));

            _source.pitch = Mathf.Lerp(_source.pitch, targetPitch, dt * 10f);
            _source.volume = Mathf.Lerp(_source.volume, targetVol, dt * 7f);
        }

        private static AudioClip BuildSharedAiEngineClip()
        {
            const int sr = 22050;
            const float f0 = 68f;
            float[] data = new float[sr];
            for (int i = 0; i < sr; i++)
            {
                float t = (float)i / sr;
                float p = t * f0 * Mathf.PI * 2f;
                // Muscular GT exhaust harmonic stack (1st, 1.5th firing growl, 2nd, 3rd, 4.5th)
                float s = Mathf.Sin(p) * 0.40f
                        + Mathf.Sin(p * 1.5f) * 0.22f
                        + Mathf.Sin(p * 2.0f) * 0.26f
                        + Mathf.Sin(p * 3.0f) * 0.18f
                        + Mathf.Sin(p * 4.5f) * 0.08f;
                data[i] = Mathf.Clamp((float)System.Math.Tanh(s * 1.35f) * 0.78f, -1f, 1f);
            }
            var clip = AudioClip.Create("SharedAIEngineLoop", sr, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
