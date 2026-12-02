using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RacingGame
{
    public enum RaceState
    {
        TitleMenu,
        Countdown,
        Racing,
        Paused,
        Finished
    }

    /// <summary>
    /// Orchestrates the complete racing loop: starting grid, 3-2-1-GO countdown,
    /// lap/sector validation, live 1st-4th rankings, wrong-way detection, pause, and finish results.
    /// </summary>
    public class RaceManager : MonoBehaviour
    {
        public RaceState State { get; private set; } = RaceState.TitleMenu;
        public int TotalLaps { get; set; } = 3;
        public float RaceElapsedTime { get; private set; }
        public string CountdownText { get; private set; } = "";
        public float CountdownPopTimer { get; private set; }
        public string BannerMessage { get; private set; } = "";
        public float BannerTimer { get; private set; }
        public string BannerMessageP2 { get; private set; } = "";
        public float BannerTimerP2 { get; private set; }

        public bool IsMultiplayer { get; private set; } = false;
        public bool PreferDualMonitor { get; private set; } = true;
        public bool IsKeyRebinding { get; set; } = false;
        private int _suppressEscapeFrame = -1;

        public void SuppressEscapeThisFrame()
        {
            _suppressEscapeFrame = Time.frameCount;
        }

        /// <summary>
        /// True when Multiplayer renders Player 1 on Display 1 and Player 2 on Display 2.
        /// In standalone builds with only 1 monitor attached, automatically falls back to Split-Screen.
        /// </summary>
        public bool IsDualMonitorActive =>
            IsMultiplayer && PreferDualMonitor && (Application.isEditor || Display.displays.Length > 1);

        public TrackSpline Spline { get; private set; }
        public TrackGenerator TrackGen { get; private set; }
        public RubberBandingManager RubberBanding { get; private set; }
        public TrackPreset[] TrackCatalog { get; private set; }
        public int SelectedTrackId { get; private set; } = 0;
        public CarPhysicsSpec[] CarCatalog { get; private set; }
        public int SelectedPlayerCarId { get; private set; } = 0;
        public int SelectedPlayer2CarId { get; private set; } = 1;
        public float SteeringSensitivity { get; private set; } = DefaultSteeringSensitivity;
        public ArcadeCarController PlayerCar { get; private set; }
        public ArcadeCarController Player2Car { get; private set; }
        public List<ArcadeCarController> AllCars { get; } = new List<ArcadeCarController>();

        public const float DefaultSteeringSensitivity = 1.0f;
        public const float MinSteeringSensitivity = 0.35f;
        public const float MaxSteeringSensitivity = 2.0f;

        private Transform _carsRoot;
        private CarCameraController _camera;
        private CarCameraController _camera2;
        private ProceduralCarAudio _audio;
        private ProceduralCarAudio _audio2;
        private TimeOfDayController _timeOfDay;
        private bool _hasRacedOnSelectedTrack;
        private bool _display2Activated;
        private float _multiplayerFinishGraceTimer = -1f;
        private float _lampCullTimer;
        private readonly Dictionary<ArcadeCarController, int> _splineHints = new Dictionary<ArcadeCarController, int>();
        private readonly Dictionary<ArcadeCarController, int> _prevSectors = new Dictionary<ArcadeCarController, int>();
        private readonly Dictionary<ArcadeCarController, int> _highestSector = new Dictionary<ArcadeCarController, int>();

        private const int SectorCount = 12;
        private const string SelectedCarPrefKey = "TurboApex_SelectedCarId";
        private const string SelectedP2CarPrefKey = "TurboApex_SelectedP2CarId";
        private const string SelectedTrackPrefKey = "TurboApex_SelectedTrackId";
        private const string SteeringSensPrefKey = "TurboApex_SteeringSensitivity";
        private const string DualMonitorPrefKey = "TurboApex_PreferDualMonitor";
        private Coroutine _countdownRoutine;
        private RaceState _stateBeforePause = RaceState.Racing;

        public event Action<RaceState> OnStateChanged;
        public event Action OnCarsRespawned;
        public event Action OnTrackChanged;
        public event Action OnGameModeChanged;

        public void Initialize(
            TrackGenerator trackGen,
            CarCameraController cam,
            ProceduralCarAudio audio,
            TimeOfDayController timeOfDay = null,
            CarCameraController cam2 = null,
            ProceduralCarAudio audio2 = null)
        {
            TrackGen = trackGen;
            _camera = cam;
            _camera2 = cam2;
            _audio = audio;
            _audio2 = audio2;
            _timeOfDay = timeOfDay != null ? timeOfDay : FindAnyObjectByType<TimeOfDayController>();

            ControlBindings.EnsureLoaded();
            PlayerTuningSettings.EnsureLoaded();
            PreferDualMonitor = PlayerPrefs.GetInt(DualMonitorPrefKey, 1) != 0;

            TrackCatalog = TrackPreset.CreateAllPresets();
            SelectedTrackId = Mathf.Clamp(PlayerPrefs.GetInt(SelectedTrackPrefKey, 0), 0, TrackCatalog.Length - 1);

            // Build ONLY the selected track once (or reuse an already-matching scene track with 0 rebuild overhead!)
            TrackPreset selectedPreset = TrackCatalog[SelectedTrackId];
            if (TrackGen.IsTrackReadyForTheme(selectedPreset.Theme))
            {
                TrackGen.EnsureRuntimeBindings();
            }
            else
            {
                TrackGen.GenerateTrack(selectedPreset);
            }
            Spline = TrackGen.Spline;

            if (_timeOfDay != null)
            {
                _timeOfDay.Initialize(TrackGen);
                _timeOfDay.OnTrackSelected(TrackCatalog[SelectedTrackId].Theme);
            }
            _hasRacedOnSelectedTrack = false;

            CarCatalog = CarPhysicsSpec.CreateAllSpecs();
            SelectedPlayerCarId = Mathf.Clamp(PlayerPrefs.GetInt(SelectedCarPrefKey, 0), 0, CarCatalog.Length - 1);
            SelectedPlayer2CarId = Mathf.Clamp(PlayerPrefs.GetInt(SelectedP2CarPrefKey, 1), 0, CarCatalog.Length - 1);
            SteeringSensitivity = PlayerTuningSettings.GetSteeringSensitivity(1);
            PlayerCarInput.SteeringSensitivity = SteeringSensitivity;

            RubberBanding = GetComponent<RubberBandingManager>();
            if (RubberBanding == null) RubberBanding = gameObject.AddComponent<RubberBandingManager>();

            SpawnCars();
            PlaceCarsOnGrid();

            _camera.SetTarget(PlayerCar);
            _camera.ShowcaseOrbit = true;
            _audio.Initialize(PlayerCar);
            if (_audio2 != null)
            {
                _audio2.Initialize(Player2Car);
                _audio2.SetAudioActive(false);
            }

            ApplyCameraViewportLayout();
            SetState(RaceState.TitleMenu);
        }

        public void SetGameMode(bool multiplayer)
        {
            if (IsMultiplayer == multiplayer && (multiplayer ? Player2Car != null : Player2Car == null))
            {
                ApplyCameraViewportLayout();
                OnGameModeChanged?.Invoke();
                return;
            }

            IsMultiplayer = multiplayer;
            if (IsMultiplayer && PreferDualMonitor)
            {
                TryActivateSecondDisplay();
            }

            Time.timeScale = 1f;
            if (_countdownRoutine != null)
            {
                StopCoroutine(_countdownRoutine);
                _countdownRoutine = null;
            }
            _camera.SetCountdownFocus(null);
            if (_camera2 != null) _camera2.SetCountdownFocus(null);

            RubberBanding = GetComponent<RubberBandingManager>();
            if (RubberBanding == null) RubberBanding = gameObject.AddComponent<RubberBandingManager>();

            SpawnCars();
            PlaceCarsOnGrid();
            SyncCamerasAndAudio();
            ApplyCameraViewportLayout();

            OnCarsRespawned?.Invoke();
            OnGameModeChanged?.Invoke();
        }

        public void SetDualMonitorPreference(bool dualMonitor)
        {
            PreferDualMonitor = dualMonitor;
            PlayerPrefs.SetInt(DualMonitorPrefKey, dualMonitor ? 1 : 0);
            PlayerPrefs.Save();

            if (IsMultiplayer && PreferDualMonitor)
            {
                TryActivateSecondDisplay();
            }

            ApplyCameraViewportLayout();
            OnGameModeChanged?.Invoke();
        }

        private void TryActivateSecondDisplay()
        {
            if (_display2Activated) return;
            if (!Application.isEditor && Display.displays.Length > 1)
            {
                Display.displays[1].Activate();
                _display2Activated = true;
            }
        }

        public void ApplyCameraViewportLayout()
        {
            Camera cam1 = _camera != null ? _camera.GetComponent<Camera>() : null;
            Camera cam2 = _camera2 != null ? _camera2.GetComponent<Camera>() : null;

            if (!IsMultiplayer || cam2 == null)
            {
                if (cam1 != null)
                {
                    cam1.targetDisplay = 0;
                    cam1.rect = new Rect(0f, 0f, 1f, 1f);
                }
                if (_camera2 != null)
                {
                    _camera2.gameObject.SetActive(false);
                }
                return;
            }

            _camera2.gameObject.SetActive(true);
            if (IsDualMonitorActive)
            {
                // Monitor 1 = Full-Screen Player 1 | Monitor 2 = Full-Screen Player 2
                if (cam1 != null)
                {
                    cam1.targetDisplay = 0;
                    cam1.rect = new Rect(0f, 0f, 1f, 1f);
                }
                cam2.targetDisplay = 1;
                cam2.rect = new Rect(0f, 0f, 1f, 1f);
            }
            else
            {
                // Clean Side-by-Side Split-Screen Fallback on a single monitor
                if (cam1 != null)
                {
                    cam1.targetDisplay = 0;
                    cam1.rect = new Rect(0f, 0f, 0.5f, 1f);
                }
                cam2.targetDisplay = 0;
                cam2.rect = new Rect(0.5f, 0f, 0.5f, 1f);
            }
        }

        private void SyncCamerasAndAudio()
        {
            if (_camera != null)
            {
                _camera.SetTarget(PlayerCar);
                _camera.ShowcaseOrbit = (State == RaceState.TitleMenu);
                _camera.AllowMouseFreeLook = !IsMultiplayer;
            }

            if (_camera2 != null)
            {
                if (IsMultiplayer && Player2Car != null)
                {
                    _camera2.gameObject.SetActive(true);
                    _camera2.SetTarget(Player2Car);
                    _camera2.ShowcaseOrbit = (State == RaceState.TitleMenu);
                    _camera2.AllowMouseFreeLook = false;
                }
                else
                {
                    _camera2.SetTarget(null);
                    _camera2.gameObject.SetActive(false);
                }
            }

            if (_audio != null)
            {
                _audio.SetTargetCar(PlayerCar);
                _audio.SetMix(IsMultiplayer ? -0.35f : 0f, IsMultiplayer ? 0.82f : 1f);
                _audio.SetAudioActive(true);
            }

            if (_audio2 != null)
            {
                if (IsMultiplayer && Player2Car != null)
                {
                    _audio2.SetTargetCar(Player2Car);
                    _audio2.SetMix(0.35f, 0.82f);
                    _audio2.SetAudioActive(true);
                }
                else
                {
                    _audio2.SetTargetCar(null);
                    _audio2.SetAudioActive(false);
                }
            }
        }

        public void SelectTrack(int trackId, bool restartRaceImmediately)
        {
            if (TrackCatalog == null || TrackCatalog.Length == 0) return;
            trackId = Mathf.Clamp(trackId, 0, TrackCatalog.Length - 1);

            bool changed = (trackId != SelectedTrackId);
            SelectedTrackId = trackId;
            PlayerPrefs.SetInt(SelectedTrackPrefKey, SelectedTrackId);
            PlayerPrefs.Save();

            Time.timeScale = 1f;
            if (_countdownRoutine != null)
            {
                StopCoroutine(_countdownRoutine);
                _countdownRoutine = null;
            }
            _camera.SetCountdownFocus(null);
            if (_camera2 != null) _camera2.SetCountdownFocus(null);

            if (changed)
            {
                TrackGen.GenerateTrack(TrackCatalog[SelectedTrackId]);
                _hasRacedOnSelectedTrack = false;
                if (_timeOfDay != null)
                {
                    _timeOfDay.SyncTrackBindings(TrackGen);
                    _timeOfDay.OnTrackSelected(TrackCatalog[SelectedTrackId].Theme);
                }
                PlaceCarsOnGrid();
                _camera.SnapToTarget();
                if (_camera2 != null && IsMultiplayer) _camera2.SnapToTarget();
                _lampCullTimer = 0f;
                OnTrackChanged?.Invoke();
            }

            if (restartRaceImmediately)
            {
                StartNewRace();
            }
            else
            {
                _camera.ShowcaseOrbit = true;
                if (_camera2 != null && IsMultiplayer) _camera2.ShowcaseOrbit = true;
            }
        }

        public void SelectPlayerCar(int catalogId, bool restartRaceImmediately = true)
        {
            if (CarCatalog == null || CarCatalog.Length == 0) return;
            catalogId = Mathf.Clamp(catalogId, 0, CarCatalog.Length - 1);

            SelectedPlayerCarId = catalogId;
            PlayerPrefs.SetInt(SelectedCarPrefKey, SelectedPlayerCarId);
            PlayerPrefs.Save();

            RespawnAfterCarChoice(restartRaceImmediately);
        }

        public void SelectPlayer2Car(int catalogId, bool restartRaceImmediately = false)
        {
            if (CarCatalog == null || CarCatalog.Length == 0) return;
            catalogId = Mathf.Clamp(catalogId, 0, CarCatalog.Length - 1);

            SelectedPlayer2CarId = catalogId;
            PlayerPrefs.SetInt(SelectedP2CarPrefKey, SelectedPlayer2CarId);
            PlayerPrefs.Save();

            RespawnAfterCarChoice(restartRaceImmediately);
        }

        private void RespawnAfterCarChoice(bool restartRaceImmediately)
        {
            Time.timeScale = 1f;
            if (_countdownRoutine != null)
            {
                StopCoroutine(_countdownRoutine);
                _countdownRoutine = null;
            }

            RubberBanding = GetComponent<RubberBandingManager>();
            if (RubberBanding == null) RubberBanding = gameObject.AddComponent<RubberBandingManager>();

            SpawnCars();
            PlaceCarsOnGrid();
            SyncCamerasAndAudio();
            OnCarsRespawned?.Invoke();

            if (restartRaceImmediately)
            {
                StartNewRace();
            }
            else
            {
                _camera.ShowcaseOrbit = true;
                if (_camera2 != null && IsMultiplayer) _camera2.ShowcaseOrbit = true;
            }
        }

        private void SpawnCars()
        {
            if (_carsRoot != null)
            {
                Destroy(_carsRoot.gameObject);
                _carsRoot = null;
            }

            AllCars.Clear();
            PlayerCar = null;
            Player2Car = null;
            _splineHints.Clear();
            _prevSectors.Clear();
            _highestSector.Clear();

            _carsRoot = new GameObject("Racers").transform;
            _carsRoot.SetParent(transform, false);

            // 9 AI competitors with graduated pace & varied racing lines for authentic full-pack GT racing!
            const int aiCompetitorCount = 9;
            float[] aiSkills = { 0.985f, 0.970f, 0.955f, 0.940f, 0.925f, 0.910f, 0.895f, 0.880f, 0.865f };
            float[] aiLanes = { -4.0f, 3.8f, -1.8f, 2.2f, -4.4f, 4.2f, -0.6f, 2.8f, -3.0f };
            Color[] aiSwatchTints =
            {
                new Color(0.95f, 0.20f, 0.24f),
                new Color(0.18f, 0.62f, 1.00f),
                new Color(0.98f, 0.72f, 0.14f),
                new Color(0.22f, 0.88f, 0.48f),
                new Color(0.74f, 0.34f, 0.98f),
                new Color(1.00f, 0.46f, 0.16f),
                new Color(0.20f, 0.90f, 0.92f),
                new Color(0.94f, 0.34f, 0.68f),
                new Color(0.78f, 0.86f, 0.94f)
            };

            // Spawn Player 1
            CarPhysicsSpec p1Spec = CarCatalog[SelectedPlayerCarId];
            var p1Go = new GameObject($"Player1Car_{p1Spec.DisplayName.Replace(" ", "")}");
            p1Go.transform.SetParent(_carsRoot, false);
            var p1Car = p1Go.AddComponent<ArcadeCarController>();
            p1Car.Initialize(Spline, p1Spec, true, 1, enableRealtimeProbe: true);
            var p1Input = p1Go.AddComponent<PlayerCarInput>();
            p1Input.Configure(1, !IsMultiplayer, _camera);
            PlayerCar = p1Car;

            // Spawn Player 2 in Multiplayer
            if (IsMultiplayer)
            {
                CarPhysicsSpec p2Spec = CarCatalog[SelectedPlayer2CarId];
                var p2Go = new GameObject($"Player2Car_{p2Spec.DisplayName.Replace(" ", "")}");
                p2Go.transform.SetParent(_carsRoot, false);
                var p2Car = p2Go.AddComponent<ArcadeCarController>();
                // Disable duplicate realtime reflection probe on P2 for silky-smooth dual-monitor framerate
                p2Car.Initialize(Spline, p2Spec, true, 2, enableRealtimeProbe: false);
                var p2Input = p2Go.AddComponent<PlayerCarInput>();
                p2Input.Configure(2, false, _camera2);
                Player2Car = p2Car;
            }

            // Pick 9 AI competitors: dedicate 3 grid slots (front, mid-pack, & near-player) to newly added car models
            // (e.g. McLaren 720S Spider, keeping 100% original colors!) and fill the remaining 6 slots across the BMW roster.
            var rivalSpecs = new List<CarPhysicsSpec>(aiCompetitorCount);
            var newlyAddedSpecs = new List<CarPhysicsSpec>();
            var classicSpecs = new List<CarPhysicsSpec>();
            for (int i = 0; i < CarCatalog.Length; i++)
            {
                if (i >= 4) newlyAddedSpecs.Add(CarCatalog[i]);
                else classicSpecs.Add(CarCatalog[i]);
            }

            // Place 3 newly added supercars at grid slots #1 (front), #5 (mid-pack), and #8 (right ahead of player!)
            int newCarSlotsTarget = newlyAddedSpecs.Count > 0 ? 3 : 0;
            int newCursor = 0;
            int classicCursor = 0;
            // Prioritize classic cars different from the player's current car first
            var orderedClassic = new List<CarPhysicsSpec>(classicSpecs.Count);
            for (int i = 0; i < classicSpecs.Count; i++)
            {
                int cid = classicSpecs[i].CatalogId;
                if (cid != SelectedPlayerCarId && (!IsMultiplayer || cid != SelectedPlayer2CarId))
                    orderedClassic.Add(classicSpecs[i]);
            }
            for (int i = 0; i < classicSpecs.Count; i++)
            {
                if (!orderedClassic.Contains(classicSpecs[i]))
                    orderedClassic.Add(classicSpecs[i]);
            }

            for (int slot = 0; slot < aiCompetitorCount; slot++)
            {
                bool assignNewCar = newCarSlotsTarget > 0 && (slot == 0 || slot == 4 || slot == 7);
                if (assignNewCar)
                {
                    rivalSpecs.Add(newlyAddedSpecs[newCursor % newlyAddedSpecs.Count]);
                    newCursor++;
                }
                else if (orderedClassic.Count > 0)
                {
                    rivalSpecs.Add(orderedClassic[classicCursor % orderedClassic.Count]);
                    classicCursor++;
                }
                else if (CarCatalog.Length > 0)
                {
                    rivalSpecs.Add(CarCatalog[slot % CarCatalog.Length]);
                }
            }

            // Spawn all 9 AI rivals ahead of the human player(s) on the staggered 2-wide F1 starting grid
            for (int i = 0; i < rivalSpecs.Count; i++)
            {
                var spec = rivalSpecs[i];
                var go = new GameObject($"AICar_{i + 1}_{spec.DisplayName.Replace(" ", "")}");
                go.transform.SetParent(_carsRoot, false);
                var aiCar = go.AddComponent<ArcadeCarController>();
                aiCar.Initialize(Spline, spec, false, 0, enableRealtimeProbe: false);
                aiCar.RacerName = $"{spec.DisplayName} #{i + 1}";
                aiCar.BodyColor = aiSwatchTints[i % aiSwatchTints.Length];
                go.AddComponent<AIEngineAudio>();

                var ai = go.AddComponent<AICarDriver>();
                float skill = i < aiSkills.Length ? aiSkills[i] : 0.90f;
                float lane = i < aiLanes.Length ? aiLanes[i] : 0f;
                ai.Initialize(Spline, PlayerCar, skill, lane, Player2Car, AllCars);

                RegisterCar(aiCar);
            }

            // Register human cars on the back row (P10 in Single Player; P10 & P11 in Multiplayer!)
            RegisterCar(PlayerCar);
            if (Player2Car != null) RegisterCar(Player2Car);

            if (RubberBanding != null) RubberBanding.BindRace(this);
        }

        private void RegisterCar(ArcadeCarController car)
        {
            AllCars.Add(car);
            _splineHints[car] = 0;
            _prevSectors[car] = SectorCount - 1;
            _highestSector[car] = 0;
        }

        private void PlaceCarsOnGrid()
        {
            // Dynamic staggered 2-wide F1 starting grid supporting 10-11+ racers cleanly behind start/finish (d = 0)
            const float firstRowBack = 7.0f;
            const float staggerStepMeters = 5.6f; // 11.2m clear spacing in each column (zero overlap for 4.55m BMWs!)
            const float gridHalfWidth = 3.4f;

            for (int i = 0; i < AllCars.Count; i++)
            {
                var car = AllCars[i];
                car.ControlsEnabled = false;
                car.ResetRaceState();

                float backDist = firstRowBack + i * staggerStepMeters;
                float latOffset = (i % 2 == 0) ? -gridHalfWidth : gridHalfWidth;

                float dist = Spline.TotalLength - backDist;
                TrackSample s = Spline.GetSampleAtDistance(dist);
                Vector3 pos = s.Position + s.Right * latOffset + s.Up * 0.16f;
                Quaternion rot = Quaternion.LookRotation(s.Forward, s.Up);

                car.PlaceAt(pos, rot);
                car.RacePosition = i + 1;

                _splineHints[car] = Spline.FindClosestSampleIndex(pos);
                _prevSectors[car] = SectorCount - 1;
                _highestSector[car] = 0;
            }

            TrackGen.SetStartLights(0, false);
            if (TrackGen.StarterGirl != null) TrackGen.StarterGirl.ResetToStartGrid();
            if (RubberBanding != null) RubberBanding.ResetState();
        }

        public void StartNewRace()
        {
            Time.timeScale = 1f;
            if (_countdownRoutine != null) StopCoroutine(_countdownRoutine);

            if (_timeOfDay != null)
            {
                _timeOfDay.OnRaceStarted(_hasRacedOnSelectedTrack);
            }
            _hasRacedOnSelectedTrack = true;

            PlaceCarsOnGrid();
            RaceElapsedTime = 0f;
            BannerMessage = "";
            BannerTimer = 0f;
            BannerMessageP2 = "";
            BannerTimerP2 = 0f;
            _multiplayerFinishGraceTimer = -1f;

            if (IsMultiplayer && PreferDualMonitor) TryActivateSecondDisplay();
            ApplyCameraViewportLayout();
            SyncCamerasAndAudio();

            _camera.ShowcaseOrbit = false;
            _camera.SnapToTarget();
            if (_camera2 != null && IsMultiplayer && Player2Car != null)
            {
                _camera2.ShowcaseOrbit = false;
                _camera2.SnapToTarget();
            }
            _lampCullTimer = 0f;

            _countdownRoutine = StartCoroutine(CountdownCoroutine());
        }

        public void SetSteeringSensitivity(float value)
        {
            SetPlayerSteeringSensitivity(1, value);
        }

        public void SetPlayerSteeringSensitivity(int playerIndex, float value)
        {
            PlayerTuningSettings.SetSteeringSensitivity(playerIndex, value);
            if (playerIndex == 1)
            {
                SteeringSensitivity = PlayerTuningSettings.GetSteeringSensitivity(1);
                PlayerCarInput.SteeringSensitivity = SteeringSensitivity;
            }
        }

        public void SetPlayerAccelerationSensitivity(int playerIndex, float value)
        {
            PlayerTuningSettings.SetAccelerationSensitivity(playerIndex, value);
        }

        public void TogglePause()
        {
            if (State == RaceState.Racing || State == RaceState.Countdown || State == RaceState.TitleMenu)
            {
                _stateBeforePause = State;
                Time.timeScale = (State == RaceState.TitleMenu) ? 1f : 0f;
                SetState(RaceState.Paused);
            }
            else if (State == RaceState.Paused)
            {
                Time.timeScale = 1f;
                SetState(_stateBeforePause);
            }
        }

        public void ReturnToTitle()
        {
            Time.timeScale = 1f;
            if (_countdownRoutine != null) StopCoroutine(_countdownRoutine);
            _multiplayerFinishGraceTimer = -1f;
            PlaceCarsOnGrid();
            _camera.SetCountdownFocus(null);
            _camera.ShowcaseOrbit = true;
            if (_camera2 != null)
            {
                _camera2.SetCountdownFocus(null);
                _camera2.ShowcaseOrbit = true;
            }
            SetState(RaceState.TitleMenu);
        }

        private IEnumerator CountdownCoroutine()
        {
            SetState(RaceState.Countdown);
            CountdownText = "";
            CountdownPopTimer = 0f;

            // Launch 3-phase cinematic race-start camera choreography (Grid Sweep -> Wheel Close-Up -> Rear Sweep -> Chase Cam)
            const float gridSweepDuration = 2.35f;
            const float beatDuration = 0.90f;
            string[] steps = { "5", "4", "3", "2", "1" };
            float totalCountdownDuration = steps.Length * beatDuration;

            TrackSample startLine = Spline.GetSampleAtDistance(0f);
            _camera.BeginStartIntro(startLine.Position, startLine.Forward, gridSweepDuration, totalCountdownDuration);
            if (_camera2 != null && IsMultiplayer && Player2Car != null)
            {
                _camera2.BeginStartIntro(startLine.Position, startLine.Forward, gridSweepDuration, totalCountdownDuration);
            }

            // Phase 1: Broadcast establishing sweep across all cars on the starting grid (no countdown text yet)
            yield return new WaitForSeconds(gridSweepDuration);

            // Phase 2 & 3: 5, 4, 3, 2, 1 countdown synced with wheel close-up -> rear-quarter sweep -> Chase Cam!
            for (int i = 0; i < steps.Length; i++)
            {
                CountdownText = steps[i];
                CountdownPopTimer = 1f;

                int litRedLights = (i < 2) ? 1 : (i < 4 ? 2 : 3);
                TrackGen.SetStartLights(litRedLights, false);
                if (TrackGen.StarterGirl != null) TrackGen.StarterGirl.OnCountdownTick(i + 1, steps.Length);
                _audio.PlayCountdownBeep(false);

                // Dramatic launch-rev exhaust flames & subtle rumble on "2" and "1" (just like the reference video!)
                if (i >= 3)
                {
                    float revNorm = (i == 3) ? 0.68f : 0.88f;
                    float flameDur = (i == 3) ? 0.24f : 0.38f;
                    for (int c = 0; c < AllCars.Count; c++)
                    {
                        if (AllCars[c] != null) AllCars[c].TriggerLaunchRevPop(flameDur, revNorm);
                    }
                    _camera.AddMicroShake((i == 3) ? 0.04f : 0.07f);
                    if (_camera2 != null && IsMultiplayer) _camera2.AddMicroShake((i == 3) ? 0.04f : 0.07f);
                }

                yield return new WaitForSeconds(beatDuration);
            }

            CountdownText = "GO!";
            CountdownPopTimer = 1f;
            TrackGen.SetStartLights(3, true);
            if (TrackGen.StarterGirl != null) TrackGen.StarterGirl.TriggerRaceGo();
            _camera.StopStartIntro();
            if (_camera2 != null && IsMultiplayer) _camera2.StopStartIntro();
            _audio.PlayCountdownBeep(true);

            SetState(RaceState.Racing);
            for (int i = 0; i < AllCars.Count; i++)
            {
                AllCars[i].ControlsEnabled = true;
                AllCars[i].CurrentLapStartTime = 0f;
            }

            yield return new WaitForSeconds(0.85f);
            CountdownText = "";
        }

        private void SetState(RaceState newState)
        {
            State = newState;
            OnStateChanged?.Invoke(newState);
        }

        private void Update()
        {
            if (CountdownPopTimer > 0f)
                CountdownPopTimer = Mathf.Max(0f, CountdownPopTimer - Time.unscaledDeltaTime * 2.5f);

            if (BannerTimer > 0f)
            {
                BannerTimer = Mathf.Max(0f, BannerTimer - Time.deltaTime);
                if (BannerTimer <= 0f) BannerMessage = "";
            }
            if (BannerTimerP2 > 0f)
            {
                BannerTimerP2 = Mathf.Max(0f, BannerTimerP2 - Time.deltaTime);
                if (BannerTimerP2 <= 0f) BannerMessageP2 = "";
            }

            var kb = Keyboard.current;
            if (kb != null && !IsKeyRebinding && Time.frameCount != _suppressEscapeFrame)
            {
                if (kb.escapeKey.wasPressedThisFrame && (State == RaceState.Racing || State == RaceState.Countdown || State == RaceState.Paused))
                {
                    TogglePause();
                }
                else if (State == RaceState.Finished && kb.enterKey.wasPressedThisFrame)
                {
                    StartNewRace();
                }
            }

            if (State == RaceState.Racing)
            {
                RaceElapsedTime += Time.deltaTime;
                UpdateRaceProgress();
                if (RubberBanding != null)
                {
                    RubberBanding.Tick(Time.deltaTime);
                }
                if (_timeOfDay != null)
                {
                    _timeOfDay.TickRacingCycle(Time.deltaTime);
                }

                if (_multiplayerFinishGraceTimer > 0f)
                {
                    _multiplayerFinishGraceTimer -= Time.deltaTime;
                    if (_multiplayerFinishGraceTimer <= 0f)
                    {
                        FinalizeRaceFinished();
                    }
                }
            }

            // Proximity-cull streetlamps, animated grandstand fans, AND live frustum/distance scenery visibility!
            if (TrackGen != null && PlayerCar != null)
            {
                _lampCullTimer -= Time.unscaledDeltaTime;
                if (_lampCullTimer <= 0f)
                {
                    _lampCullTimer = 0.08f;
                    bool hasP2 = IsMultiplayer && Player2Car != null;
                    Vector3 p2Pos = hasP2 ? Player2Car.transform.position : Vector3.zero;
                    Vector3 p1Pos = PlayerCar.transform.position;
                    TrackGen.UpdateNearbyTrackLamps(p1Pos, p2Pos, hasP2);
                    TrackGen.UpdateNearbyAudienceCrowds(p1Pos, p2Pos, hasP2);

                    if (TrackGen.VisibilityCuller != null)
                    {
                        Camera cam1 = _camera != null ? _camera.GetComponent<Camera>() : Camera.main;
                        Camera cam2 = (hasP2 && _camera2 != null) ? _camera2.GetComponent<Camera>() : null;
                        bool fpv1 = _camera != null && _camera.IsFirstPerson && PlayerCar.IsCockpitViewActive;
                        bool fpv2 = hasP2 && _camera2 != null && _camera2.IsFirstPerson && Player2Car.IsCockpitViewActive;
                        TrackGen.VisibilityCuller.UpdateVisibility(cam1, cam2, fpv1, fpv2);
                    }
                }
            }
        }

        private void UpdateRaceProgress()
        {
            float totalLen = Spline.TotalLength;

            for (int i = 0; i < AllCars.Count; i++)
            {
                var car = AllCars[i];
                int hint = _splineHints[car];
                float dist = Spline.GetClosestDistance(car.transform.position, ref hint);
                _splineHints[car] = hint;
                car.TrackDistance = dist;

                // Wrong-way check
                TrackSample nearest = Spline.Samples[hint];
                float headingDot = Vector3.Dot(car.transform.forward, nearest.Forward);
                car.IsWrongWay = car.CurrentSpeed > 4f && headingDot < -0.35f;

                if (car.HasFinished) continue;

                int sector = Mathf.Clamp(Mathf.FloorToInt((dist / totalLen) * SectorCount), 0, SectorCount - 1);
                int prevSector = _prevSectors[car];
                int highest = _highestSector[car];

                // Track sequential forward sector progression
                if (sector > highest && sector <= highest + 3)
                {
                    highest = sector;
                    _highestSector[car] = highest;
                    car.LastCheckpointIndex = highest;
                }

                // Detect crossing start/finish line forward after completing most of the lap
                if (prevSector >= SectorCount - 3 && sector <= 2 && highest >= SectorCount - 4)
                {
                    float lapTime = RaceElapsedTime - car.CurrentLapStartTime;
                    if (lapTime > 5f)
                    {
                        car.CompletedLapTimes.Add(lapTime);
                        if (lapTime < car.BestLapTime)
                        {
                            car.BestLapTime = lapTime;
                        }
                    }
                    car.CurrentLapStartTime = RaceElapsedTime;
                    _highestSector[car] = sector;
                    car.LastCheckpointIndex = sector;

                    if (car.CurrentLap >= TotalLaps)
                    {
                        car.HasFinished = true;
                        car.FinishTime = RaceElapsedTime;
                        car.TotalProgress = TotalLaps * totalLen + (1000f - RaceElapsedTime);

                        if (car.IsPlayer)
                        {
                            HandleHumanPlayerFinished(car);
                        }
                    }
                    else
                    {
                        car.CurrentLap++;
                        if (car.IsPlayer)
                        {
                            var aud = (car.PlayerIndex == 2 && _audio2 != null) ? _audio2 : _audio;
                            aud.PlayLapComplete();
                            ShowBanner(car.CurrentLap == TotalLaps ? "FINAL LAP!" : $"LAP {car.CurrentLap} / {TotalLaps}", 2.2f, car.PlayerIndex);
                        }
                    }
                }

                _prevSectors[car] = sector;

                if (!car.HasFinished)
                {
                    // Before crossing start line on lap 1, distance near end of spline is negative pre-start offset
                    float effectiveDist = (car.CurrentLap == 1 && highest == 0 && dist > totalLen * 0.75f)
                        ? (dist - totalLen)
                        : dist;
                    car.TotalProgress = (car.CurrentLap - 1) * totalLen + effectiveDist;
                }
            }

            // Sort cars by TotalProgress descending to assign 1st..4th positions
            var sorted = new List<ArcadeCarController>(AllCars);
            sorted.Sort((a, b) => b.TotalProgress.CompareTo(a.TotalProgress));
            for (int r = 0; r < sorted.Count; r++)
            {
                sorted[r].RacePosition = r + 1;
            }

            UpdateSlipstreamDrafting(Time.deltaTime);
        }

        /// <summary>
        /// Computes realistic aerodynamic slipstream (drafting / aero tow) when a racer tucks closely
        /// behind another car at high speed (> 115 km/h), enabling authentic slingshot overtakes!
        /// </summary>
        private void UpdateSlipstreamDrafting(float dt)
        {
            for (int i = 0; i < AllCars.Count; i++)
            {
                var car = AllCars[i];
                if (car == null || car.HasFinished || car.CurrentSpeed < 32f)
                {
                    if (car != null) car.SetSlipstreamIntensity(Mathf.MoveTowards(car.SlipstreamIntensity, 0f, dt * 3f));
                    continue;
                }

                float bestDraft = 0f;
                Vector3 pos = car.transform.position;
                Vector3 fwd = car.transform.forward;
                Vector3 right = car.transform.right;

                for (int j = 0; j < AllCars.Count; j++)
                {
                    if (i == j) continue;
                    var lead = AllCars[j];
                    if (lead == null || lead.HasFinished || lead.CurrentSpeed < 28f) continue;

                    Vector3 delta = lead.transform.position - pos;
                    float aheadDist = Vector3.Dot(delta, fwd);
                    if (aheadDist < 5.0f || aheadDist > 28.0f) continue;

                    float lateralOff = Mathf.Abs(Vector3.Dot(delta, right));
                    if (lateralOff > 2.4f) continue;

                    float headingAlign = Vector3.Dot(fwd, lead.transform.forward);
                    if (headingAlign < 0.85f) continue;

                    float distFactor = 1f - Mathf.Clamp01((aheadDist - 7f) / 21f);
                    float latFactor = 1f - Mathf.Clamp01(lateralOff / 2.4f);
                    float speedFactor = Mathf.Clamp01((car.CurrentSpeed - 32f) / 26f);
                    float draft = distFactor * latFactor * speedFactor;
                    if (draft > bestDraft) bestDraft = draft;
                }

                car.SetSlipstreamIntensity(Mathf.Lerp(car.SlipstreamIntensity, bestDraft, dt * 4.5f));
            }
        }

        private void HandleHumanPlayerFinished(ArcadeCarController finishedCar)
        {
            finishedCar.ControlsEnabled = false;
            var aud = (finishedCar.PlayerIndex == 2 && _audio2 != null) ? _audio2 : _audio;
            aud.PlayRaceFinish();

            if (finishedCar.PlayerIndex == 2 && _camera2 != null)
                _camera2.ShowcaseOrbit = true;
            else
                _camera.ShowcaseOrbit = true;

            if (TrackGen.StarterGirl != null) TrackGen.StarterGirl.TriggerFinishCelebration();

            if (IsMultiplayer && PlayerCar != null && Player2Car != null)
            {
                bool bothFinished = PlayerCar.HasFinished && Player2Car.HasFinished;
                if (!bothFinished)
                {
                    int otherIdx = (finishedCar.PlayerIndex == 1) ? 2 : 1;
                    ShowBanner($"FINISHED {FormatOrdinal(finishedCar.RacePosition)}!  WAITING FOR P{otherIdx}...", 22f, finishedCar.PlayerIndex);
                    ShowBanner($"P{finishedCar.PlayerIndex} FINISHED!  20s TO FINISH!", 3.5f, otherIdx);
                    if (_multiplayerFinishGraceTimer < 0f) _multiplayerFinishGraceTimer = 20f;
                    return;
                }
            }

            FinalizeRaceFinished();
        }

        private void FinalizeRaceFinished()
        {
            _multiplayerFinishGraceTimer = -1f;
            if (PlayerCar != null) PlayerCar.ControlsEnabled = false;
            if (Player2Car != null) Player2Car.ControlsEnabled = false;
            _camera.ShowcaseOrbit = true;
            if (_camera2 != null && IsMultiplayer) _camera2.ShowcaseOrbit = true;

            // Estimate finish times for any cars still on track
            for (int i = 0; i < AllCars.Count; i++)
            {
                var c = AllCars[i];
                if (!c.HasFinished)
                {
                    float remainingDist = Mathf.Max(0f, TotalLaps * Spline.TotalLength - c.TotalProgress);
                    float estSpeed = Mathf.Max(32f, Mathf.Abs(c.CurrentSpeed));
                    c.FinishTime = RaceElapsedTime + remainingDist / estSpeed;
                }
            }

            SetState(RaceState.Finished);
        }

        public void ShowBanner(string msg, float duration, int playerIndex = 0)
        {
            if (playerIndex == 0 || playerIndex == 1)
            {
                BannerMessage = msg;
                BannerTimer = duration;
            }
            if (playerIndex == 0 || playerIndex == 2)
            {
                BannerMessageP2 = msg;
                BannerTimerP2 = duration;
            }
        }

        public string GetPlayerBanner(int playerIndex)
        {
            return (playerIndex == 2) ? BannerMessageP2 : BannerMessage;
        }

        public List<ArcadeCarController> GetStandings()
        {
            var list = new List<ArcadeCarController>(AllCars);
            list.Sort((a, b) => a.RacePosition.CompareTo(b.RacePosition));
            return list;
        }

        public static string FormatTime(float seconds)
        {
            if (seconds < 0f || seconds > 36000f) return "--:--.--";
            int mins = Mathf.FloorToInt(seconds / 60f);
            int secs = Mathf.FloorToInt(seconds % 60f);
            int hundredths = Mathf.FloorToInt((seconds * 100f) % 100f);
            return $"{mins:00}:{secs:00}.{hundredths:00}";
        }

        public static string FormatOrdinal(int pos)
        {
            return pos switch
            {
                1 => "1ST",
                2 => "2ND",
                3 => "3RD",
                _ => $"{pos}TH"
            };
        }
    }
}
