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
        private AudioSource _engineHighSource;
        private AudioSource _windSource;
        private AudioSource _rumbleSource;
        private AudioSource _screechSource;
        private AudioSource _boostSource;
        private AudioSource _sfxSource;

        private AudioLowPassFilter _engineLowPass;
        private AudioLowPassFilter _engineHighLowPass;
        private AudioLowPassFilter _windLowPass;

        private AudioClip _beepLowClip;
        private AudioClip _beepGoClip;
        private AudioClip _lapChimeClip;
        private AudioClip _finishClip;
        private AudioClip _impactClip;
        private AudioClip _boostPadClip;
        private AudioClip _backfireClip;
        private AudioClip _shiftClunkClip;

        private bool _initialized;
        private float _stereoPan;
        private float _volumeScale = 1f;
        private int _lastGear = 1;
        private float _cabinCutoff = 22000f;

        public void SetMix(float stereoPan, float volumeScale)
        {
            _stereoPan = Mathf.Clamp(stereoPan, -1f, 1f);
            _volumeScale = Mathf.Clamp01(volumeScale);
            if (_engineSource != null) _engineSource.panStereo = _stereoPan;
            if (_engineHighSource != null) _engineHighSource.panStereo = _stereoPan;
            if (_windSource != null) _windSource.panStereo = _stereoPan;
            if (_rumbleSource != null) _rumbleSource.panStereo = _stereoPan;
            if (_screechSource != null) _screechSource.panStereo = _stereoPan;
            if (_boostSource != null) _boostSource.panStereo = _stereoPan;
            if (_sfxSource != null) _sfxSource.panStereo = _stereoPan;
        }

        public void SetAudioActive(bool active)
        {
            if (_engineSource != null) _engineSource.mute = !active;
            if (_engineHighSource != null) _engineHighSource.mute = !active;
            if (_windSource != null) _windSource.mute = !active;
            if (_rumbleSource != null) _rumbleSource.mute = !active;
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

                _engineSource = CreateLoopSource("EngineLowAudio", CreateEngineClip(), 0.20f, out _engineLowPass);
                _engineHighSource = CreateLoopSource("EngineHighAudio", CreateEngineHighClip(), 0f, out _engineHighLowPass);
                _windSource = CreateLoopSource("WindRushAudio", CreateWindClip(), 0f, out _windLowPass);
                _rumbleSource = CreateLoopSource("CurbRumbleAudio", CreateRumbleClip(), 0f, out _);
                _screechSource = CreateLoopSource("ScreechAudio", CreateScreechClip(), 0f, out _);
                _boostSource = CreateLoopSource("BoostAudio", CreateBoostClip(), 0f, out _);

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
                _shiftClunkClip = CreateShiftClunkClip();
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

        private AudioSource CreateLoopSource(string objName, AudioClip clip, float initialVol, out AudioLowPassFilter lpf)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(transform, false);
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.loop = true;
            src.playOnAwake = false;
            src.spatialBlend = 0f;
            src.volume = initialVol;
            lpf = go.AddComponent<AudioLowPassFilter>();
            lpf.cutoffFrequency = 22000f;
            lpf.lowpassResonanceQ = 1.0f;
            src.Play();
            return src;
        }

        private void Update()
        {
            if (_car == null) return;

            float dt = Time.unscaledDeltaTime;
            bool paused = Time.timeScale < 0.01f;
            float rpm = _car.NormalizedRPM;
            float spd = _car.NormalizedSpeed;
            float throttleLoad = _car.ControlsEnabled ? Mathf.Clamp01(_car.ThrottleInput) : 0f;

            // Smooth enclosed-cabin acoustic filtering when sitting inside First-Person Cockpit View!
            float targetCutoff = _car.IsCockpitViewActive ? 2550f : 22000f;
            _cabinCutoff = Mathf.Lerp(_cabinCutoff, targetCutoff, dt * 10f);
            if (_engineLowPass != null) _engineLowPass.cutoffFrequency = _cabinCutoff;
            if (_engineHighLowPass != null) _engineHighLowPass.cutoffFrequency = Mathf.Max(_cabinCutoff * 1.35f, 3400f);
            if (_windLowPass != null) _windLowPass.cutoffFrequency = _car.IsCockpitViewActive ? 1600f : 9500f;

            // Mechanical gear-shift clunk & subtle turbo blow-off when changing gears under load
            if (!paused && _car.ControlsEnabled && _car.CurrentGear != _lastGear)
            {
                if (_car.CurrentGear > _lastGear && _car.CurrentSpeed > 14f && _sfxSource != null && _shiftClunkClip != null)
                {
                    _sfxSource.PlayOneShot(_shiftClunkClip, 0.24f * _volumeScale);
                }
                _lastGear = _car.CurrentGear;
            }

            float pitchScale = (_car.Spec != null) ? _car.Spec.EnginePitchOffset : 1f;
            float shiftDip = _car.IsShifting ? 0.88f : 1f;

            // Layer 1: Deep inline-6 / V8 exhaust rumble (strongest low-to-mid RPM & off-throttle)
            if (_engineSource != null)
            {
                float targetPitch = (Mathf.Lerp(0.70f, 2.05f, rpm) + (_car.IsBoosting ? 0.18f : 0f)) * pitchScale * shiftDip;
                float lowShare = Mathf.Lerp(1.0f, 0.62f, rpm);
                float targetVol = paused ? 0f : Mathf.Lerp(0.13f, 0.28f, Mathf.Max(rpm * 0.65f, spd * 0.55f)) * lowShare * _volumeScale;
                _engineSource.pitch = Mathf.Lerp(_engineSource.pitch, targetPitch, dt * 12f);
                _engineSource.volume = Mathf.Lerp(_engineSource.volume, targetVol, dt * 8f);
            }

            // Layer 2: High-RPM twin-turbo intake scream & GT3 drivetrain harmonics (blooms above 42% RPM under throttle!)
            if (_engineHighSource != null)
            {
                float targetPitch = (Mathf.Lerp(0.82f, 2.35f, rpm) + (_car.IsBoosting ? 0.26f : 0f)) * pitchScale * shiftDip;
                float highBlend = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((rpm - 0.35f) / 0.65f)) * Mathf.Lerp(0.45f, 1.0f, throttleLoad);
                float targetVol = paused ? 0f : (0.24f * highBlend * _volumeScale);
                _engineHighSource.pitch = Mathf.Lerp(_engineHighSource.pitch, targetPitch, dt * 14f);
                _engineHighSource.volume = Mathf.Lerp(_engineHighSource.volume, targetVol, dt * 9f);
            }

            // Layer 3: High-speed aerodynamic wind rush + slipstream air buffeting
            if (_windSource != null)
            {
                float speedFrac = Mathf.Clamp01((_car.SpeedKmh - 95f) / 210f);
                float draftBuffet = _car.SlipstreamIntensity * 0.08f;
                float targetVol = paused ? 0f : ((speedFrac * speedFrac * 0.22f) + draftBuffet) * _volumeScale;
                _windSource.volume = Mathf.Lerp(_windSource.volume, targetVol, dt * 6f);
                _windSource.pitch = Mathf.Lerp(0.78f, 1.42f, speedFrac) + _car.SlipstreamIntensity * 0.14f;
            }

            // Layer 4: Curb rumble-strip thrum & off-track gravel/grass tire rumble
            if (_rumbleSource != null)
            {
                float rumble = _car.SurfaceRumbleAmount;
                float moveFactor = Mathf.Clamp01(_car.SpeedKmh / 65f);
                float targetVol = (!paused && _car.IsGrounded && rumble > 0.05f)
                    ? (rumble * moveFactor * 0.26f * _volumeScale)
                    : 0f;
                _rumbleSource.volume = Mathf.Lerp(_rumbleSource.volume, targetVol, dt * 16f);
                _rumbleSource.pitch = Mathf.Lerp(0.75f, 1.65f, spd);
            }

            // Tire screech fades in during drift on asphalt (muted on gravel/grass!)
            if (_screechSource != null)
            {
                float targetVol = (!paused && _car.IsDrifting && _car.IsGrounded && !_car.IsOffTrackSurface) ? (0.20f * _volumeScale) : 0f;
                _screechSource.volume = Mathf.Lerp(_screechSource.volume, targetVol, dt * 12f);
                _screechSource.pitch = Mathf.Lerp(0.95f, 1.25f, spd);
            }

            // Nitro boost whoosh
            if (_boostSource != null)
            {
                float targetVol = (!paused && _car.IsBoosting) ? (0.28f * _volumeScale) : 0f;
                _boostSource.volume = Mathf.Lerp(_boostSource.volume, targetVol, dt * 10f);
                _boostSource.pitch = Mathf.Lerp(0.9f, 1.35f, spd);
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
            const float freq = 58f;
            int samples = sampleRate; // Seamless 1-second loop
            float[] data = new float[samples];

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sampleRate;
                float phase = t * freq * Mathf.PI * 2f;
                // Deep BMW inline-6 / V8 combustion harmonics with warm soft saturation
                float s = Mathf.Sin(phase) * 0.44f
                        + Mathf.Sin(phase * 1.5f) * 0.22f
                        + Mathf.Sin(phase * 2.0f) * 0.30f
                        + Mathf.Sin(phase * 3.0f) * 0.18f
                        + Mathf.Sin(phase * 4.0f) * 0.09f
                        + Mathf.Sin(phase * 6.0f) * 0.04f;
                data[i] = Mathf.Clamp((float)System.Math.Tanh(s * 1.45f) * 0.82f, -1f, 1f);
            }

            var clip = AudioClip.Create("EngineLowLoop", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateEngineHighClip()
        {
            const int sampleRate = 22050;
            const float freq = 116f;
            int samples = sampleRate;
            float[] data = new float[samples];
            var rng = new System.Random(509);
            float lp = 0f;

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sampleRate;
                float p = t * freq * Mathf.PI * 2f;
                float white = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.72f + white * 0.28f;
                // Crisp high-RPM intake growl + subtle twin-turbo/straight-cut whine
                float harmonic = Mathf.Sin(p) * 0.32f
                               + Mathf.Sin(p * 1.5f) * 0.26f
                               + Mathf.Sin(p * 2.0f) * 0.24f
                               + Mathf.Sin(p * 3.0f) * 0.18f
                               + Mathf.Sin(p * 5.0f) * 0.08f;
                data[i] = Mathf.Clamp((float)System.Math.Tanh((harmonic + lp * 0.22f) * 1.55f) * 0.76f, -1f, 1f);
            }

            var clip = AudioClip.Create("EngineHighLoop", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateWindClip()
        {
            const int sampleRate = 22050;
            int samples = sampleRate * 2;
            float[] data = new float[samples];
            var rng = new System.Random(701);
            float b0 = 0f, b1 = 0f;

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sampleRate;
                float white = (float)rng.NextDouble() * 2f - 1f;
                b0 = b0 * 0.92f + white * 0.08f;
                b1 = b1 * 0.65f + b0 * 0.35f;
                float gust = 0.85f + 0.15f * Mathf.Sin(t * 1.5f * Mathf.PI * 2f);
                data[i] = Mathf.Clamp((b0 - b1 * 0.45f) * 2.4f * gust, -1f, 1f);
            }

            var clip = AudioClip.Create("WindRushLoop", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateRumbleClip()
        {
            const int sampleRate = 22050;
            int samples = sampleRate;
            float[] data = new float[samples];
            var rng = new System.Random(811);
            float lp = 0f;

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sampleRate;
                float white = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.88f + white * 0.12f;
                // Rhythmic curb strip thrum (~34 Hz bumps + low-end road rattle)
                float thump = Mathf.Sin(t * 34f * Mathf.PI * 2f) * 0.52f + Mathf.Sin(t * 68f * Mathf.PI * 2f) * 0.25f;
                data[i] = Mathf.Clamp((thump + lp * 1.15f) * 0.72f, -1f, 1f);
            }

            var clip = AudioClip.Create("CurbRumbleLoop", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateShiftClunkClip()
        {
            const int sampleRate = 22050;
            float dur = 0.12f;
            int samples = Mathf.CeilToInt(sampleRate * dur);
            float[] data = new float[samples];
            var rng = new System.Random(977);
            float lp = 0f;

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Exp(-t * 42f);
                float clunk = Mathf.Sin(t * 165f * Mathf.PI * 2f) * 0.65f;
                float flutter = Mathf.Sin(t * 1120f * Mathf.PI * 2f) * Mathf.Sin(t * 44f * Mathf.PI * 2f) * 0.24f * Mathf.Exp(-t * 22f);
                float hiss = ((float)rng.NextDouble() * 2f - 1f);
                lp = lp * 0.6f + hiss * 0.4f;
                data[i] = Mathf.Clamp((clunk + lp * 0.35f) * env + flutter, -1f, 1f);
            }

            var clip = AudioClip.Create("GearShiftClunk", samples, 1, sampleRate, false);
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
