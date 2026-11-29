using UnityEngine;

namespace RacingGame
{
    /// <summary>
    /// Procedural PCM audio synthesizer for engine RPM, tire drift screech, nitro boost whoosh,
    /// countdown tones, lap fanfare, and collision impacts. Requires zero external audio assets.
    /// </summary>
    public class ProceduralCarAudio : MonoBehaviour
    {
        private ArcadeCarController _car;

        private AudioSource _engineSource;
        private AudioSource _screechSource;
        private AudioSource _boostSource;
        private AudioSource _sfxSource;

        private AudioClip _beepLowClip;
        private AudioClip _beepGoClip;
        private AudioClip _lapChimeClip;
        private AudioClip _finishClip;
        private AudioClip _impactClip;
        private AudioClip _boostPadClip;
        private AudioClip _backfireClip;

        private bool _initialized;
        private float _stereoPan;
        private float _volumeScale = 1f;

        public void SetMix(float stereoPan, float volumeScale)
        {
            _stereoPan = Mathf.Clamp(stereoPan, -1f, 1f);
            _volumeScale = Mathf.Clamp01(volumeScale);
            if (_engineSource != null) _engineSource.panStereo = _stereoPan;
            if (_screechSource != null) _screechSource.panStereo = _stereoPan;
            if (_boostSource != null) _boostSource.panStereo = _stereoPan;
            if (_sfxSource != null) _sfxSource.panStereo = _stereoPan;
        }

        public void SetAudioActive(bool active)
        {
            if (_engineSource != null) _engineSource.mute = !active;
            if (_screechSource != null) _screechSource.mute = !active;
            if (_boostSource != null) _boostSource.mute = !active;
            if (_sfxSource != null) _sfxSource.mute = !active;
        }

        public void Initialize(ArcadeCarController playerCar)
        {
            if (!_initialized)
            {
                _initialized = true;

                // Ensure there is an AudioListener in the scene
                if (FindAnyObjectByType<AudioListener>() == null)
                {
                    gameObject.AddComponent<AudioListener>();
                }

                _engineSource = CreateLoopSource("EngineAudio", CreateEngineClip(), 0.22f);
                _screechSource = CreateLoopSource("ScreechAudio", CreateScreechClip(), 0f);
                _boostSource = CreateLoopSource("BoostAudio", CreateBoostClip(), 0f);

                _sfxSource = gameObject.AddComponent<AudioSource>();
                _sfxSource.playOnAwake = false;
                _sfxSource.spatialBlend = 0f;
                SetMix(_stereoPan, _volumeScale);

                _beepLowClip = CreateToneClip(520f, 0.16f, 0.35f);
                _beepGoClip = CreateToneClip(880f, 0.36f, 0.42f);
                _lapChimeClip = CreateChordClip(new[] { 587.33f, 880f, 1174.66f }, 0.38f, 0.28f);
                _finishClip = CreateChordClip(new[] { 523.25f, 659.25f, 783.99f, 1046.5f }, 0.85f, 0.32f);
                _impactClip = CreateImpactClip();
                _boostPadClip = CreateSweepClip(260f, 920f, 0.28f, 0.32f);
                _backfireClip = CreateBackfireClip();
            }

            SetTargetCar(playerCar);
        }

        public void SetTargetCar(ArcadeCarController newCar)
        {
            if (_car != null)
            {
                _car.OnCollisionImpact -= PlayImpact;
                _car.OnBoostPadTriggered -= PlayBoostPad;
                _car.OnExhaustBackfire -= PlayBackfire;
            }

            _car = newCar;

            if (_car != null)
            {
                _car.OnCollisionImpact += PlayImpact;
                _car.OnBoostPadTriggered += PlayBoostPad;
                _car.OnExhaustBackfire += PlayBackfire;
            }
        }

        private void OnDestroy()
        {
            if (_car != null)
            {
                _car.OnCollisionImpact -= PlayImpact;
                _car.OnBoostPadTriggered -= PlayBoostPad;
                _car.OnExhaustBackfire -= PlayBackfire;
            }
        }

        private AudioSource CreateLoopSource(string objName, AudioClip clip, float initialVol)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(transform, false);
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.loop = true;
            src.playOnAwake = false;
            src.spatialBlend = 0f;
            src.volume = initialVol;
            src.Play();
            return src;
        }

        private void Update()
        {
            if (_car == null) return;

            float dt = Time.unscaledDeltaTime;
            bool paused = Time.timeScale < 0.01f;

            // Engine pitch & volume follow real gear RPM, unique car exhaust pitch, and shift cut
            if (_engineSource != null)
            {
                float pitchScale = (_car.Spec != null) ? _car.Spec.EnginePitchOffset : 1f;
                float shiftDip = _car.IsShifting ? 0.88f : 1f;
                float targetPitch = (Mathf.Lerp(0.72f, 2.25f, _car.NormalizedRPM) + (_car.IsBoosting ? 0.24f : 0f)) * pitchScale * shiftDip;
                float targetVol = paused ? 0f : Mathf.Lerp(0.14f, 0.31f, Mathf.Max(_car.NormalizedRPM * 0.7f, _car.NormalizedSpeed)) * _volumeScale;
                _engineSource.pitch = Mathf.Lerp(_engineSource.pitch, targetPitch, dt * 12f);
                _engineSource.volume = Mathf.Lerp(_engineSource.volume, targetVol, dt * 8f);
            }

            // Tire screech fades in during drift
            if (_screechSource != null)
            {
                float targetVol = (!paused && _car.IsDrifting && _car.IsGrounded) ? 0.20f : 0f;
                _screechSource.volume = Mathf.Lerp(_screechSource.volume, targetVol, dt * 12f);
                _screechSource.pitch = Mathf.Lerp(0.95f, 1.25f, _car.NormalizedSpeed);
            }

            // Nitro boost whoosh
            if (_boostSource != null)
            {
                float targetVol = (!paused && _car.IsBoosting) ? 0.28f : 0f;
                _boostSource.volume = Mathf.Lerp(_boostSource.volume, targetVol, dt * 10f);
                _boostSource.pitch = Mathf.Lerp(0.9f, 1.35f, _car.NormalizedSpeed);
            }
        }

        public void PlayCountdownBeep(bool isGo)
        {
            if (_sfxSource == null) return;
            _sfxSource.PlayOneShot(isGo ? _beepGoClip : _beepLowClip, 0.7f);
        }

        public void PlayLapComplete()
        {
            if (_sfxSource == null) return;
            _sfxSource.PlayOneShot(_lapChimeClip, 0.75f);
        }

        public void PlayRaceFinish()
        {
            if (_sfxSource == null) return;
            _sfxSource.PlayOneShot(_finishClip, 0.8f);
        }

        private void PlayImpact(float intensity)
        {
            if (_sfxSource == null) return;
            _sfxSource.PlayOneShot(_impactClip, Mathf.Lerp(0.25f, 0.85f, intensity));
        }

        private void PlayBoostPad()
        {
            if (_sfxSource == null) return;
            _sfxSource.PlayOneShot(_boostPadClip, 0.65f);
        }

        private void PlayBackfire()
        {
            if (_sfxSource == null || _backfireClip == null) return;
            _sfxSource.PlayOneShot(_backfireClip, 0.42f);
        }

        // --- Procedural PCM Waveform Generators ---

        private static AudioClip CreateEngineClip()
        {
            const int sampleRate = 22050;
            const float freq = 62f;
            int samples = sampleRate; // 1 second seamless loop (62 cycles)
            float[] data = new float[samples];

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sampleRate;
                float phase = t * freq * Mathf.PI * 2f;
                // Warm V6-like harmonic blend
                float s = Mathf.Sin(phase) * 0.45f
                        + Mathf.Sin(phase * 2f) * 0.28f
                        + Mathf.Sin(phase * 3f) * 0.16f
                        + Mathf.Sin(phase * 4f) * 0.08f
                        + Mathf.Sin(phase * 6f) * 0.04f;
                data[i] = Mathf.Clamp(s * 0.85f, -1f, 1f);
            }

            var clip = AudioClip.Create("EngineLoop", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateScreechClip()
        {
            const int sampleRate = 22050;
            int samples = sampleRate;
            float[] data = new float[samples];
            var rng = new System.Random(13);

            float prev = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sampleRate;
                float noise = ((float)rng.NextDouble() * 2f - 1f);
                // Band-limited squeal modulation
                float squeal = Mathf.Sin(t * 1420f * Mathf.PI * 2f) * 0.35f + Mathf.Sin(t * 1790f * Mathf.PI * 2f) * 0.25f;
                float mixed = (noise * 0.35f + squeal * 0.65f);
                prev = prev * 0.55f + mixed * 0.45f;
                data[i] = Mathf.Clamp(prev * 0.65f, -1f, 1f);
            }

            var clip = AudioClip.Create("TireScreech", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateBoostClip()
        {
            const int sampleRate = 22050;
            int samples = sampleRate;
            float[] data = new float[samples];
            var rng = new System.Random(29);

            float lp = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sampleRate;
                float white = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.82f + white * 0.18f;
                float turbine = Mathf.Sin(t * 320f * Mathf.PI * 2f) * 0.22f;
                data[i] = Mathf.Clamp((lp * 1.4f + turbine) * 0.7f, -1f, 1f);
            }

            var clip = AudioClip.Create("NitroBoost", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateToneClip(float freq, float duration, float amp)
        {
            const int sampleRate = 22050;
            int samples = Mathf.CeilToInt(sampleRate * duration);
            float[] data = new float[samples];

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Clamp01(t / 0.01f) * Mathf.Clamp01((duration - t) / 0.05f);
                float wave = Mathf.Sin(t * freq * Mathf.PI * 2f) * 0.75f
                           + Mathf.Sin(t * freq * 2f * Mathf.PI * 2f) * 0.25f;
                data[i] = wave * env * amp;
            }

            var clip = AudioClip.Create("Tone", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateChordClip(float[] freqs, float duration, float amp)
        {
            const int sampleRate = 22050;
            int samples = Mathf.CeilToInt(sampleRate * duration);
            float[] data = new float[samples];

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Clamp01(t / 0.015f) * Mathf.Pow(Mathf.Clamp01(1f - t / duration), 1.4f);
                float sum = 0f;
                for (int f = 0; f < freqs.Length; f++)
                {
                    sum += Mathf.Sin(t * freqs[f] * Mathf.PI * 2f);
                }
                data[i] = (sum / freqs.Length) * env * amp;
            }

            var clip = AudioClip.Create("Chord", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateSweepClip(float fStart, float fEnd, float duration, float amp)
        {
            const int sampleRate = 22050;
            int samples = Mathf.CeilToInt(sampleRate * duration);
            float[] data = new float[samples];

            float phase = 0f;
            for (int i = 0; i < samples; i++)
            {
                float frac = (float)i / samples;
                float freq = Mathf.Lerp(fStart, fEnd, frac);
                phase += (freq / sampleRate) * Mathf.PI * 2f;
                float env = Mathf.Sin(frac * Mathf.PI);
                data[i] = Mathf.Sin(phase) * env * amp;
            }

            var clip = AudioClip.Create("Sweep", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateImpactClip()
        {
            const int sampleRate = 22050;
            float duration = 0.22f;
            int samples = Mathf.CeilToInt(sampleRate * duration);
            float[] data = new float[samples];
            var rng = new System.Random(99);

            float lp = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Exp(-t * 22f);
                float thud = Mathf.Sin(t * Mathf.Lerp(140f, 45f, t / duration) * Mathf.PI * 2f);
                float crunch = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.7f + crunch * 0.3f;
                data[i] = Mathf.Clamp((thud * 0.65f + lp * 0.55f) * env, -1f, 1f);
            }

            var clip = AudioClip.Create("Impact", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateBackfireClip()
        {
            const int sampleRate = 22050;
            float duration = 0.14f;
            int samples = Mathf.CeilToInt(sampleRate * duration);
            float[] data = new float[samples];
            var rng = new System.Random(314);

            float lp = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sampleRate;
                // Sharp dual exhaust crackle-pop envelope
                float pop1 = Mathf.Exp(-t * 48f);
                float pop2 = t > 0.045f ? Mathf.Exp(-(t - 0.045f) * 55f) * 0.65f : 0f;
                float env = pop1 + pop2;
                float noise = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.55f + noise * 0.45f;
                float bass = Mathf.Sin(t * 115f * Mathf.PI * 2f) * 0.5f;
                data[i] = Mathf.Clamp((lp * 0.85f + bass) * env, -1f, 1f);
            }

            var clip = AudioClip.Create("ExhaustBackfire", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
