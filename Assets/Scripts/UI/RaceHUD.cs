using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace RacingGame
{
    /// <summary>
    /// Orchestrates all UI across Single Player, Dual-Monitor Multiplayer (Display 1 & Display 2),
    /// and Split-Screen fallback:
    /// - Landing screen with PLAY + MULTIPLAYER + SETTINGS buttons
    /// - Race Setup screen (Map, Player 1 Car, Player 2 Car in MP, Screen Mode, Laps, live Controls summary)
    /// - Tabbed Settings modal (Garage & Steering Sensitivity tab + Customizable Keybindings tab for Single/P1 & P2)
    /// - Independent PlayerHudView instances for Monitor 1 & Monitor 2 (or Split-Screen halves)
    /// - Finish results displayed on both monitors in Multiplayer.
    /// </summary>
    public class RaceHUD : MonoBehaviour
    {
        private RaceManager _race;
        private Font _font;
        private Font _boldFont;
        private HudSpritePack _sprites;

        // Canvases & Live HUD Views
        private Canvas _canvas1;
        private Canvas _canvas2;
        private PlayerHudView _p1HudView;
        private PlayerHudView _p2SplitHudView;
        private PlayerHudView _p2DualHudView;
        private GameObject _splitDivider;

        // Shared Track Radar Texture Cache (keyed by TrackId to avoid expensive rebuild freezes!)
        private struct CachedRadarData
        {
            public Texture2D Texture;
            public Vector2 MapMin;
            public Vector2 MapSize;
            public float RadarMapSizePx;
        }
        private readonly Dictionary<int, CachedRadarData> _radarCache = new Dictionary<int, CachedRadarData>();
        private Texture2D _radarTrackTex;
        private Vector2 _mapMin;
        private Vector2 _mapSize;
        private float _radarMapSizePx = 560f;

        // Main Overlays on Display 1
        private GameObject _titlePanel;
        private GameObject _landingCard;
        private GameObject _setupCard;
        private bool _inSetupMenu;
        private GameObject _pausePanel;
        private GameObject _finishPanel;

        // Display 2 Overlays (Standby + Mirrored Finish Card)
        private GameObject _p2StandbyOverlay;
        private Text _p2StandbySubText;
        private GameObject _p2FinishOverlay;
        private Text _p2FinishHeadline;
        private Text _p2FinishBestLap;
        private Text[] _p2ResultRows;
        private Image[] _p2ResultSwatches;

        // Setup Screen Controls
        private Text _setupTitleText;
        private Text _setupSubText;
        private Text _setupP1CarHeader;
        private Image[] _titleTrackBgs;
        private Text _titleTrackDescText;
        private Image[] _setupCarBgs;
        private Text _setupCarDescText;
        private GameObject _setupP2Section;
        private Image[] _setupP2CarBgs;
        private Text _setupP2CarDescText;
        private GameObject _setupDisplaySection;
        private Image _setupDualMonBtnBg;
        private Image _setupSplitScrBtnBg;
        private Text _setupDisplayHintText;
        private RectTransform _setupLapsSectionRt;
        private RectTransform _setupControlsBoxRt;
        private Text _setupControlsBodyText;
        private RectTransform _setupCardRt;
        private Button[] _lapButtons;
        private Image[] _lapButtonBgs;
        private readonly int[] _lapOptions = { 1, 3, 5 };

        // Settings Modal Tabs (Tab 0: Garage & Settings | Tab 1: Customize Controls)
        private RectTransform _settingsCardRt;
        private Text _settingsTitleText;
        private GameObject _settingsGarageTab;
        private GameObject _settingsControlsTab;
        private Image _tabGarageBtnBg;
        private Image _tabControlsBtnBg;
        private bool _showingControlsTab;

        // Garage & Settings Tab (Per-Player Car + Per-Player Acceleration & Steering Tuning)
        private int _editingGaragePlayer = 1; // 1 = Single/P1, 2 = Multiplayer P2
        private GameObject _garageProfileRow;
        private RectTransform _garageBodyContainerRt;
        private GameObject _settingsDisplayModeBtnObj;
        private Image _garageProfileP1Bg;
        private Image _garageProfileP2Bg;
        private Image[] _settingsTrackBgs;
        private Slider _accelSensSlider;
        private Text _accelSensTitleText;
        private Text _accelSensValueText;
        private Slider _steerSensSlider;
        private Text _steerSensTitleText;
        private Text _steerSensValueText;
        private bool _suppressSliderCallback;
        private Text _soundToggleText;
        private bool _soundEnabled = true;
        private int _previewCarId = 0;
        private Image[] _carTabBgs;
        private Text _carTitleText;
        private Text _carSpecsText;
        private Text _carTaglineText;
        private Image[] _carStatFills;
        private Text _applyCarBtnText;
        private Image _applyCarBtnBg;
        private Text _settingsDisplayToggleText;
        private Text _graphicsQualityText;
        private Image _graphicsQualityBg;
        private Text _fpsLimitText;

        // Customizable Controls Tab
        private int _editingPlayerProfile = 1; // 1 = Single/P1, 2 = Multiplayer P2
        private GameObject _ctrlProfileRow;
        private RectTransform _ctrlBodyContainerRt;
        private RectTransform _resetCurProfileKeysBtnRt;
        private Text _resetCurProfileKeysText;
        private GameObject _resetAllKeysBtnObj;
        private Text _keyConflictNoteText;
        private Image _ctrlProfileP1Bg;
        private Image _ctrlProfileP2Bg;
        private Text _ctrlHintBannerText;
        private Text[] _keyBindButtonTexts;
        private Image[] _keyBindButtonBgs;
        private int _listeningActionIdx = -1;

        // Finish Screen (Display 1)
        private Text _finishHeadline;
        private Text _finishBestLap;
        private Text[] _resultRows;
        private Image[] _resultSwatches;

        public void Initialize(RaceManager raceManager)
        {
            _race = raceManager;
            _previewCarId = _race.SelectedPlayerCarId;
            ControlBindings.EnsureLoaded();
            LoadFonts();
            BuildProceduralSprites();
            EnsureEventSystem();
            BuildCanvases();

            _race.OnStateChanged += HandleStateChanged;
            _race.OnCarsRespawned += HandleCarsRespawned;
            _race.OnTrackChanged += HandleTrackChanged;
            _race.OnGameModeChanged += HandleGameModeChanged;
            ControlBindings.OnBindingsChanged += HandleBindingsChanged;

            RefreshAllTrackRadars();
            RebuildAllRadarDots();
            ApplyMultiplayerHudLayouts();
            HandleStateChanged(_race.State);
        }

        private void OnDestroy()
        {
            if (_race != null)
            {
                _race.OnStateChanged -= HandleStateChanged;
                _race.OnCarsRespawned -= HandleCarsRespawned;
                _race.OnTrackChanged -= HandleTrackChanged;
                _race.OnGameModeChanged -= HandleGameModeChanged;
            }
            ControlBindings.OnBindingsChanged -= HandleBindingsChanged;
        }

        private void HandleCarsRespawned()
        {
            RebuildAllRadarDots();
            UpdateSetupCarVisuals();
            UpdateSetupP2CarVisuals();
            UpdateStandbyDisplay2Text();
        }

        private void HandleTrackChanged()
        {
            RefreshAllTrackRadars();
            UpdateTrackSelectorVisuals();
        }

        private void HandleGameModeChanged()
        {
            ApplyMultiplayerHudLayouts();
            RefreshSetupScreenLayout();
            RefreshSettingsModeVisibility();
            UpdateDisplayModeVisuals();
            UpdateStandbyDisplay2Text();
            HandleStateChanged(_race.State);
        }

        private void HandleBindingsChanged()
        {
            RefreshKeybindButtonsUI();
            UpdateControlsSummaryText();
        }

        private void LoadFonts()
        {
            try
            {
                _font = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial" }, 32);
                _boldFont = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI Semibold", "Segoe UI Bold", "Arial Bold", "Segoe UI" }, 40);
            }
            catch
            {
                _font = null;
                _boldFont = null;
            }

            if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (_boldFont == null) _boldFont = _font;
        }

        private void BuildProceduralSprites()
        {
            _sprites = new HudSpritePack
            {
                CircleDisc = CreateCircleDiscSprite(256),
                RadarRing = CreateGlowingRingSprite(256),
                Beacon = CreateBeaconDotSprite(64),
                GlowLine = CreateHorizontalGlowLineSprite(128, 8),
                TachSegment = CreateCurvedArcSegmentSprite(256, 6.8f, 0.72f, 0.93f, false),
                TachGlow = CreateCurvedArcSegmentSprite(256, 8.8f, 0.65f, 0.99f, true),
                InnerArc = CreateInnerArcRingSprite(256, 108f, 0.645f, 0.685f),
                GearIcon = CreateGearIconSprite(128),
                PlayerArrow = CreatePlayerArrowSprite(128),
                RivalMarker = CreateRivalMarkerSprite(64)
            };
        }

        private static void EnsureEventSystem()
        {
            var es = FindAnyObjectByType<EventSystem>();
            if (es == null)
            {
                var go = new GameObject("EventSystem");
                es = go.AddComponent<EventSystem>();
            }

            var oldModule = es.GetComponent<StandaloneInputModule>();
            if (oldModule != null) Destroy(oldModule);

            if (es.GetComponent<InputSystemUIInputModule>() == null)
            {
                es.gameObject.AddComponent<InputSystemUIInputModule>();
            }
        }

        private Canvas CreateDisplayCanvas(string canvasName, int targetDisplay, int sortingOrder)
        {
            var canvasGo = new GameObject(canvasName);
            canvasGo.transform.SetParent(transform, false);

            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.targetDisplay = targetDisplay;
            canvas.sortingOrder = sortingOrder;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            canvasGo.AddComponent<GraphicRaycaster>();
            return canvas;
        }

        private void BuildCanvases()
        {
            // --- DISPLAY 1 CANVAS (Monitor 1: P1 HUD + Menus + Split-Screen P2 HUD when fallback active) ---
            _canvas1 = CreateDisplayCanvas("RaceHUD_Canvas_Display1", 0, 10);

            _p1HudView = new PlayerHudView(
                _race, 1, _canvas1.transform, _font, _boldFont, _sprites,
                showSettingsButton: true, onSettingsClick: () => OpenSettingsFromGameplay());

            _p2SplitHudView = new PlayerHudView(
                _race, 2, _canvas1.transform, _font, _boldFont, _sprites,
                showSettingsButton: false, onSettingsClick: null);
            _p2SplitHudView.SetActive(false);

            // Thin glowing vertical center divider for Split-Screen fallback mode
            _splitDivider = CreatePanel("SplitScreenDivider", _canvas1.transform,
                new Color(0.24f, 0.80f, 1f, 0.75f),
                new Vector2(0.5f, 0f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(4f, 0f));
            _splitDivider.SetActive(false);

            BuildTitlePanel(_canvas1.transform);
            BuildPausePanel(_canvas1.transform);
            BuildFinishPanel(_canvas1.transform);

            // --- DISPLAY 2 CANVAS (Monitor 2: Dedicated Full-Screen Player 2 HUD + Standby + Results) ---
            _canvas2 = CreateDisplayCanvas("RaceHUD_Canvas_Display2", 1, 10);

            _p2DualHudView = new PlayerHudView(
                _race, 2, _canvas2.transform, _font, _boldFont, _sprites,
                showSettingsButton: false, onSettingsClick: null);
            _p2DualHudView.SetViewportLayout(0f, 1f, compactSplitScale: false, showPlayerTag: true);
            _p2DualHudView.SetActive(false);

            BuildDisplay2Overlays(_canvas2.transform);
        }

        private void OpenSettingsFromGameplay()
        {
            SetSettingsTab(false);
            _race.TogglePause();
        }

        private void OpenSettingsToControlsTab()
        {
            SetSettingsTab(true);
            _editingPlayerProfile = _race.IsMultiplayer ? 2 : 1;
            RefreshKeybindButtonsUI();
            if (_race.State != RaceState.Paused) _race.TogglePause();
        }

        private void ApplyMultiplayerHudLayouts()
        {
            bool mp = _race != null && _race.IsMultiplayer;
            bool dual = _race != null && _race.IsDualMonitorActive;
            bool split = mp && !dual;

            if (_p1HudView != null)
            {
                if (split)
                    _p1HudView.SetViewportLayout(0f, 0.5f, compactSplitScale: true, showPlayerTag: true);
                else
                    _p1HudView.SetViewportLayout(0f, 1f, compactSplitScale: false, showPlayerTag: mp);
            }

            if (_p2SplitHudView != null)
            {
                _p2SplitHudView.SetViewportLayout(0.5f, 1f, compactSplitScale: true, showPlayerTag: true);
            }

            if (_p2DualHudView != null)
            {
                _p2DualHudView.SetViewportLayout(0f, 1f, compactSplitScale: false, showPlayerTag: true);
            }

            if (_splitDivider != null)
            {
                bool racingState = _race != null && (_race.State == RaceState.Countdown || _race.State == RaceState.Racing);
                _splitDivider.SetActive(split && racingState);
            }
        }

        // ==================== DISPLAY 2 OVERLAYS (MONITOR 2 STANDBY & FINISH) ====================

        private void BuildDisplay2Overlays(Transform parent)
        {
            // Standby / Menu Screen for Monitor 2 while menus are open on Monitor 1
            _p2StandbyOverlay = CreatePanel("P2StandbyOverlay", parent, new Color(0.03f, 0.05f, 0.10f, 0.55f),
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            var card = CreateGlassCard("P2StandbyCard", _p2StandbyOverlay.transform,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(620f, 240f));
            AddAccentStrip(card.transform, new Color(0.14f, 0.78f, 1f), true);

            CreateText("P2StandbyTitle", card.transform, "PLAYER 2  •  MONITOR 2", 40, _boldFont,
                new Color(0.28f, 0.90f, 1f), TextAnchor.MiddleCenter,
                new Vector2(0f, -34f), new Vector2(580f, 52f), new Vector2(0.5f, 1f));

            _p2StandbySubText = CreateText("P2StandbySub", card.transform,
                "READY FOR MULTIPLAYER RACE", 20, _font, new Color(0.86f, 0.92f, 0.98f),
                TextAnchor.MiddleCenter, new Vector2(0f, -108f), new Vector2(560f, 88f), new Vector2(0.5f, 1f));

            // Finish Results Mirror on Monitor 2
            _p2FinishOverlay = CreatePanel("P2FinishOverlay", parent, new Color(0.03f, 0.05f, 0.09f, 0.68f),
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            var fCard = CreateGlassCard("P2FinishCard", _p2FinishOverlay.transform,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(650f, 630f));
            AddAccentStrip(fCard.transform, new Color(0.18f, 0.84f, 1f), true);

            _p2FinishHeadline = CreateText("P2FinishHeadline", fCard.transform, "PLAYER 2 FINISHED!", 44, _boldFont,
                new Color(0.32f, 0.94f, 1f), TextAnchor.MiddleCenter,
                new Vector2(0f, -22f), new Vector2(590f, 60f), new Vector2(0.5f, 1f));

            _p2FinishBestLap = CreateText("P2FinishBestLap", fCard.transform, "P2 BEST LAP: --:--.--", 20, _font,
                new Color(0.75f, 0.92f, 1f), TextAnchor.MiddleCenter,
                new Vector2(0f, -82f), new Vector2(540f, 30f), new Vector2(0.5f, 1f));

            int maxRows = 11;
            _p2ResultRows = new Text[maxRows];
            _p2ResultSwatches = new Image[maxRows];
            for (int i = 0; i < maxRows; i++)
            {
                float y = -124f - i * 40f;
                var rowBg = CreatePanel($"P2ResultRow_{i}", fCard.transform, new Color(0.09f, 0.12f, 0.18f, 0.88f),
                    new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                    new Vector2(0f, y), new Vector2(575f, 35f));

                var sw = CreatePanel($"P2Swatch_{i}", rowBg.transform, Color.white,
                    new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                    new Vector2(12f, 0f), new Vector2(10f, 22f));
                _p2ResultSwatches[i] = sw.GetComponent<Image>();

                _p2ResultRows[i] = CreateText($"P2RowText_{i}", rowBg.transform, "", 19, _boldFont, Color.white,
                    TextAnchor.MiddleLeft, new Vector2(34f, 0f), new Vector2(528f, 32f), new Vector2(0f, 0.5f));
            }

            CreateText("P2FinishNote", fCard.transform, "USE MONITOR 1 TO RACE AGAIN OR RETURN TO MENU", 15, _boldFont,
                new Color(0.62f, 0.78f, 0.92f), TextAnchor.MiddleCenter,
                new Vector2(0f, 28f), new Vector2(580f, 28f), new Vector2(0.5f, 0f));

            _p2StandbyOverlay.SetActive(false);
            _p2FinishOverlay.SetActive(false);
        }

        private void UpdateStandbyDisplay2Text()
        {
            if (_p2StandbySubText == null || _race == null) return;
            if (!_race.IsMultiplayer)
            {
                _p2StandbySubText.text = "SINGLE PLAYER MODE ACTIVE ON MONITOR 1\nSELECT MULTIPLAYER TO RACE ON BOTH MONITORS";
                return;
            }
            string p2Car = (_race.CarCatalog != null && _race.SelectedPlayer2CarId < _race.CarCatalog.Length)
                ? _race.CarCatalog[_race.SelectedPlayer2CarId].FullTitle
                : "BMW";
            _p2StandbySubText.text = $"CAR: {p2Car}\n{ControlBindings.GetShortSummary(2)}";
        }

        // ==================== RADAR TRACK TEXTURE (SHARED ACROSS ALL HUD VIEWS) ====================

        private void RefreshAllTrackRadars()
        {
            int trackId = _race != null ? _race.SelectedTrackId : 0;
            if (_radarCache.TryGetValue(trackId, out var cached) && cached.Texture != null)
            {
                _radarTrackTex = cached.Texture;
                _mapMin = cached.MapMin;
                _mapSize = cached.MapSize;
                _radarMapSizePx = cached.RadarMapSizePx;
            }
            else
            {
                _radarTrackTex = RenderRadarTrackTextureFast();
                _radarCache[trackId] = new CachedRadarData
                {
                    Texture = _radarTrackTex,
                    MapMin = _mapMin,
                    MapSize = _mapSize,
                    RadarMapSizePx = _radarMapSizePx
                };
            }

            _p1HudView?.RefreshTrackTexture(_radarTrackTex, _mapMin, _mapSize, _radarMapSizePx);
            _p2SplitHudView?.RefreshTrackTexture(_radarTrackTex, _mapMin, _mapSize, _radarMapSizePx);
            _p2DualHudView?.RefreshTrackTexture(_radarTrackTex, _mapMin, _mapSize, _radarMapSizePx);
        }

        private void RebuildAllRadarDots()
        {
            _p1HudView?.RebuildRadarDots();
            _p2SplitHudView?.RebuildRadarDots();
            _p2DualHudView?.RebuildRadarDots();
        }

        private Texture2D RenderRadarTrackTextureFast()
        {
            int size = 512;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            var pixels = new Color32[size * size];

            var samples = _race.Spline.Samples;
            float minX = float.MaxValue, maxX = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;

            for (int i = 0; i < samples.Length; i++)
            {
                Vector3 p = samples[i].Position;
                if (p.x < minX) minX = p.x;
                if (p.x > maxX) maxX = p.x;
                if (p.z < minZ) minZ = p.z;
                if (p.z > maxZ) maxZ = p.z;
            }

            float pad = 64f;
            float span = Mathf.Max(maxX - minX, maxZ - minZ) + pad * 2f;
            float cx = (minX + maxX) * 0.5f;
            float cz = (minZ + maxZ) * 0.5f;

            _mapMin = new Vector2(cx - span * 0.5f, cz - span * 0.5f);
            _mapSize = new Vector2(span, span);
            _radarMapSizePx = Mathf.Clamp(span * 1.15f, 560f, 1280f);

            Color32 glowCol = new Color32(72, 166, 255, 88);
            Color32 coreCol = new Color32(220, 240, 255, 242);
            Color32 startCol = new Color32(255, 72, 82, 255);

            for (int pass = 0; pass < 2; pass++)
            {
                int radius = (pass == 0) ? 5 : 2;
                Color32 col = (pass == 0) ? glowCol : coreCol;

                for (int i = 0; i < samples.Length; i++)
                {
                    Vector2 uv = WorldToMapUV(samples[i].Position);
                    int px = Mathf.RoundToInt(uv.x * (size - 1));
                    int py = Mathf.RoundToInt(uv.y * (size - 1));
                    DrawCircleFast(pixels, size, px, py, radius, col);
                }
            }

            Vector2 startUV = WorldToMapUV(samples[0].Position);
            DrawCircleFast(pixels, size, Mathf.RoundToInt(startUV.x * (size - 1)), Mathf.RoundToInt(startUV.y * (size - 1)),
                5, startCol);

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private Vector2 WorldToMapUV(Vector3 worldPos)
        {
            float u = Mathf.Clamp01((worldPos.x - _mapMin.x) / Mathf.Max(1f, _mapSize.x));
            float v = Mathf.Clamp01((worldPos.z - _mapMin.y) / Mathf.Max(1f, _mapSize.y));
            return new Vector2(u, v);
        }

        private static void DrawCircleFast(Color32[] pixels, int size, int cx, int cy, int r, Color32 col)
        {
            int r2 = r * r;
            for (int dy = -r; dy <= r; dy++)
            {
                int y = cy + dy;
                if (y < 0 || y >= size) continue;
                int rowOff = y * size;
                for (int dx = -r; dx <= r; dx++)
                {
                    int x = cx + dx;
                    if (x < 0 || x >= size) continue;
                    if (dx * dx + dy * dy <= r2)
                    {
                        int idx = rowOff + x;
                        if (col.a > pixels[idx].a) pixels[idx] = col;
                    }
                }
            }
        }

        // ==================== TITLE MENU (LANDING: PLAY + MULTIPLAYER -> SETUP SCREEN) ====================

        private void BuildTitlePanel(Transform parent)
        {
            _titlePanel = CreatePanel("TitleOverlay", parent, new Color(0.04f, 0.06f, 0.11f, 0.38f),
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            // --- STEP 1: LANDING SCREEN (Choose Single Player PLAY or MULTIPLAYER first!) ---
            _landingCard = CreateGlassCard("LandingCard", _titlePanel.transform,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(680f, 304f));

            AddAccentStrip(_landingCard.transform, new Color(0.92f, 0.16f, 0.22f), true);

            CreateText("LandingTitle", _landingCard.transform, "TURBO APEX", 72, _boldFont, Color.white,
                TextAnchor.MiddleCenter, new Vector2(0f, -32f), new Vector2(620f, 84f), new Vector2(0.5f, 1f));

            CreateText("LandingSubtitle", _landingCard.transform, "3D ARCADE CIRCUIT RACING  •  1P & DUAL-MONITOR 2P", 18, _boldFont,
                new Color(0.18f, 0.86f, 1f), TextAnchor.MiddleCenter,
                new Vector2(0f, -110f), new Vector2(620f, 28f), new Vector2(0.5f, 1f));

            // PLAY (Single Player) + MULTIPLAYER (Dual-Monitor 2P) side by side!
            CreateButton("PlayLandingBtn", _landingCard.transform, "PLAY",
                new Vector2(0.5f, 0f), new Vector2(-150f, 76f), new Vector2(280f, 74f),
                new Color(0.92f, 0.16f, 0.22f), 30, () =>
                {
                    _race.SetGameMode(false);
                    SetTitleMenuView(true);
                });

            CreateButton("MultiplayerLandingBtn", _landingCard.transform, "MULTIPLAYER",
                new Vector2(0.5f, 0f), new Vector2(150f, 76f), new Vector2(280f, 74f),
                new Color(0.08f, 0.58f, 0.88f), 28, () =>
                {
                    _race.SetGameMode(true);
                    SetTitleMenuView(true);
                });

            // --- STEP 2: RACE SETUP SCREEN (Map, P1 Car, optional P2 Car & Screen Mode, Laps -> START GAME) ---
            _setupCard = CreateGlassCard("RaceSetupCard", _titlePanel.transform,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(820f, 720f));
            _setupCardRt = _setupCard.GetComponent<RectTransform>();

            AddAccentStrip(_setupCard.transform, new Color(0.18f, 0.80f, 1f), true);

            _setupTitleText = CreateText("SetupTitle", _setupCard.transform, "RACE SETUP", 40, _boldFont, Color.white,
                TextAnchor.MiddleCenter, new Vector2(0f, -16f), new Vector2(720f, 48f), new Vector2(0.5f, 1f));

            _setupSubText = CreateText("SetupSub", _setupCard.transform, "CHOOSE YOUR MAP, CAR & LAPS BEFORE STARTING", 15, _boldFont,
                new Color(0.32f, 0.86f, 1f), TextAnchor.MiddleCenter,
                new Vector2(0f, -62f), new Vector2(720f, 22f), new Vector2(0.5f, 1f));

            // 1. SELECT MAP (3 Tracks)
            CreateText("TrackHeader", _setupCard.transform, "1. SELECT MAP", 15, _boldFont, new Color(0.76f, 0.82f, 0.90f),
                TextAnchor.MiddleCenter, new Vector2(0f, -92f), new Vector2(360f, 22f), new Vector2(0.5f, 1f));

            var tracks = _race.TrackCatalog;
            int trackCount = tracks != null ? tracks.Length : 0;
            _titleTrackBgs = new Image[trackCount];
            float tRowW = 736f;
            float tGap = 14f;
            float tBtnW = (tRowW - tGap * Mathf.Max(0, trackCount - 1)) / Mathf.Max(1, trackCount);
            float tStartX = -tRowW * 0.5f + tBtnW * 0.5f;
            for (int i = 0; i < trackCount; i++)
            {
                int trackId = i;
                float x = tStartX + i * (tBtnW + tGap);
                var btn = CreateButton($"TitleTrackBtn_{i}", _setupCard.transform, tracks[i].ShortName,
                    new Vector2(0.5f, 1f), new Vector2(x, -138f), new Vector2(tBtnW, 44f),
                    new Color(0.18f, 0.22f, 0.30f), 17, () => _race.SelectTrack(trackId, false));
                _titleTrackBgs[i] = btn.GetComponent<Image>();
            }

            _titleTrackDescText = CreateText("TrackDesc", _setupCard.transform, "", 14, _font,
                new Color(0.68f, 0.88f, 1f), TextAnchor.MiddleCenter,
                new Vector2(0f, -168f), new Vector2(740f, 22f), new Vector2(0.5f, 1f));

            // 2. SELECT PLAYER 1 CAR
            _setupP1CarHeader = CreateText("CarHeader", _setupCard.transform, "2. SELECT CAR", 15, _boldFont, new Color(0.76f, 0.82f, 0.90f),
                TextAnchor.MiddleCenter, new Vector2(0f, -200f), new Vector2(460f, 22f), new Vector2(0.5f, 1f));

            var cars = _race.CarCatalog;
            int carCount = cars != null ? cars.Length : 0;
            _setupCarBgs = new Image[carCount];
            float cRowW = 736f;
            float cGap = carCount > 4 ? 8f : 12f;
            float cBtnW = (cRowW - cGap * Mathf.Max(0, carCount - 1)) / Mathf.Max(1, carCount);
            float cStartX = -cRowW * 0.5f + cBtnW * 0.5f;
            int setupCarFont = carCount > 4 ? 14 : 16;
            for (int i = 0; i < carCount; i++)
            {
                int carId = i;
                float x = cStartX + i * (cBtnW + cGap);
                var btn = CreateButton($"SetupCarBtn_{i}", _setupCard.transform, cars[i].DisplayName,
                    new Vector2(0.5f, 1f), new Vector2(x, -246f), new Vector2(cBtnW, 44f),
                    new Color(0.18f, 0.22f, 0.30f), setupCarFont, () => SelectCarInSetup(carId));
                _setupCarBgs[i] = btn.GetComponent<Image>();
            }

            _setupCarDescText = CreateText("SetupCarDesc", _setupCard.transform, "", 14, _font,
                new Color(0.68f, 0.94f, 0.86f), TextAnchor.MiddleCenter,
                new Vector2(0f, -276f), new Vector2(740f, 22f), new Vector2(0.5f, 1f));

            // 2B. PLAYER 2 CAR SECTION (Multiplayer Only)
            _setupP2Section = CreateUIObject("SetupP2CarSection", _setupCard.transform);
            var p2Rt = _setupP2Section.GetComponent<RectTransform>();
            p2Rt.anchorMin = new Vector2(0.5f, 1f);
            p2Rt.anchorMax = new Vector2(0.5f, 1f);
            p2Rt.pivot = new Vector2(0.5f, 1f);
            p2Rt.anchoredPosition = new Vector2(0f, -308f);
            p2Rt.sizeDelta = new Vector2(740f, 100f);

            CreateText("P2CarHeader", _setupP2Section.transform, "3. PLAYER 2 CAR (MONITOR 2)", 15, _boldFont,
                new Color(0.32f, 0.88f, 1f), TextAnchor.MiddleCenter,
                new Vector2(0f, 0f), new Vector2(460f, 22f), new Vector2(0.5f, 1f));

            _setupP2CarBgs = new Image[carCount];
            for (int i = 0; i < carCount; i++)
            {
                int carId = i;
                float x = cStartX + i * (cBtnW + cGap);
                var btn = CreateButton($"SetupP2CarBtn_{i}", _setupP2Section.transform, cars[i].DisplayName,
                    new Vector2(0.5f, 1f), new Vector2(x, -46f), new Vector2(cBtnW, 44f),
                    new Color(0.18f, 0.22f, 0.30f), setupCarFont, () => SelectP2CarInSetup(carId));
                _setupP2CarBgs[i] = btn.GetComponent<Image>();
            }

            _setupP2CarDescText = CreateText("SetupP2CarDesc", _setupP2Section.transform, "", 14, _font,
                new Color(0.62f, 0.88f, 1f), TextAnchor.MiddleCenter,
                new Vector2(0f, -76f), new Vector2(740f, 22f), new Vector2(0.5f, 1f));

            // 2C. DISPLAY MODE SECTION (Multiplayer Only: Dual Monitor vs Split Screen)
            _setupDisplaySection = CreateUIObject("SetupDisplaySection", _setupCard.transform);
            var dispRt = _setupDisplaySection.GetComponent<RectTransform>();
            dispRt.anchorMin = new Vector2(0.5f, 1f);
            dispRt.anchorMax = new Vector2(0.5f, 1f);
            dispRt.pivot = new Vector2(0.5f, 1f);
            dispRt.anchoredPosition = new Vector2(0f, -414f);
            dispRt.sizeDelta = new Vector2(740f, 94f);

            CreateText("DisplayHeader", _setupDisplaySection.transform, "4. MONITOR LAYOUT", 15, _boldFont,
                new Color(0.76f, 0.82f, 0.90f), TextAnchor.MiddleCenter,
                new Vector2(0f, 0f), new Vector2(420f, 22f), new Vector2(0.5f, 1f));

            var dualBtn = CreateButton("DualMonBtn", _setupDisplaySection.transform, "DUAL MONITOR (SCREEN 1 & 2)",
                new Vector2(0.5f, 1f), new Vector2(-186f, -44f), new Vector2(360f, 40f),
                new Color(0.08f, 0.68f, 0.88f), 15, () => _race.SetDualMonitorPreference(true));
            _setupDualMonBtnBg = dualBtn.GetComponent<Image>();

            var splitBtn = CreateButton("SplitScrBtn", _setupDisplaySection.transform, "SPLIT SCREEN (1 MONITOR)",
                new Vector2(0.5f, 1f), new Vector2(186f, -44f), new Vector2(360f, 40f),
                new Color(0.18f, 0.22f, 0.30f), 15, () => _race.SetDualMonitorPreference(false));
            _setupSplitScrBtnBg = splitBtn.GetComponent<Image>();

            _setupDisplayHintText = CreateText("DisplayHint", _setupDisplaySection.transform, "", 13, _font,
                new Color(0.68f, 0.86f, 1f), TextAnchor.MiddleCenter,
                new Vector2(0f, -72f), new Vector2(740f, 20f), new Vector2(0.5f, 1f));

            // LAPS SECTION (repositioned dynamically for Single vs Multiplayer!)
            var lapsContainer = CreateUIObject("SetupLapsSection", _setupCard.transform);
            _setupLapsSectionRt = lapsContainer.GetComponent<RectTransform>();
            _setupLapsSectionRt.anchorMin = new Vector2(0.5f, 1f);
            _setupLapsSectionRt.anchorMax = new Vector2(0.5f, 1f);
            _setupLapsSectionRt.pivot = new Vector2(0.5f, 1f);
            _setupLapsSectionRt.anchoredPosition = new Vector2(0f, -318f);
            _setupLapsSectionRt.sizeDelta = new Vector2(740f, 76f);

            CreateText("LapsHeader", lapsContainer.transform, "SELECT LAPS", 15, _boldFont, new Color(0.76f, 0.82f, 0.90f),
                TextAnchor.MiddleCenter, new Vector2(0f, 0f), new Vector2(300f, 22f), new Vector2(0.5f, 1f));

            _lapButtons = new Button[_lapOptions.Length];
            _lapButtonBgs = new Image[_lapOptions.Length];
            for (int i = 0; i < _lapOptions.Length; i++)
            {
                int laps = _lapOptions[i];
                float x = (i - 1) * 164f;
                var btn = CreateButton($"LapBtn_{laps}", lapsContainer.transform, $"{laps} {(laps == 1 ? "LAP" : "LAPS")}",
                    new Vector2(0.5f, 1f), new Vector2(x, -46f), new Vector2(146f, 42f),
                    new Color(0.18f, 0.22f, 0.30f), 18, () => SelectLaps(laps));
                _lapButtons[i] = btn;
                _lapButtonBgs[i] = btn.GetComponent<Image>();
            }
            UpdateLapButtonVisuals();

            // LIVE CONTROLS SUMMARY BOX
            var ctrlBox = CreatePanel("ControlsBox", _setupCard.transform, new Color(0.05f, 0.07f, 0.12f, 0.76f),
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -412f), new Vector2(736f, 92f));
            _setupControlsBoxRt = ctrlBox.GetComponent<RectTransform>();

            _setupControlsBodyText = CreateText("ControlsBody", ctrlBox.transform, "", 15, _font,
                new Color(0.88f, 0.92f, 0.98f), TextAnchor.MiddleCenter,
                Vector2.zero, new Vector2(716f, 84f), new Vector2(0.5f, 0.5f));

            // Bottom Action Row: BACK + SETTINGS & KEYS + START GAME
            CreateButton("SetupBackBtn", _setupCard.transform, "BACK",
                new Vector2(0.5f, 0f), new Vector2(-276f, 52f), new Vector2(160f, 56f),
                new Color(0.22f, 0.26f, 0.34f), 19, () => SetTitleMenuView(false));

            CreateButton("SetupKeysBtn", _setupCard.transform, "SETTINGS & KEYS",
                new Vector2(0.5f, 0f), new Vector2(-72f, 52f), new Vector2(216f, 56f),
                new Color(0.16f, 0.36f, 0.56f), 18, () => OpenSettingsFromGameplay());

            CreateButton("StartRaceBtn", _setupCard.transform, "START GAME",
                new Vector2(0.5f, 0f), new Vector2(204f, 52f), new Vector2(304f, 62f),
                new Color(0.92f, 0.16f, 0.22f), 26, () => _race.StartNewRace());

            UpdateTrackSelectorVisuals();
            UpdateSetupCarVisuals();
            UpdateSetupP2CarVisuals();
            RefreshSetupScreenLayout();
            UpdateDisplayModeVisuals();
            UpdateControlsSummaryText();
            SetTitleMenuView(false);
        }

        private void RefreshSetupScreenLayout()
        {
            if (_setupCardRt == null || _race == null) return;
            bool mp = _race.IsMultiplayer;

            if (_setupTitleText != null)
                _setupTitleText.text = mp ? "MULTIPLAYER SETUP  (2 PLAYERS)" : "SINGLE PLAYER SETUP";
            if (_setupSubText != null)
                _setupSubText.text = mp
                    ? "MONITOR 1 = PLAYER 1  •  MONITOR 2 = PLAYER 2"
                    : "CHOOSE YOUR MAP, CAR & LAPS BEFORE STARTING";
            if (_setupP1CarHeader != null)
                _setupP1CarHeader.text = mp ? "2. PLAYER 1 CAR (MONITOR 1)" : "2. SELECT CAR";

            if (_setupP2Section != null) _setupP2Section.SetActive(mp);
            if (_setupDisplaySection != null) _setupDisplaySection.SetActive(mp);

            if (mp)
            {
                _setupCardRt.sizeDelta = new Vector2(820f, 820f);
                if (_setupLapsSectionRt != null) _setupLapsSectionRt.anchoredPosition = new Vector2(0f, -514f);
                if (_setupControlsBoxRt != null) _setupControlsBoxRt.anchoredPosition = new Vector2(0f, -598f);
            }
            else
            {
                _setupCardRt.sizeDelta = new Vector2(820f, 650f);
                if (_setupLapsSectionRt != null) _setupLapsSectionRt.anchoredPosition = new Vector2(0f, -314f);
                if (_setupControlsBoxRt != null) _setupControlsBoxRt.anchoredPosition = new Vector2(0f, -406f);
            }

            UpdateControlsSummaryText();
        }

        private void UpdateDisplayModeVisuals()
        {
            if (_race == null) return;
            bool dual = _race.PreferDualMonitor;

            if (_setupDualMonBtnBg != null)
                _setupDualMonBtnBg.color = dual ? new Color(0.08f, 0.68f, 0.88f) : new Color(0.18f, 0.22f, 0.30f);
            if (_setupSplitScrBtnBg != null)
                _setupSplitScrBtnBg.color = !dual ? new Color(0.08f, 0.68f, 0.88f) : new Color(0.18f, 0.22f, 0.30f);

            if (_setupDisplayHintText != null)
            {
                if (!dual)
                    _setupDisplayHintText.text = "Split-Screen: Player 1 on Left half, Player 2 on Right half.";
                else if (Display.displays.Length > 1)
                    _setupDisplayHintText.text = $"{Display.displays.Length} Monitors detected — Monitor 1 = Player 1, Monitor 2 = Player 2 (Full Screen!).";
                else if (Application.isEditor)
                    _setupDisplayHintText.text = "Unity Editor: Open a 2nd Game tab set to Display 2 on Monitor 2 (auto in PC Build), or choose Split Screen.";
                else
                    _setupDisplayHintText.text = "Only 1 monitor detected — will automatically use Split-Screen until a 2nd monitor is connected.";
            }

            if (_settingsDisplayToggleText != null)
            {
                _settingsDisplayToggleText.text = dual ? "2P SCREEN: DUAL MONITOR" : "2P SCREEN: SPLIT SCREEN";
            }
        }

        private void UpdateControlsSummaryText()
        {
            if (_setupControlsBodyText == null || _race == null) return;
            if (_race.IsMultiplayer)
            {
                _setupControlsBodyText.text =
                    $"PLAYER 1:  {ControlBindings.GetShortSummary(1)}\n" +
                    $"PLAYER 2:  {ControlBindings.GetShortSummary(2)}\n" +
                    "(Click SETTINGS & KEYS below to customize Player 1 & Player 2 cars, tuning & keys)";
            }
            else
            {
                _setupControlsBodyText.text =
                    $"CONTROLS:  {ControlBindings.GetShortSummary(1)}\n" +
                    "ALT + Mouse  -  Free-Look Cam    |    Arrow keys also work by default in Single Player\n" +
                    "(Click SETTINGS & KEYS below to customize acceleration, steering sensitivity & keys)";
            }
        }

        private void SetTitleMenuView(bool showSetup)
        {
            _inSetupMenu = showSetup;
            if (_landingCard != null) _landingCard.SetActive(!showSetup);
            if (_setupCard != null) _setupCard.SetActive(showSetup);
            if (showSetup)
            {
                RefreshSetupScreenLayout();
                UpdateTrackSelectorVisuals();
                UpdateSetupCarVisuals();
                UpdateSetupP2CarVisuals();
                UpdateDisplayModeVisuals();
                UpdateControlsSummaryText();
            }
        }

        private void SelectCarInSetup(int carId)
        {
            if (_race == null) return;
            if (carId != _race.SelectedPlayerCarId)
                _race.SelectPlayerCar(carId, false);
            UpdateSetupCarVisuals();
        }

        private void SelectP2CarInSetup(int carId)
        {
            if (_race == null) return;
            if (carId != _race.SelectedPlayer2CarId)
                _race.SelectPlayer2Car(carId, false);
            UpdateSetupP2CarVisuals();
        }

        private void UpdateSetupCarVisuals()
        {
            var cars = _race != null ? _race.CarCatalog : null;
            if (cars == null) return;

            if (_setupCarBgs != null)
            {
                for (int i = 0; i < _setupCarBgs.Length && i < cars.Length; i++)
                {
                    bool active = (_race.SelectedPlayerCarId == i);
                    _setupCarBgs[i].color = active ? new Color(0.08f, 0.68f, 0.88f) : new Color(0.18f, 0.22f, 0.30f);
                }
            }

            if (_setupCarDescText != null && _race.SelectedPlayerCarId < cars.Length)
            {
                var spec = cars[_race.SelectedPlayerCarId];
                _setupCarDescText.text = $"{spec.FullTitle}  •  {spec.Horsepower} HP  •  {spec.TopSpeedKmh:0} KM/H  —  {spec.Tagline}";
            }
        }

        private void UpdateSetupP2CarVisuals()
        {
            var cars = _race != null ? _race.CarCatalog : null;
            if (cars == null) return;

            if (_setupP2CarBgs != null)
            {
                for (int i = 0; i < _setupP2CarBgs.Length && i < cars.Length; i++)
                {
                    bool active = (_race.SelectedPlayer2CarId == i);
                    _setupP2CarBgs[i].color = active ? new Color(0.14f, 0.74f, 0.95f) : new Color(0.18f, 0.22f, 0.30f);
                }
            }

            if (_setupP2CarDescText != null && _race.SelectedPlayer2CarId < cars.Length)
            {
                var spec = cars[_race.SelectedPlayer2CarId];
                _setupP2CarDescText.text = $"P2: {spec.FullTitle}  •  {spec.Horsepower} HP  •  {spec.TopSpeedKmh:0} KM/H";
            }
        }

        private void UpdateTrackSelectorVisuals()
        {
            var tracks = _race.TrackCatalog;
            if (tracks == null) return;

            if (_titleTrackBgs != null)
            {
                for (int i = 0; i < _titleTrackBgs.Length && i < tracks.Length; i++)
                {
                    bool active = (_race.SelectedTrackId == i);
                    _titleTrackBgs[i].color = active ? new Color(0.08f, 0.68f, 0.88f) : new Color(0.18f, 0.22f, 0.30f);
                }
            }

            if (_settingsTrackBgs != null)
            {
                for (int i = 0; i < _settingsTrackBgs.Length && i < tracks.Length; i++)
                {
                    bool active = (_race.SelectedTrackId == i);
                    _settingsTrackBgs[i].color = active ? new Color(0.08f, 0.68f, 0.88f) : new Color(0.18f, 0.22f, 0.30f);
                }
            }

            if (_titleTrackDescText != null && _race.SelectedTrackId < tracks.Length)
            {
                var cur = tracks[_race.SelectedTrackId];
                _titleTrackDescText.text = $"{cur.FullName}  —  {cur.Description}";
            }
        }

        private void SelectLaps(int laps)
        {
            _race.TotalLaps = laps;
            UpdateLapButtonVisuals();
        }

        private void UpdateLapButtonVisuals()
        {
            if (_lapButtonBgs == null) return;
            for (int i = 0; i < _lapOptions.Length; i++)
            {
                bool active = _race.TotalLaps == _lapOptions[i];
                _lapButtonBgs[i].color = active ? new Color(0.08f, 0.68f, 0.88f) : new Color(0.18f, 0.22f, 0.30f);
            }
        }

        // ==================== SETTINGS / GARAGE / CUSTOMIZE CONTROLS MODAL ====================

        private void BuildPausePanel(Transform parent)
        {
            _pausePanel = CreatePanel("SettingsOverlay", parent, new Color(0.03f, 0.05f, 0.09f, 0.82f),
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            var card = CreateGlassCard("SettingsCard", _pausePanel.transform,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(780f, 910f));
            _settingsCardRt = card.GetComponent<RectTransform>();

            AddAccentStrip(card.transform, new Color(0.24f, 0.72f, 1f), true);

            _settingsTitleText = CreateText("SettingsTitle", card.transform, "SINGLE PLAYER SETTINGS", 36, _boldFont, Color.white,
                TextAnchor.MiddleCenter, new Vector2(0f, -14f), new Vector2(720f, 42f), new Vector2(0.5f, 1f));

            // Top Tab Switcher: GARAGE & TUNING | CUSTOMIZE CONTROLS
            var gTabBtn = CreateButton("TabGarageBtn", card.transform, "GARAGE & TUNING",
                new Vector2(0.5f, 1f), new Vector2(-172f, -78f), new Vector2(332f, 40f),
                new Color(0.08f, 0.66f, 0.88f), 17, () => SetSettingsTab(false));
            _tabGarageBtnBg = gTabBtn.GetComponent<Image>();

            var cTabBtn = CreateButton("TabControlsBtn", card.transform, "CUSTOMIZE CONTROLS (KEYS)",
                new Vector2(0.5f, 1f), new Vector2(172f, -78f), new Vector2(332f, 40f),
                new Color(0.16f, 0.20f, 0.28f), 17, () => SetSettingsTab(true));
            _tabControlsBtnBg = cTabBtn.GetComponent<Image>();

            // --- TAB 1: PER-PLAYER GARAGE, TRACK, ACCELERATION & STEERING TUNING ---
            _settingsGarageTab = CreateUIObject("GarageTabContent", card.transform);
            StretchFull(_settingsGarageTab.GetComponent<RectTransform>());
            BuildGarageTabContent(_settingsGarageTab.transform);

            // --- TAB 2: CUSTOMIZABLE KEYBINDINGS (SINGLE / P1 & MULTIPLAYER P2) ---
            _settingsControlsTab = CreateUIObject("ControlsTabContent", card.transform);
            StretchFull(_settingsControlsTab.GetComponent<RectTransform>());
            BuildControlsTabContent(_settingsControlsTab.transform);

            // Bottom Persistent Action Row (Resume, Restart, Sound, Main Menu)
            CreateButton("ResumeBtn", card.transform, "RESUME / BACK",
                new Vector2(0.5f, 0f), new Vector2(-174f, 94f), new Vector2(334f, 44f),
                new Color(0.12f, 0.68f, 0.44f), 18, () =>
                {
                    CancelKeyListening();
                    _race.TogglePause();
                });

            CreateButton("RestartBtn", card.transform, "RESTART RACE",
                new Vector2(0.5f, 0f), new Vector2(174f, 94f), new Vector2(334f, 44f),
                new Color(0.90f, 0.22f, 0.24f), 18, () =>
                {
                    CancelKeyListening();
                    _race.StartNewRace();
                });

            var soundBtn = CreateButton("SoundToggleBtn", card.transform, "SOUND: ON",
                new Vector2(0.5f, 0f), new Vector2(-174f, 40f), new Vector2(334f, 42f),
                new Color(0.16f, 0.44f, 0.72f), 17, ToggleSound);
            _soundToggleText = soundBtn.GetComponentInChildren<Text>();

            CreateButton("MenuBtn", card.transform, "MAIN MENU",
                new Vector2(0.5f, 0f), new Vector2(174f, 40f), new Vector2(334f, 42f),
                new Color(0.24f, 0.28f, 0.36f), 17, () =>
                {
                    CancelKeyListening();
                    ReturnToLandingMenu();
                });

            SelectGaragePlayerProfile(1);
            UpdateTrackSelectorVisuals();
            RefreshSettingsModeVisibility();
            SetSettingsTab(false);
        }

        private void BuildGarageTabContent(Transform parent)
        {
            // Multiplayer-ONLY Per-Player Selector row (hidden in Single Player mode!)
            _garageProfileRow = CreateUIObject("GarageProfileRow", parent);
            StretchFull(_garageProfileRow.GetComponent<RectTransform>());

            var gp1Btn = CreateButton("GarageProfileP1Btn", _garageProfileRow.transform, "PLAYER 1  (MONITOR 1)",
                new Vector2(0.5f, 1f), new Vector2(-172f, -132f), new Vector2(332f, 38f),
                new Color(0.88f, 0.22f, 0.26f), 15, () => SelectGaragePlayerProfile(1));
            _garageProfileP1Bg = gp1Btn.GetComponent<Image>();

            var gp2Btn = CreateButton("GarageProfileP2Btn", _garageProfileRow.transform, "PLAYER 2  (MONITOR 2)",
                new Vector2(0.5f, 1f), new Vector2(172f, -132f), new Vector2(332f, 38f),
                new Color(0.16f, 0.20f, 0.28f), 15, () => SelectGaragePlayerProfile(2));
            _garageProfileP2Bg = gp2Btn.GetComponent<Image>();

            // Body container shifts smoothly upward when Single Player hides the P1/P2 selector row!
            var bodyObj = CreateUIObject("GarageBodyContainer", parent);
            _garageBodyContainerRt = bodyObj.GetComponent<RectTransform>();
            StretchFull(_garageBodyContainerRt);
            Transform bodyParent = bodyObj.transform;

            // Dynamic Car Selector Tabs (scales seamlessly for 4, 5, or more playable cars inside 676px!)
            var catalog = _race.CarCatalog;
            int carCount = catalog != null ? catalog.Length : 0;
            _carTabBgs = new Image[carCount];
            float rowWidth = 676f;
            float tabGap = carCount > 4 ? 8f : 12f;
            float tabW = (rowWidth - tabGap * Mathf.Max(0, carCount - 1)) / Mathf.Max(1, carCount);
            float startX = -rowWidth * 0.5f + tabW * 0.5f;
            int tabFont = carCount > 4 ? 13 : 15;

            for (int i = 0; i < carCount; i++)
            {
                int carId = i;
                float x = startX + i * (tabW + tabGap);
                var btn = CreateButton($"CarTab_{i}", bodyParent, catalog[i].DisplayName,
                    new Vector2(0.5f, 1f), new Vector2(x, -182f), new Vector2(tabW, 38f),
                    new Color(0.16f, 0.20f, 0.28f), tabFont, () => PreviewCarInSettings(carId));
                _carTabBgs[i] = btn.GetComponent<Image>();
            }

            // Car Spec Card
            var specBox = CreatePanel("CarSpecBox", bodyParent, new Color(0.05f, 0.08f, 0.14f, 0.88f),
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -210f), new Vector2(676f, 198f));
            AddOutline(specBox, new Color(0.32f, 0.68f, 1f, 0.28f), 1.5f);

            _carTitleText = CreateText("CarTitle", specBox.transform, "BMW M4 CSL", 24, _boldFont, Color.white,
                TextAnchor.MiddleLeft, new Vector2(20f, -10f), new Vector2(360f, 30f), new Vector2(0f, 1f));

            _carSpecsText = CreateText("CarSpecs", specBox.transform, "543 HP  •  1625 KG  •  307 KM/H", 15, _boldFont,
                new Color(0.42f, 0.88f, 1f), TextAnchor.MiddleRight,
                new Vector2(-20f, -13f), new Vector2(300f, 26f), new Vector2(1f, 1f));

            _carTaglineText = CreateText("CarTagline", specBox.transform, "", 14, _font,
                new Color(0.80f, 0.86f, 0.94f), TextAnchor.MiddleLeft,
                new Vector2(20f, -42f), new Vector2(630f, 22f), new Vector2(0f, 1f));

            string[] statLabels = { "TOP SPEED", "ACCELERATION", "BRAKING", "HANDLING" };
            Color[] statColors =
            {
                new Color(0.24f, 0.82f, 1.00f),
                new Color(0.24f, 0.94f, 0.58f),
                new Color(1.00f, 0.34f, 0.38f),
                new Color(1.00f, 0.78f, 0.22f)
            };
            _carStatFills = new Image[4];

            for (int s = 0; s < 4; s++)
            {
                float y = -74f - s * 30f;
                CreateText($"StatLbl_{s}", specBox.transform, statLabels[s], 13, _boldFont,
                    new Color(0.76f, 0.82f, 0.90f), TextAnchor.MiddleLeft,
                    new Vector2(22f, y), new Vector2(138f, 18f), new Vector2(0f, 1f));

                var barBg = CreatePanel($"StatBarBg_{s}", specBox.transform, new Color(0.14f, 0.18f, 0.26f, 0.95f),
                    new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(168f, y - 3f), new Vector2(484f, 12f));

                var fillGo = CreateUIObject($"StatBarFill_{s}", barBg.transform);
                StretchFull(fillGo.GetComponent<RectTransform>());
                var fillImg = fillGo.AddComponent<Image>();
                fillImg.sprite = MaterialLibrary.WhiteSprite;
                fillImg.type = Image.Type.Filled;
                fillImg.fillMethod = Image.FillMethod.Horizontal;
                fillImg.fillOrigin = (int)Image.OriginHorizontal.Left;
                fillImg.fillAmount = 0.8f;
                fillImg.color = statColors[s];
                _carStatFills[s] = fillImg;
            }

            // Select & Drive Car Button
            var applyCarBtn = CreateButton("SelectCarBtn", bodyParent, "CURRENTLY DRIVING",
                new Vector2(0.5f, 1f), new Vector2(0f, -436f), new Vector2(676f, 40f),
                new Color(0.14f, 0.56f, 0.92f), 17, OnClickApplySelectedCar);
            _applyCarBtnBg = applyCarBtn.GetComponent<Image>();
            _applyCarBtnText = applyCarBtn.GetComponentInChildren<Text>();

            // 3 Track Switcher Row
            var tracks = _race.TrackCatalog;
            int tCount = tracks != null ? tracks.Length : 0;
            _settingsTrackBgs = new Image[tCount];
            float stRowW = 676f;
            float stGap = 12f;
            float stBtnW = (stRowW - stGap * Mathf.Max(0, tCount - 1)) / Mathf.Max(1, tCount);
            float stStartX = -stRowW * 0.5f + stBtnW * 0.5f;
            for (int i = 0; i < tCount; i++)
            {
                int trackId = i;
                float x = stStartX + i * (stBtnW + stGap);
                var tBtn = CreateButton($"SettingsTrackBtn_{i}", bodyParent, tracks[i].ShortName,
                    new Vector2(0.5f, 1f), new Vector2(x, -484f), new Vector2(stBtnW, 38f),
                    new Color(0.18f, 0.22f, 0.30f), 15, () => _race.SelectTrack(trackId, true));
                _settingsTrackBgs[i] = tBtn.GetComponent<Image>();
            }

            // --- ACCELERATION SENSITIVITY BOX ---
            var accelBox = CreatePanel("AccelSensBox", bodyParent, new Color(0.05f, 0.08f, 0.14f, 0.88f),
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -512f), new Vector2(676f, 76f));
            AddOutline(accelBox, new Color(0.24f, 0.90f, 0.62f, 0.32f), 1.4f);

            _accelSensTitleText = CreateText("AccelSensTitle", accelBox.transform, "ACCELERATION POWER & RESPONSE", 14, _boldFont,
                new Color(0.78f, 0.94f, 0.86f), TextAnchor.MiddleLeft,
                new Vector2(18f, -8f), new Vector2(400f, 20f), new Vector2(0f, 1f));

            _accelSensValueText = CreateText("AccelSensVal", accelBox.transform, "100%  (DEFAULT)", 14, _boldFont,
                new Color(0.32f, 0.96f, 0.66f), TextAnchor.MiddleRight,
                new Vector2(-18f, -8f), new Vector2(210f, 20f), new Vector2(1f, 1f));

            CreateButton("AccelMinusBtn", accelBox.transform, "-",
                new Vector2(0f, 0f), new Vector2(38f, 22f), new Vector2(38f, 30f),
                new Color(0.18f, 0.24f, 0.34f), 20, () => StepAccelerationSensitivity(-0.10f));

            _accelSensSlider = BuildTuningSlider(accelBox.transform, "AccelSensSlider",
                new Vector2(-47f, 22f), new Vector2(430f, 24f),
                PlayerTuningSettings.MinAcceleration, PlayerTuningSettings.MaxAcceleration,
                new Color(0.20f, 0.88f, 0.58f, 1f),
                val => ApplyAccelerationSensitivity(val));

            CreateButton("AccelPlusBtn", accelBox.transform, "+",
                new Vector2(1f, 0f), new Vector2(-132f, 22f), new Vector2(38f, 30f),
                new Color(0.18f, 0.24f, 0.34f), 20, () => StepAccelerationSensitivity(0.10f));

            CreateButton("AccelResetBtn", accelBox.transform, "DEFAULT",
                new Vector2(1f, 0f), new Vector2(-58f, 22f), new Vector2(90f, 30f),
                new Color(0.14f, 0.38f, 0.36f), 13, () => ApplyAccelerationSensitivity(PlayerTuningSettings.DefaultAcceleration));

            // --- STEERING SENSITIVITY BOX ---
            var sensBox = CreatePanel("SteeringSensBox", bodyParent, new Color(0.05f, 0.08f, 0.14f, 0.88f),
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -596f), new Vector2(676f, 76f));
            AddOutline(sensBox, new Color(0.32f, 0.68f, 1f, 0.32f), 1.4f);

            _steerSensTitleText = CreateText("SteerSensTitle", sensBox.transform, "STEERING SENSITIVITY", 14, _boldFont,
                new Color(0.78f, 0.86f, 0.96f), TextAnchor.MiddleLeft,
                new Vector2(18f, -8f), new Vector2(400f, 20f), new Vector2(0f, 1f));

            _steerSensValueText = CreateText("SteerSensVal", sensBox.transform, "100%  (DEFAULT)", 14, _boldFont,
                new Color(0.36f, 0.92f, 1f), TextAnchor.MiddleRight,
                new Vector2(-18f, -8f), new Vector2(210f, 20f), new Vector2(1f, 1f));

            CreateButton("SteerMinusBtn", sensBox.transform, "-",
                new Vector2(0f, 0f), new Vector2(38f, 22f), new Vector2(38f, 30f),
                new Color(0.18f, 0.24f, 0.34f), 20, () => StepSteeringSensitivity(-0.10f));

            _steerSensSlider = BuildTuningSlider(sensBox.transform, "SteerSensSlider",
                new Vector2(-47f, 22f), new Vector2(430f, 24f),
                PlayerTuningSettings.MinSteering, PlayerTuningSettings.MaxSteering,
                new Color(0.14f, 0.78f, 1.0f, 1f),
                val => ApplySteeringSensitivity(val));

            CreateButton("SteerPlusBtn", sensBox.transform, "+",
                new Vector2(1f, 0f), new Vector2(-132f, 22f), new Vector2(38f, 30f),
                new Color(0.18f, 0.24f, 0.34f), 20, () => StepSteeringSensitivity(0.10f));

            CreateButton("SteerResetBtn", sensBox.transform, "DEFAULT",
                new Vector2(1f, 0f), new Vector2(-58f, 22f), new Vector2(90f, 30f),
                new Color(0.16f, 0.36f, 0.54f), 13, () => ApplySteeringSensitivity(PlayerTuningSettings.DefaultSteering));

            // --- GRAPHICS QUALITY & FPS CAP ROW ---
            var gfxBtn = CreateButton("SettingsGraphicsQualityBtn", bodyParent, GraphicsQualitySettings.GetPresetLabel(),
                new Vector2(0.5f, 1f), new Vector2(-172f, -698f), new Vector2(332f, 36f),
                new Color(0.14f, 0.34f, 0.52f), 14, () =>
                {
                    GraphicsQualitySettings.CycleGraphicsPreset();
                    RefreshGraphicsButtonsUI();
                });
            _graphicsQualityBg = gfxBtn.GetComponent<Image>();
            _graphicsQualityText = gfxBtn.GetComponentInChildren<Text>();

            var fpsBtn = CreateButton("SettingsFpsLimitBtn", bodyParent, GraphicsQualitySettings.GetFrameRateLabel(),
                new Vector2(0.5f, 1f), new Vector2(172f, -698f), new Vector2(332f, 36f),
                new Color(0.16f, 0.28f, 0.44f), 14, () =>
                {
                    GraphicsQualitySettings.CycleFrameRateMode();
                    RefreshGraphicsButtonsUI();
                });
            _fpsLimitText = fpsBtn.GetComponentInChildren<Text>();

            // Multiplayer-ONLY 2P Screen Layout Toggle inside Settings
            var dispToggleBtn = CreateButton("SettingsDisplayModeBtn", bodyParent, "2P SCREEN: DUAL MONITOR",
                new Vector2(0.5f, 1f), new Vector2(0f, -744f), new Vector2(676f, 36f),
                new Color(0.14f, 0.28f, 0.44f), 15, () => _race.SetDualMonitorPreference(!_race.PreferDualMonitor));
            _settingsDisplayModeBtnObj = dispToggleBtn.gameObject;
            _settingsDisplayToggleText = dispToggleBtn.GetComponentInChildren<Text>();

            RefreshGraphicsButtonsUI();
        }

        private void RefreshGraphicsButtonsUI()
        {
            if (_graphicsQualityText != null)
                _graphicsQualityText.text = GraphicsQualitySettings.GetPresetLabel();

            if (_graphicsQualityBg != null)
            {
                switch (GraphicsQualitySettings.CurrentPreset)
                {
                    case GraphicsPreset.Low:
                        _graphicsQualityBg.color = new Color(0.14f, 0.48f, 0.34f);
                        break;
                    case GraphicsPreset.Medium:
                        _graphicsQualityBg.color = new Color(0.14f, 0.38f, 0.58f);
                        break;
                    default:
                        _graphicsQualityBg.color = new Color(0.24f, 0.30f, 0.58f);
                        break;
                }
            }

            if (_fpsLimitText != null)
                _fpsLimitText.text = GraphicsQualitySettings.GetFrameRateLabel();
        }

        private void BuildControlsTabContent(Transform parent)
        {
            // Multiplayer-ONLY Profile Toggle row (hidden in Single Player!)
            _ctrlProfileRow = CreateUIObject("CtrlProfileRow", parent);
            StretchFull(_ctrlProfileRow.GetComponent<RectTransform>());

            var p1Btn = CreateButton("CtrlProfileP1Btn", _ctrlProfileRow.transform, "PLAYER 1  (MONITOR 1)",
                new Vector2(0.5f, 1f), new Vector2(-172f, -156f), new Vector2(332f, 44f),
                new Color(0.88f, 0.22f, 0.26f), 17, () => SelectControlsProfile(1));
            _ctrlProfileP1Bg = p1Btn.GetComponent<Image>();

            var p2Btn = CreateButton("CtrlProfileP2Btn", _ctrlProfileRow.transform, "PLAYER 2  (MONITOR 2)",
                new Vector2(0.5f, 1f), new Vector2(172f, -156f), new Vector2(332f, 44f),
                new Color(0.16f, 0.20f, 0.28f), 17, () => SelectControlsProfile(2));
            _ctrlProfileP2Bg = p2Btn.GetComponent<Image>();

            // Body container shifts smoothly upward when Single Player hides P1/P2 row!
            var ctrlBody = CreateUIObject("CtrlBodyContainer", parent);
            _ctrlBodyContainerRt = ctrlBody.GetComponent<RectTransform>();
            StretchFull(_ctrlBodyContainerRt);
            Transform bodyParent = ctrlBody.transform;

            _ctrlHintBannerText = CreateText("CtrlHintBanner", bodyParent,
                "CLICK ANY KEY BUTTON BELOW, THEN PRESS THE NEW KEY  (ESC TO CANCEL)", 14, _boldFont,
                new Color(0.52f, 0.90f, 1f), TextAnchor.MiddleCenter,
                new Vector2(0f, -192f), new Vector2(700f, 24f), new Vector2(0.5f, 1f));

            // 2 Columns x 4 Rows Keybind Grid for all 8 Actions
            _keyBindButtonTexts = new Text[ControlBindings.ActionCount];
            _keyBindButtonBgs = new Image[ControlBindings.ActionCount];

            for (int i = 0; i < ControlBindings.ActionCount; i++)
            {
                int actionIdx = i;
                int col = i / 4;
                int row = i % 4;
                float boxX = (col == 0) ? -174f : 174f;
                float boxY = -232f - row * 82f;

                var rowBox = CreatePanel($"KeyRow_{i}", bodyParent, new Color(0.05f, 0.08f, 0.14f, 0.88f),
                    new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                    new Vector2(boxX, boxY), new Vector2(332f, 68f));
                AddOutline(rowBox, new Color(0.32f, 0.68f, 1f, 0.24f), 1.2f);

                CreateText($"KeyActionLbl_{i}", rowBox.transform, ControlBindings.ActionLabels[i], 15, _boldFont,
                    new Color(0.84f, 0.90f, 0.96f), TextAnchor.MiddleLeft,
                    new Vector2(16f, 0f), new Vector2(158f, 48f), new Vector2(0f, 0.5f));

                var kBtn = CreateButton($"KeyBindBtn_{i}", rowBox.transform, "W",
                    new Vector2(1f, 0.5f), new Vector2(-80f, 0f), new Vector2(138f, 44f),
                    new Color(0.16f, 0.30f, 0.48f), 16, () => StartKeyListening(actionIdx));
                _keyBindButtonBgs[i] = kBtn.GetComponent<Image>();
                _keyBindButtonTexts[i] = kBtn.GetComponentInChildren<Text>();
            }

            // Reset Defaults buttons (single centered button in Single Player, P1/P2 pair in Multiplayer!)
            var resetCurBtn = CreateButton("ResetCurProfileKeysBtn", bodyParent, "RESET DEFAULT KEYS",
                new Vector2(0.5f, 1f), new Vector2(-174f, -598f), new Vector2(332f, 44f),
                new Color(0.24f, 0.32f, 0.44f), 16, () =>
                {
                    CancelKeyListening();
                    ControlBindings.ResetPlayerToDefaults(_editingPlayerProfile);
                });
            _resetCurProfileKeysBtnRt = resetCurBtn.GetComponent<RectTransform>();
            _resetCurProfileKeysText = resetCurBtn.GetComponentInChildren<Text>();

            var resetAllBtn = CreateButton("ResetAllKeysBtn", bodyParent, "RESET ALL KEYS (P1 & P2)",
                new Vector2(0.5f, 1f), new Vector2(174f, -598f), new Vector2(332f, 44f),
                new Color(0.56f, 0.24f, 0.26f), 16, () =>
                {
                    CancelKeyListening();
                    ControlBindings.ResetAllToDefaults();
                });
            _resetAllKeysBtnObj = resetAllBtn.gameObject;

            _keyConflictNoteText = CreateText("KeyConflictNote", bodyParent,
                "Changes save automatically.",
                14, _font, new Color(0.70f, 0.80f, 0.92f), TextAnchor.MiddleCenter,
                new Vector2(0f, -640f), new Vector2(700f, 24f), new Vector2(0.5f, 1f));

            RefreshKeybindButtonsUI();
        }

        /// <summary>
        /// Shows ONLY Single Player settings when Single Player is selected,
        /// and shows Multiplayer P1/P2 & Dual-Monitor settings ONLY when Multiplayer is selected!
        /// </summary>
        private void RefreshSettingsModeVisibility()
        {
            if (_race == null) return;
            bool mp = _race.IsMultiplayer;

            if (!mp)
            {
                _editingGaragePlayer = 1;
                _editingPlayerProfile = 1;
            }

            if (_settingsTitleText != null)
                _settingsTitleText.text = mp ? "MULTIPLAYER SETTINGS  (2 PLAYERS)" : "SINGLE PLAYER SETTINGS";

            if (_settingsCardRt != null)
                _settingsCardRt.sizeDelta = mp ? new Vector2(780f, 940f) : new Vector2(780f, 820f);

            // Garage Tab: hide P1/P2 switcher & 2P Display Mode in Single Player and tighten layout upward
            if (_garageProfileRow != null) _garageProfileRow.SetActive(mp);
            if (_settingsDisplayModeBtnObj != null) _settingsDisplayModeBtnObj.SetActive(mp);
            if (_garageBodyContainerRt != null)
            {
                float yShift = mp ? 0f : 48f;
                _garageBodyContainerRt.offsetMin = new Vector2(0f, yShift);
                _garageBodyContainerRt.offsetMax = new Vector2(0f, yShift);
            }

            // Controls Tab: hide P1/P2 switcher & P1/P2 Reset All in Single Player and tighten layout upward
            if (_ctrlProfileRow != null) _ctrlProfileRow.SetActive(mp);
            if (_resetAllKeysBtnObj != null) _resetAllKeysBtnObj.SetActive(mp);
            if (_ctrlBodyContainerRt != null)
            {
                float yShift = mp ? 0f : 56f;
                _ctrlBodyContainerRt.offsetMin = new Vector2(0f, yShift);
                _ctrlBodyContainerRt.offsetMax = new Vector2(0f, yShift);
            }
            if (_resetCurProfileKeysBtnRt != null)
            {
                _resetCurProfileKeysBtnRt.anchoredPosition = mp ? new Vector2(-174f, -598f) : new Vector2(0f, -598f);
                _resetCurProfileKeysBtnRt.sizeDelta = mp ? new Vector2(332f, 44f) : new Vector2(380f, 44f);
            }
            if (_resetCurProfileKeysText != null)
                _resetCurProfileKeysText.text = mp ? "RESET THIS PLAYER DEFAULTS" : "RESET DEFAULT KEYS";
            if (_keyConflictNoteText != null)
                _keyConflictNoteText.text = mp
                    ? "Changes save automatically for Player 1 & Player 2. Duplicate keys swap cleanly."
                    : "Changes save automatically for Single Player controls.";

            SelectGaragePlayerProfile(_editingGaragePlayer);
            RefreshKeybindButtonsUI();
            RefreshGraphicsButtonsUI();
        }

        private void SetSettingsTab(bool showControls)
        {
            CancelKeyListening();
            _showingControlsTab = showControls;
            if (_settingsGarageTab != null) _settingsGarageTab.SetActive(!showControls);
            if (_settingsControlsTab != null) _settingsControlsTab.SetActive(showControls);

            if (_tabGarageBtnBg != null)
                _tabGarageBtnBg.color = !showControls ? new Color(0.08f, 0.66f, 0.88f) : new Color(0.16f, 0.20f, 0.28f);
            if (_tabControlsBtnBg != null)
                _tabControlsBtnBg.color = showControls ? new Color(0.08f, 0.66f, 0.88f) : new Color(0.16f, 0.20f, 0.28f);

            if (showControls) RefreshKeybindButtonsUI();
        }

        private void SelectControlsProfile(int playerIndex)
        {
            CancelKeyListening();
            _editingPlayerProfile = Mathf.Clamp(playerIndex, 1, 2);
            RefreshKeybindButtonsUI();
        }

        private void StartKeyListening(int actionIdx)
        {
            _listeningActionIdx = actionIdx;
            if (_race != null) _race.IsKeyRebinding = true;
            RefreshKeybindButtonsUI();
        }

        private void CancelKeyListening()
        {
            _listeningActionIdx = -1;
            if (_race != null) _race.IsKeyRebinding = false;
            RefreshKeybindButtonsUI();
        }

        private void RefreshKeybindButtonsUI()
        {
            if (_keyBindButtonTexts == null) return;

            if (_ctrlProfileP1Bg != null)
                _ctrlProfileP1Bg.color = (_editingPlayerProfile == 1)
                    ? new Color(0.88f, 0.22f, 0.26f)
                    : new Color(0.16f, 0.20f, 0.28f);

            if (_ctrlProfileP2Bg != null)
                _ctrlProfileP2Bg.color = (_editingPlayerProfile == 2)
                    ? new Color(0.08f, 0.66f, 0.90f)
                    : new Color(0.16f, 0.20f, 0.28f);

            for (int i = 0; i < _keyBindButtonTexts.Length; i++)
            {
                bool listening = (i == _listeningActionIdx);
                if (listening)
                {
                    _keyBindButtonTexts[i].text = "PRESS KEY...";
                    _keyBindButtonBgs[i].color = new Color(0.95f, 0.62f, 0.12f);
                }
                else
                {
                    Key k = ControlBindings.GetKey(_editingPlayerProfile, (ControlAction)i);
                    _keyBindButtonTexts[i].text = ControlBindings.FormatKeyName(k);
                    _keyBindButtonBgs[i].color = (_editingPlayerProfile == 1)
                        ? new Color(0.18f, 0.30f, 0.48f)
                        : new Color(0.12f, 0.36f, 0.50f);
                }
            }

            if (_ctrlHintBannerText != null)
            {
                bool mp = _race != null && _race.IsMultiplayer;
                if (_listeningActionIdx >= 0)
                {
                    string actionPrompt = mp
                        ? $"P{_editingPlayerProfile}: {ControlBindings.ActionLabels[_listeningActionIdx]}"
                        : ControlBindings.ActionLabels[_listeningActionIdx];
                    _ctrlHintBannerText.text = $"PRESS ANY KEY FOR  [ {actionPrompt} ]   (ESC TO CANCEL)";
                    _ctrlHintBannerText.color = new Color(1f, 0.80f, 0.22f);
                }
                else
                {
                    _ctrlHintBannerText.text = "CLICK ANY KEY BUTTON BELOW, THEN PRESS THE NEW KEY  (ESC TO CANCEL)";
                    _ctrlHintBannerText.color = new Color(0.52f, 0.90f, 1f);
                }
            }
        }

        private void PollKeyRebindInput()
        {
            if (_listeningActionIdx < 0) return;
            var kb = Keyboard.current;
            if (kb == null) return;

            if (kb.escapeKey.wasPressedThisFrame)
            {
                if (_race != null) _race.SuppressEscapeThisFrame();
                CancelKeyListening();
                return;
            }

            var allKeys = kb.allKeys;
            for (int i = 0; i < allKeys.Count; i++)
            {
                var kc = allKeys[i];
                if (kc == null || !kc.wasPressedThisFrame) continue;
                Key k = kc.keyCode;
                if (k == Key.None || k == Key.Escape || k == Key.LeftMeta || k == Key.RightMeta || k == Key.PrintScreen)
                    continue;

                int actionToBind = _listeningActionIdx;
                _listeningActionIdx = -1;
                if (_race != null) _race.IsKeyRebinding = false;
                ControlBindings.SetKey(_editingPlayerProfile, (ControlAction)actionToBind, k);
                RefreshKeybindButtonsUI();
                UpdateStandbyDisplay2Text();
                return;
            }
        }

        private Slider BuildTuningSlider(
            Transform parent,
            string sliderName,
            Vector2 anchoredPos,
            Vector2 size,
            float minVal,
            float maxVal,
            Color fillColor,
            UnityEngine.Events.UnityAction<float> onChanged)
        {
            var sliderGo = CreateUIObject(sliderName, parent);
            var srt = sliderGo.GetComponent<RectTransform>();
            srt.anchorMin = new Vector2(0.5f, 0f);
            srt.anchorMax = new Vector2(0.5f, 0f);
            srt.pivot = new Vector2(0.5f, 0.5f);
            srt.anchoredPosition = anchoredPos;
            srt.sizeDelta = size;

            CreatePanel("TrackBg", sliderGo.transform, new Color(0.14f, 0.19f, 0.28f, 1f),
                new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(0f, 10f));

            var fillArea = CreateUIObject("FillArea", sliderGo.transform);
            var fart = fillArea.GetComponent<RectTransform>();
            fart.anchorMin = new Vector2(0f, 0.5f);
            fart.anchorMax = new Vector2(1f, 0.5f);
            fart.pivot = new Vector2(0.5f, 0.5f);
            fart.anchoredPosition = Vector2.zero;
            fart.sizeDelta = new Vector2(-12f, 10f);

            var fill = CreateUIObject("Fill", fillArea.transform);
            var frt = fill.GetComponent<RectTransform>();
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = Vector2.one;
            frt.offsetMin = Vector2.zero;
            frt.offsetMax = Vector2.zero;
            var fillImg = fill.AddComponent<Image>();
            fillImg.sprite = MaterialLibrary.WhiteSprite;
            fillImg.color = fillColor;

            var handleArea = CreateUIObject("HandleArea", sliderGo.transform);
            var hart = handleArea.GetComponent<RectTransform>();
            hart.anchorMin = new Vector2(0f, 0f);
            hart.anchorMax = new Vector2(1f, 1f);
            hart.offsetMin = new Vector2(10f, 0f);
            hart.offsetMax = new Vector2(-10f, 0f);

            var handle = CreateUIObject("Handle", handleArea.transform);
            var hrt = handle.GetComponent<RectTransform>();
            hrt.sizeDelta = new Vector2(22f, 22f);
            var handleImg = handle.AddComponent<Image>();
            handleImg.sprite = _sprites.CircleDisc != null ? _sprites.CircleDisc : MaterialLibrary.WhiteSprite;
            handleImg.color = Color.white;

            var slider = sliderGo.AddComponent<Slider>();
            slider.minValue = minVal;
            slider.maxValue = maxVal;
            slider.wholeNumbers = false;
            slider.fillRect = frt;
            slider.handleRect = hrt;
            slider.targetGraphic = handleImg;
            slider.direction = Slider.Direction.LeftToRight;
            slider.onValueChanged.AddListener(val =>
            {
                if (_suppressSliderCallback) return;
                onChanged?.Invoke(val);
            });
            return slider;
        }

        private void SelectGaragePlayerProfile(int playerIndex)
        {
            _editingGaragePlayer = Mathf.Clamp(playerIndex, 1, 2);

            if (_garageProfileP1Bg != null)
                _garageProfileP1Bg.color = (_editingGaragePlayer == 1)
                    ? new Color(0.88f, 0.22f, 0.26f)
                    : new Color(0.16f, 0.20f, 0.28f);

            if (_garageProfileP2Bg != null)
                _garageProfileP2Bg.color = (_editingGaragePlayer == 2)
                    ? new Color(0.08f, 0.66f, 0.90f)
                    : new Color(0.16f, 0.20f, 0.28f);

            int activeCarId = (_editingGaragePlayer == 2) ? _race.SelectedPlayer2CarId : _race.SelectedPlayerCarId;
            PreviewCarInSettings(activeCarId);
            SyncSteeringSensitivityUI();
        }

        private void StepSteeringSensitivity(float delta)
        {
            if (_race == null) return;
            float cur = PlayerTuningSettings.GetSteeringSensitivity(_editingGaragePlayer);
            float snapped = Mathf.Round((cur + delta) * 20f) / 20f;
            ApplySteeringSensitivity(snapped);
        }

        private void ApplySteeringSensitivity(float value)
        {
            if (_race == null) return;
            _race.SetPlayerSteeringSensitivity(_editingGaragePlayer, value);
            SyncSteeringSensitivityUI();
        }

        private void StepAccelerationSensitivity(float delta)
        {
            if (_race == null) return;
            float cur = PlayerTuningSettings.GetAccelerationSensitivity(_editingGaragePlayer);
            float snapped = Mathf.Round((cur + delta) * 20f) / 20f;
            ApplyAccelerationSensitivity(snapped);
        }

        private void ApplyAccelerationSensitivity(float value)
        {
            if (_race == null) return;
            _race.SetPlayerAccelerationSensitivity(_editingGaragePlayer, value);
            SyncSteeringSensitivityUI();
        }

        private void SyncSteeringSensitivityUI()
        {
            if (_race == null) return;
            bool mp = _race.IsMultiplayer;
            string prefix = mp ? ((_editingGaragePlayer == 2) ? "PLAYER 2 " : "PLAYER 1 ") : "";

            float steer = PlayerTuningSettings.GetSteeringSensitivity(_editingGaragePlayer);
            float accel = PlayerTuningSettings.GetAccelerationSensitivity(_editingGaragePlayer);

            _suppressSliderCallback = true;
            if (_steerSensSlider != null) _steerSensSlider.value = steer;
            if (_accelSensSlider != null) _accelSensSlider.value = accel;
            _suppressSliderCallback = false;

            if (_steerSensTitleText != null)
                _steerSensTitleText.text = $"{prefix}STEERING SENSITIVITY";
            if (_steerSensValueText != null)
            {
                int pct = Mathf.RoundToInt(steer * 100f);
                bool isDefault = Mathf.Abs(steer - PlayerTuningSettings.DefaultSteering) < 0.025f;
                _steerSensValueText.text = isDefault ? $"{pct}%  (DEFAULT)" : $"{pct}%";
            }

            if (_accelSensTitleText != null)
                _accelSensTitleText.text = $"{prefix}ACCELERATION POWER & RESPONSE";
            if (_accelSensValueText != null)
            {
                int pct = Mathf.RoundToInt(accel * 100f);
                bool isDefault = Mathf.Abs(accel - PlayerTuningSettings.DefaultAcceleration) < 0.025f;
                _accelSensValueText.text = isDefault ? $"{pct}%  (DEFAULT)" : $"{pct}%";
            }
        }

        private void ReturnToLandingMenu()
        {
            _inSetupMenu = false;
            _race.ReturnToTitle();
        }

        private void PreviewCarInSettings(int carId)
        {
            if (_race.CarCatalog == null || carId < 0 || carId >= _race.CarCatalog.Length) return;
            _previewCarId = carId;
            var spec = _race.CarCatalog[carId];
            bool mp = _race.IsMultiplayer;
            int targetPlayer = mp ? _editingGaragePlayer : 1;
            int currentPlayerCarId = (targetPlayer == 2) ? _race.SelectedPlayer2CarId : _race.SelectedPlayerCarId;
            string pLabel = (targetPlayer == 2) ? "PLAYER 2" : "PLAYER 1";

            for (int i = 0; i < _carTabBgs.Length; i++)
            {
                bool selected = (i == carId);
                bool active = (i == currentPlayerCarId);
                _carTabBgs[i].color = selected
                    ? new Color(0.12f, 0.62f, 0.92f)
                    : (active ? new Color(0.22f, 0.34f, 0.46f) : new Color(0.15f, 0.19f, 0.26f));
            }

            _carTitleText.text = spec.FullTitle;
            _carSpecsText.text = $"{spec.Horsepower} HP  •  {spec.MassKg:0} KG  •  {spec.TopSpeedKmh:0} KM/H";
            _carTaglineText.text = spec.Tagline;

            if (_carStatFills != null && _carStatFills.Length == 4)
            {
                _carStatFills[0].fillAmount = spec.StatSpeed;
                _carStatFills[1].fillAmount = spec.StatAccel;
                _carStatFills[2].fillAmount = spec.StatBraking;
                _carStatFills[3].fillAmount = spec.StatHandling;
            }

            bool isSameAsCurrent = (carId == currentPlayerCarId);
            if (_applyCarBtnText != null && _applyCarBtnBg != null)
            {
                if (mp)
                {
                    _applyCarBtnText.text = isSameAsCurrent
                        ? $"{pLabel} DRIVING {spec.DisplayName}  (CLICK TO APPLY / RESTART)"
                        : $"ASSIGN {spec.FullTitle.ToUpperInvariant()} TO {pLabel}";
                }
                else
                {
                    _applyCarBtnText.text = isSameAsCurrent
                        ? $"DRIVING {spec.DisplayName}  (CLICK TO APPLY / RESTART)"
                        : $"SELECT & DRIVE {spec.FullTitle.ToUpperInvariant()}";
                }
                _applyCarBtnBg.color = isSameAsCurrent
                    ? new Color(0.20f, 0.32f, 0.44f)
                    : ((targetPlayer == 2) ? new Color(0.08f, 0.66f, 0.90f) : new Color(0.08f, 0.66f, 0.88f));
            }
        }

        private void OnClickApplySelectedCar()
        {
            bool restartImmediately = (_race.State != RaceState.TitleMenu && _race.RaceElapsedTime > 0.1f);
            if (_editingGaragePlayer == 2)
            {
                _race.SelectPlayer2Car(_previewCarId, restartImmediately);
            }
            else
            {
                if (_previewCarId != _race.SelectedPlayerCarId)
                    _race.SelectPlayerCar(_previewCarId, restartImmediately);
                else if (restartImmediately)
                    _race.StartNewRace();
            }
            PreviewCarInSettings(_previewCarId);
        }

        private void ToggleSound()
        {
            _soundEnabled = !_soundEnabled;
            AudioListener.volume = _soundEnabled ? 1f : 0f;
            if (_soundToggleText != null)
                _soundToggleText.text = _soundEnabled ? "SOUND: ON" : "SOUND: OFF";
        }

        // ==================== FINISH SCREEN (DISPLAY 1) ====================

        private void BuildFinishPanel(Transform parent)
        {
            _finishPanel = CreatePanel("FinishOverlay", parent, new Color(0.03f, 0.05f, 0.09f, 0.68f),
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            var card = CreateGlassCard("FinishCard", _finishPanel.transform,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(680f, 690f));

            AddAccentStrip(card.transform, new Color(1f, 0.78f, 0.12f), true);

            _finishHeadline = CreateText("FinishHeadline", card.transform, "1ST PLACE!", 48, _boldFont, new Color(1f, 0.84f, 0.16f),
                TextAnchor.MiddleCenter, new Vector2(0f, -20f), new Vector2(640f, 62f), new Vector2(0.5f, 1f));

            _finishBestLap = CreateText("FinishBestLap", card.transform, "BEST LAP: 00:00.00", 20, _font, new Color(0.52f, 0.9f, 1f),
                TextAnchor.MiddleCenter, new Vector2(0f, -80f), new Vector2(620f, 30f), new Vector2(0.5f, 1f));

            int maxRows = 11;
            _resultRows = new Text[maxRows];
            _resultSwatches = new Image[maxRows];

            for (int i = 0; i < maxRows; i++)
            {
                float y = -120f - i * 42f;
                var rowBg = CreatePanel($"ResultRow_{i}", card.transform, new Color(0.09f, 0.12f, 0.18f, 0.88f),
                    new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                    new Vector2(0f, y), new Vector2(600f, 36f));

                var swatchGo = CreatePanel($"Swatch_{i}", rowBg.transform, Color.white,
                    new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                    new Vector2(12f, 0f), new Vector2(10f, 22f));
                _resultSwatches[i] = swatchGo.GetComponent<Image>();

                _resultRows[i] = CreateText($"RowText_{i}", rowBg.transform, "", 19, _boldFont, Color.white,
                    TextAnchor.MiddleLeft, new Vector2(34f, 0f), new Vector2(552f, 32f), new Vector2(0f, 0.5f));
            }

            CreateButton("RaceAgainBtn", card.transform, "RACE AGAIN",
                new Vector2(0.5f, 0f), new Vector2(-120f, 44f), new Vector2(220f, 52f),
                new Color(0.92f, 0.16f, 0.22f), 22, () => _race.StartNewRace());

            CreateButton("FinishMenuBtn", card.transform, "MAIN MENU",
                new Vector2(0.5f, 0f), new Vector2(120f, 44f), new Vector2(220f, 52f),
                new Color(0.24f, 0.28f, 0.36f), 22, () => ReturnToLandingMenu());
        }

        private void HandleStateChanged(RaceState state)
        {
            if (state != RaceState.Paused) CancelKeyListening();

            bool mp = _race.IsMultiplayer;
            bool dual = _race.IsDualMonitorActive;
            bool split = mp && !dual;
            bool racingOrCountdown = (state == RaceState.Countdown || state == RaceState.Racing);

            _titlePanel.SetActive(state == RaceState.TitleMenu);
            _pausePanel.SetActive(state == RaceState.Paused);
            _finishPanel.SetActive(state == RaceState.Finished);

            _p1HudView?.SetActive(racingOrCountdown);
            _p2SplitHudView?.SetActive(racingOrCountdown && split);
            _p2DualHudView?.SetActive(racingOrCountdown && dual);
            if (_splitDivider != null) _splitDivider.SetActive(racingOrCountdown && split);

            // Display 2 overlays (Standby during Menus/Pause/SinglePlayer, Results on Finish)
            if (_p2StandbyOverlay != null)
            {
                bool showStandby = !racingOrCountdown && state != RaceState.Finished;
                _p2StandbyOverlay.SetActive(showStandby);
                if (showStandby) UpdateStandbyDisplay2Text();
            }
            if (_p2FinishOverlay != null)
            {
                _p2FinishOverlay.SetActive(dual && state == RaceState.Finished);
            }

            if (state == RaceState.TitleMenu)
            {
                SetTitleMenuView(_inSetupMenu);
                UpdateTrackSelectorVisuals();
                UpdateSetupCarVisuals();
                UpdateSetupP2CarVisuals();
                UpdateLapButtonVisuals();
                UpdateDisplayModeVisuals();
            }
            else if (state == RaceState.Paused)
            {
                RefreshSettingsModeVisibility();
                UpdateDisplayModeVisuals();
            }
            else if (state == RaceState.Finished)
            {
                PopulateFinishResults();
            }
        }

        private void PopulateFinishResults()
        {
            var p1 = _race.PlayerCar;
            var p2 = _race.Player2Car;
            bool mp = _race.IsMultiplayer && p2 != null;

            if (mp)
            {
                string winnerHeadline = (p1.RacePosition < p2.RacePosition)
                    ? $"PLAYER 1 WINS!  ({RaceManager.FormatOrdinal(p1.RacePosition)})"
                    : $"PLAYER 2 WINS!  ({RaceManager.FormatOrdinal(p2.RacePosition)})";
                _finishHeadline.text = winnerHeadline;
                _finishHeadline.color = (p1.RacePosition < p2.RacePosition)
                    ? new Color(1f, 0.84f, 0.16f)
                    : new Color(0.30f, 0.92f, 1f);
                _finishBestLap.text = $"P1 BEST: {RaceManager.FormatTime(p1.BestLapTime)}   •   P2 BEST: {RaceManager.FormatTime(p2.BestLapTime)}";

                if (_p2FinishHeadline != null)
                {
                    _p2FinishHeadline.text = (p2.RacePosition == 1)
                        ? "VICTORY! PLAYER 2 1ST!"
                        : $"PLAYER 2 FINISHED {RaceManager.FormatOrdinal(p2.RacePosition)}!";
                    _p2FinishHeadline.color = (p2.RacePosition <= p1.RacePosition)
                        ? new Color(1f, 0.84f, 0.16f)
                        : new Color(0.32f, 0.92f, 1f);
                }
                if (_p2FinishBestLap != null)
                    _p2FinishBestLap.text = $"YOUR BEST LAP:  {RaceManager.FormatTime(p2.BestLapTime)}";
            }
            else
            {
                _finishHeadline.text = p1.RacePosition == 1
                    ? "VICTORY! 1ST PLACE!"
                    : $"FINISHED {RaceManager.FormatOrdinal(p1.RacePosition)}!";
                _finishHeadline.color = p1.RacePosition == 1
                    ? new Color(1f, 0.84f, 0.16f)
                    : Color.white;
                _finishBestLap.text = $"YOUR BEST LAP:  {RaceManager.FormatTime(p1.BestLapTime)}";
            }

            var standings = _race.GetStandings();
            for (int i = 0; i < _resultRows.Length; i++)
            {
                bool hasEntry = i < standings.Count;
                if (_resultRows[i].transform.parent != null)
                    _resultRows[i].transform.parent.gameObject.SetActive(hasEntry);
                if (_p2ResultRows != null && i < _p2ResultRows.Length && _p2ResultRows[i].transform.parent != null)
                    _p2ResultRows[i].transform.parent.gameObject.SetActive(hasEntry);

                if (!hasEntry) continue;

                var c = standings[i];
                string tag = (c.PlayerIndex == 1) ? (mp ? " (P1)" : " (YOU)")
                           : (c.PlayerIndex == 2) ? " (P2)"
                           : "";
                string timeStr = c.HasFinished ? RaceManager.FormatTime(c.FinishTime) : "RACING";
                string rowLine = $"{RaceManager.FormatOrdinal(c.RacePosition),-5}  {c.RacerName + tag,-20}  {timeStr}";
                Color rowColor = (c.PlayerIndex == 1) ? new Color(1f, 0.88f, 0.35f)
                               : (c.PlayerIndex == 2) ? new Color(0.35f, 0.94f, 1f)
                               : Color.white;

                _resultSwatches[i].color = c.BodyColor;
                _resultRows[i].text = rowLine;
                _resultRows[i].color = rowColor;

                if (_p2ResultRows != null && i < _p2ResultRows.Length)
                {
                    _p2ResultSwatches[i].color = c.BodyColor;
                    _p2ResultRows[i].text = rowLine;
                    _p2ResultRows[i].color = rowColor;
                }
            }
        }

        // ==================== LIVE FRAME UPDATE ====================

        private void Update()
        {
            if (_listeningActionIdx >= 0)
            {
                PollKeyRebindInput();
                return;
            }

            if (_race == null) return;
            _p1HudView?.UpdateView();
            _p2SplitHudView?.UpdateView();
            _p2DualHudView?.UpdateView();
        }

        // ==================== PROCEDURAL NEON UI SPRITES ====================

        private static Sprite CreateCircleDiscSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = (size - 1) * 0.5f;
            float r = half - 1.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float dy = y - half;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(r - d + 1f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        private static Sprite CreateGlowingRingSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    float ny = (y - half) / half;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float distFromRing = Mathf.Abs(r - 0.91f);

                    float core = Mathf.Clamp01(1f - distFromRing / 0.022f);
                    float glow = Mathf.Exp(-distFromRing * 28f) * 0.65f;
                    float alpha = Mathf.Clamp01(core + glow);
                    if (r > 1.0f) alpha = 0f;

                    Color c = Color.Lerp(new Color(0.45f, 0.78f, 1f, alpha), new Color(0.95f, 0.99f, 1f, alpha), core);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        private static Sprite CreateBeaconDotSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    float ny = (y - half) / half;
                    float d = Mathf.Sqrt(nx * nx + ny * ny);
                    float a = Mathf.Pow(Mathf.Clamp01(1f - d), 2.1f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        private static Sprite CreateHorizontalGlowLineSprite(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            float cy = (h - 1) * 0.5f;

            for (int y = 0; y < h; y++)
            {
                float vy = Mathf.Clamp01(1f - Mathf.Abs(y - cy) / (cy + 0.5f));
                for (int x = 0; x < w; x++)
                {
                    float u = (float)x / (w - 1);
                    float edgeFade = Mathf.Clamp01(Mathf.Min(u, 1f - u) * 7f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, vy * vy * edgeFade));
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
        }

        private static Sprite CreateCurvedArcSegmentSprite(int size, float halfAngleDeg, float innerR, float outerR, bool softGlow)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    float ny = (y - half) / half;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float angDeg = Mathf.Atan2(nx, ny) * Mathf.Rad2Deg;
                    float absAng = Mathf.Abs(angDeg);

                    if (softGlow)
                    {
                        float rDist = Mathf.Max(0f, Mathf.Max(innerR - r, r - outerR));
                        float aDist = Mathf.Max(0f, absAng - halfAngleDeg);
                        float g = Mathf.Exp(-rDist * 18f) * Mathf.Exp(-aDist * 0.38f);
                        if (r < innerR - 0.14f || r > 1f || absAng > halfAngleDeg + 7f) g = 0f;
                        tex.SetPixel(x, y, new Color(1f, 1f, 1f, g));
                    }
                    else
                    {
                        float rMask = Mathf.Clamp01((r - innerR) * 65f) * Mathf.Clamp01((outerR - r) * 65f);
                        float aMask = Mathf.Clamp01((halfAngleDeg - absAng) * 1.4f);
                        float a = rMask * aMask;
                        tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                    }
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        private static Sprite CreateInnerArcRingSprite(int size, float sweepHalfDeg, float innerR, float outerR)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = (size - 1) * 0.5f;
            float midR = (innerR + outerR) * 0.5f;
            float halfThick = (outerR - innerR) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    float ny = (y - half) / half;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float angDeg = Mathf.Atan2(nx, ny) * Mathf.Rad2Deg;

                    float angFade = Mathf.Clamp01((sweepHalfDeg - Mathf.Abs(angDeg)) * 0.25f);
                    float distR = Mathf.Abs(r - midR);
                    float core = Mathf.Clamp01(1f - distR / Mathf.Max(0.005f, halfThick));
                    float glow = Mathf.Exp(-distR * 30f) * 0.55f;
                    float alpha = Mathf.Clamp01((core + glow) * angFade);

                    float redFactor = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(32f, 74f, angDeg));
                    Color blueCol = new Color(0.32f, 0.72f, 1f, alpha);
                    Color redCol = new Color(1f, 0.20f, 0.34f, alpha);
                    Color finalCol = Color.Lerp(blueCol, redCol, redFactor);
                    finalCol = Color.Lerp(finalCol, new Color(1f, 1f, 1f, alpha), core * 0.45f);

                    tex.SetPixel(x, y, finalCol);
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        private static Sprite CreateGearIconSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    float ny = (y - half) / half;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ang = Mathf.Atan2(ny, nx);

                    float toothWave = Mathf.Cos(ang * 8f);
                    float outerEdge = 0.68f + Mathf.SmoothStep(-0.25f, 0.35f, toothWave) * 0.22f;
                    float outerMask = Mathf.Clamp01((outerEdge - r) * 32f);
                    float holeMask = Mathf.Clamp01((r - 0.28f) * 32f);

                    float a = outerMask * holeMask;
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        /// <summary>
        /// Sharp Racing-Master style swept navigation arrowhead sprite (pointing straight +Y)
        /// with crisp dark outline so crimson/cyan tint pops vividly over the white road ribbon.
        /// </summary>
        private static Sprite CreatePlayerArrowSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = (size - 1) * 0.5f;

            Vector2 tip = new Vector2(0f, 0.84f);
            Vector2 leftWing = new Vector2(-0.72f, -0.66f);
            Vector2 rightWing = new Vector2(0.72f, -0.66f);
            Vector2 notch = new Vector2(0f, -0.26f);

            for (int y = 0; y < size; y++)
            {
                float ny = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    Vector2 p = new Vector2(nx, ny);

                    // Signed distance to the concave chevron (union of 2 crisp triangles: tip-leftWing-notch & tip-notch-rightWing)
                    float dLeft = SignedDistToTriangle(p, tip, leftWing, notch);
                    float dRight = SignedDistToTriangle(p, tip, notch, rightWing);
                    float sd = Mathf.Min(dLeft, dRight);

                    float outerAlpha = Mathf.Clamp01((0.08f - sd) * 28f);
                    float innerMask = Mathf.Clamp01((-0.01f - sd) * 32f);

                    if (outerAlpha <= 0.004f)
                    {
                        tex.SetPixel(x, y, new Color(0f, 0f, 0f, 0f));
                    }
                    else
                    {
                        // White core (tinted crimson red / cyan via Image.color) + crisp dark border
                        Color c = Color.Lerp(new Color(0.14f, 0.14f, 0.18f, outerAlpha), new Color(1f, 1f, 1f, outerAlpha), innerMask);
                        c.a = outerAlpha;
                        tex.SetPixel(x, y, c);
                    }
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        /// <summary>
        /// Crisp white circular rival dot with a sharp dark charcoal border ring (exact match to reference mini-map).
        /// </summary>
        private static Sprite CreateRivalMarkerSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                float ny = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);

                    float outerAlpha = Mathf.Clamp01((0.92f - r) * 18f);
                    float innerWhite = Mathf.Clamp01((0.64f - r) * 22f);

                    if (outerAlpha <= 0.004f)
                    {
                        tex.SetPixel(x, y, new Color(0f, 0f, 0f, 0f));
                    }
                    else
                    {
                        Color col = Color.Lerp(new Color(0.10f, 0.12f, 0.16f, outerAlpha), new Color(1f, 1f, 1f, outerAlpha), innerWhite);
                        col.a = outerAlpha;
                        tex.SetPixel(x, y, col);
                    }
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        private static float SignedDistToTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            Vector2 e0 = b - a, e1 = c - b, e2 = a - c;
            Vector2 v0 = p - a, v1 = p - b, v2 = p - c;
            Vector2 pq0 = v0 - e0 * Mathf.Clamp01(Vector2.Dot(v0, e0) / Mathf.Max(0.00001f, Vector2.Dot(e0, e0)));
            Vector2 pq1 = v1 - e1 * Mathf.Clamp01(Vector2.Dot(v1, e1) / Mathf.Max(0.00001f, Vector2.Dot(e1, e1)));
            Vector2 pq2 = v2 - e2 * Mathf.Clamp01(Vector2.Dot(v2, e2) / Mathf.Max(0.00001f, Vector2.Dot(e2, e2)));
            float s = Mathf.Sign(e0.x * e2.y - e0.y * e2.x);
            Vector2 d0 = new Vector2(Vector2.Dot(pq0, pq0), s * (v0.x * e0.y - v0.y * e0.x));
            Vector2 d1 = new Vector2(Vector2.Dot(pq1, pq1), s * (v1.x * e1.y - v1.y * e1.x));
            Vector2 d2 = new Vector2(Vector2.Dot(pq2, pq2), s * (v2.x * e2.y - v2.y * e2.x));
            float minDistSq = Mathf.Min(d0.x, Mathf.Min(d1.x, d2.x));
            float minCross = Mathf.Min(d0.y, Mathf.Min(d1.y, d2.y));
            return -Mathf.Sqrt(minDistSq) * Mathf.Sign(minCross);
        }

        // ==================== UI FACTORY HELPERS ====================

        private static GameObject CreateUIObject(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static GameObject CreatePanel(string name, Transform parent, Color color,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            var go = CreateUIObject(name, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var img = go.AddComponent<Image>();
            img.sprite = MaterialLibrary.WhiteSprite;
            img.color = color;
            return go;
        }

        private static GameObject CreateGlassCard(string name, Transform parent,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            var go = CreatePanel(name, parent, new Color(0.06f, 0.08f, 0.13f, 0.86f),
                anchorMin, anchorMax, pivot, pos, size);
            AddOutline(go, new Color(1f, 1f, 1f, 0.14f), 1.5f);
            return go;
        }

        private static void AddAccentStrip(Transform card, Color color, bool top)
        {
            var strip = CreateUIObject("AccentStrip", card);
            var rt = strip.GetComponent<RectTransform>();
            rt.anchorMin = top ? new Vector2(0f, 1f) : new Vector2(0f, 0f);
            rt.anchorMax = top ? new Vector2(1f, 1f) : new Vector2(1f, 0f);
            rt.pivot = top ? new Vector2(0.5f, 1f) : new Vector2(0.5f, 0f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(0f, 5f);

            var img = strip.AddComponent<Image>();
            img.sprite = MaterialLibrary.WhiteSprite;
            img.color = color;
        }

        private static Text CreateText(string name, Transform parent, string content, int fontSize, Font font,
            Color color, TextAnchor align, Vector2 pos, Vector2 size, Vector2 anchor)
        {
            var go = CreateUIObject(name, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = anchor;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var txt = go.AddComponent<Text>();
            txt.text = content;
            txt.font = font;
            txt.fontSize = fontSize;
            txt.color = color;
            txt.alignment = align;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.raycastTarget = false;
            return txt;
        }

        private Button CreateButton(string name, Transform parent, string label, Vector2 anchor, Vector2 pos, Vector2 size,
            Color bgColor, int fontSize, UnityEngine.Events.UnityAction onClick)
        {
            var go = CreatePanel(name, parent, bgColor, anchor, anchor, new Vector2(0.5f, 0.5f), pos, size);
            var btn = go.AddComponent<Button>();
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f);
            colors.pressedColor = new Color(0.85f, 0.85f, 0.85f, 1f);
            btn.colors = colors;
            btn.onClick.AddListener(onClick);

            CreateText("Label", go.transform, label, fontSize, _boldFont, Color.white,
                TextAnchor.MiddleCenter, Vector2.zero, size, new Vector2(0.5f, 0.5f));

            return btn;
        }

        private static void AddOutline(GameObject go, Color color, float dist)
        {
            var ol = go.AddComponent<Outline>();
            ol.effectColor = color;
            ol.effectDistance = new Vector2(dist, -dist);
        }
    }
}
