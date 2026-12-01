using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace RacingGame
{
    public struct HudSpritePack
    {
        public Sprite CircleDisc;
        public Sprite RadarRing;
        public Sprite Beacon;
        public Sprite GlowLine;
        public Sprite TachSegment;
        public Sprite TachGlow;
        public Sprite InnerArc;
        public Sprite GearIcon;
        public Sprite PlayerArrow;
        public Sprite RivalMarker;
    }

    /// <summary>
    /// Reusable neon arcade racing HUD bound to a specific player (Player 1 on Display 1 or Player 2 on Display 2 / Split-Screen).
    /// Displays Place, Lap Splits, Heading-Up Circular Radar, Curved Segmented Arc Speedometer, Boost bar,
    /// Countdown, per-player Lap/Finish banners, and Wrong-Way alert.
    /// </summary>
    public class PlayerHudView
    {
        private readonly RaceManager _race;
        private readonly int _playerIndex;
        private readonly Font _font;
        private readonly Font _boldFont;
        private readonly HudSpritePack _sprites;

        public GameObject Root { get; private set; }
        public RectTransform RootRect { get; private set; }

        // Corner containers for dynamic split-screen vs full-screen scaling
        private RectTransform _topRightRect;
        private RectTransform _bottomLeftRect;
        private RectTransform _bottomRightRect;
        private GameObject _playerBadgeObj;
        private Text _playerBadgeText;

        // Top-right place & lap splits
        private Text _placeCurrentText;
        private Text _placeTotalText;
        private Text _currentLapSplitText;
        private Text[] _completedLapTexts;
        private const int MaxVisibleLapSplits = 5;

        // Bottom-left transparent floating GPS mini-map (exact bottom-left corner, Racing Master style!)
        private MinimapRibbonGraphic _minimapRibbon;
        private RectTransform _minimapMarkersRoot;
        private readonly List<(ArcadeCarController car, RectTransform dot, Image img, Color baseColor)> _rivalRadarDots =
            new List<(ArcadeCarController, RectTransform, Image, Color)>();
        private Text _radarTimerText;
        private const float RadarDiameter = 236f;

        // Bottom-right curved segmented arc speedometer
        private const int TachSegmentCount = 12;
        private const int RedlineStartIndex = 9;
        private const int BoostSegmentCount = 10;
        private Image[] _tachSegments;
        private Image[] _tachGlows;
        private Text _speedText;
        private Text _gearText;
        private Text _modeTitleText;
        private Text _escStatusText;
        private Image[] _boostSegments;

        // Center alerts
        private Text _countdownText;
        private Text _bannerText;
        private GameObject _wrongWayBadge;

        // Cached HUD display values to eliminate per-frame string GC & unnecessary UI Canvas mesh rebuilds
        private int _lastPlace = -1;
        private int _lastTotalCars = -1;
        private int _lastLapCentisec = -1;
        private int _lastCompletedLapCount = -1;
        private float _lastBestLapTime = -1f;
        private int _lastRadarSec = -1;
        private int _lastSpeedInt = -1;
        private int _lastGear = -99;
        private int _lastBoostState = -1;
        private string _lastCountdownStr = null;
        private string _lastBannerStr = null;
        private bool _lastWrongWay = false;

        public PlayerHudView(
            RaceManager race,
            int playerIndex,
            Transform parent,
            Font font,
            Font boldFont,
            HudSpritePack sprites,
            bool showSettingsButton,
            UnityEngine.Events.UnityAction onSettingsClick)
        {
            _race = race;
            _playerIndex = playerIndex;
            _font = font;
            _boldFont = boldFont;
            _sprites = sprites;

            Root = CreateUIObject($"HUDPanel_P{playerIndex}", parent);
            RootRect = Root.GetComponent<RectTransform>();
            StretchFull(RootRect);

            if (showSettingsButton && onSettingsClick != null)
            {
                BuildTopLeftSettingsButton(Root.transform, onSettingsClick);
            }
            BuildPlayerBadge(Root.transform, showSettingsButton);
            BuildTopRightPlaceAndLaps(Root.transform);
            BuildBottomLeftCircularRadar(Root.transform);
            BuildBottomRightArcSpeedometer(Root.transform);
            BuildCenterAlerts(Root.transform);
        }

        public void SetActive(bool active)
        {
            if (Root != null) Root.SetActive(active);
        }

        /// <summary>
        /// Configures this HUD's anchor rect (Full-Screen [0..1] for Dual Monitor / Single Player,
        /// or Left Half [0..0.5] / Right Half [0.5..1] for Split-Screen fallback).
        /// </summary>
        public void SetViewportLayout(float anchorMinX, float anchorMaxX, bool compactSplitScale, bool showPlayerTag)
        {
            if (RootRect != null)
            {
                RootRect.anchorMin = new Vector2(anchorMinX, 0f);
                RootRect.anchorMax = new Vector2(anchorMaxX, 1f);
                RootRect.offsetMin = Vector2.zero;
                RootRect.offsetMax = Vector2.zero;
            }

            float s = compactSplitScale ? 0.78f : 1.0f;
            if (_topRightRect != null) _topRightRect.localScale = Vector3.one * s;
            if (_bottomLeftRect != null) _bottomLeftRect.localScale = Vector3.one * s;
            if (_bottomRightRect != null) _bottomRightRect.localScale = Vector3.one * s;
            if (_playerBadgeObj != null) _playerBadgeObj.SetActive(showPlayerTag);
        }

        public void RefreshTrackTexture(Texture2D sharedTex, Vector2 mapMin, Vector2 mapSize, float radarMapSizePx)
        {
            // Live RawImage SDF MinimapRibbonGraphic reads directly from _race.Spline.Samples with zero texture baking!
            if (_minimapRibbon != null) _minimapRibbon.MarkDirty();
        }

        public void RebuildRadarDots()
        {
            if (_minimapMarkersRoot == null || _race == null) return;

            for (int i = 0; i < _rivalRadarDots.Count; i++)
            {
                if (_rivalRadarDots[i].dot != null)
                    Object.Destroy(_rivalRadarDots[i].dot.gameObject);
            }
            _rivalRadarDots.Clear();

            ArcadeCarController myCar = GetTrackedCar();
            for (int i = 0; i < _race.AllCars.Count; i++)
            {
                var car = _race.AllCars[i];
                if (car == null || car == myCar) continue;

                var dotGo = CreateUIObject($"RadarDot_{car.RacerName}", _minimapMarkersRoot);
                var drt = dotGo.GetComponent<RectTransform>();
                drt.anchorMin = new Vector2(0.5f, 0.5f);
                drt.anchorMax = new Vector2(0.5f, 0.5f);
                drt.pivot = new Vector2(0.5f, 0.5f);
                drt.sizeDelta = car.IsPlayer ? new Vector2(18f, 18f) : new Vector2(15f, 15f);

                var dImg = dotGo.AddComponent<Image>();
                dImg.sprite = _sprites.RivalMarker != null ? _sprites.RivalMarker : _sprites.CircleDisc;
                // Crisp white outlined rival circles (just like reference image); human P2/P1 gets distinct tint in MP!
                Color baseCol = car.IsPlayer
                    ? ((car.PlayerIndex == 1) ? new Color(1f, 0.25f, 0.35f, 1f) : new Color(0.22f, 0.92f, 1f, 1f))
                    : Color.white;
                dImg.color = baseCol;
                dImg.raycastTarget = false;
                _rivalRadarDots.Add((car, drt, dImg, baseCol));
            }
        }

        public void UpdateView()
        {
            if (Root == null || !Root.activeSelf || _race == null) return;
            var car = GetTrackedCar();
            if (car == null) return;

            UpdateTopRightWidget(car);
            UpdateBottomLeftRadar(car);
            UpdateBottomRightSpeedometer(car);
            UpdateCenterAlerts(car);
        }

        private ArcadeCarController GetTrackedCar()
        {
            return (_playerIndex == 2) ? _race.Player2Car : _race.PlayerCar;
        }

        private void BuildTopLeftSettingsButton(Transform parent, UnityEngine.Events.UnityAction onClick)
        {
            var btnGo = CreateUIObject("TopLeftSettingsBtn", parent);
            var rt = btnGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(30f, -26f);
            rt.sizeDelta = new Vector2(58f, 58f);

            var bg = btnGo.AddComponent<Image>();
            bg.sprite = _sprites.CircleDisc;
            bg.color = new Color(0.04f, 0.08f, 0.16f, 0.72f);

            var ringGo = CreateUIObject("SettingsRing", btnGo.transform);
            StretchFull(ringGo.GetComponent<RectTransform>());
            var ringImg = ringGo.AddComponent<Image>();
            ringImg.sprite = _sprites.RadarRing;
            ringImg.color = new Color(0.38f, 0.76f, 1f, 0.85f);
            ringImg.raycastTarget = false;

            var iconGo = CreateUIObject("GearIcon", btnGo.transform);
            var irt = iconGo.GetComponent<RectTransform>();
            irt.anchorMin = new Vector2(0.5f, 0.5f);
            irt.anchorMax = new Vector2(0.5f, 0.5f);
            irt.sizeDelta = new Vector2(30f, 30f);
            var iconImg = iconGo.AddComponent<Image>();
            iconImg.sprite = _sprites.GearIcon;
            iconImg.color = new Color(0.92f, 0.96f, 1f, 0.96f);
            iconImg.raycastTarget = false;

            var btn = btnGo.AddComponent<Button>();
            btn.targetGraphic = bg;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.25f, 1.35f, 1.5f, 1f);
            colors.pressedColor = new Color(0.8f, 0.9f, 1f, 1f);
            btn.colors = colors;
            btn.onClick.AddListener(onClick);
        }

        private void BuildPlayerBadge(Transform parent, bool hasSettingsBtnOnLeft)
        {
            float leftX = hasSettingsBtnOnLeft ? 102f : 30f;
            Color accent = (_playerIndex == 1)
                ? new Color(0.94f, 0.22f, 0.28f, 0.90f)
                : new Color(0.14f, 0.76f, 1.00f, 0.90f);

            _playerBadgeObj = CreatePanel($"PlayerBadge_P{_playerIndex}", parent,
                new Color(0.04f, 0.07f, 0.14f, 0.76f),
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(leftX, -32f), new Vector2(142f, 38f));
            var ol = _playerBadgeObj.AddComponent<Outline>();
            ol.effectColor = accent;
            ol.effectDistance = new Vector2(1.5f, -1.5f);

            _playerBadgeText = CreateText("BadgeLbl", _playerBadgeObj.transform,
                $"PLAYER {_playerIndex}", 19, _boldFont, accent, TextAnchor.MiddleCenter,
                Vector2.zero, new Vector2(134f, 32f), new Vector2(0.5f, 0.5f));
            _playerBadgeObj.SetActive(false);
        }

        private void BuildTopRightPlaceAndLaps(Transform parent)
        {
            var root = CreateUIObject("TopRightPlaceLaps", parent);
            _topRightRect = root.GetComponent<RectTransform>();
            _topRightRect.anchorMin = new Vector2(1f, 1f);
            _topRightRect.anchorMax = new Vector2(1f, 1f);
            _topRightRect.pivot = new Vector2(1f, 1f);
            _topRightRect.anchoredPosition = new Vector2(-42f, -26f);
            _topRightRect.sizeDelta = new Vector2(240f, 330f);

            var placeLabel = CreateText("PlaceLbl", root.transform, "Place", 20, _font,
                new Color(0.76f, 0.86f, 0.98f, 0.92f), TextAnchor.MiddleRight,
                new Vector2(0f, 0f), new Vector2(200f, 26f), new Vector2(1f, 1f));
            placeLabel.fontStyle = FontStyle.Italic;
            AddSoftShadow(placeLabel.gameObject, Color.black);

            _placeTotalText = CreateText("PlaceTotal", root.transform, "/10", 42, _boldFont,
                new Color(0.58f, 0.74f, 0.92f, 0.88f), TextAnchor.LowerRight,
                new Vector2(-4f, -34f), new Vector2(108f, 64f), new Vector2(1f, 1f));
            _placeTotalText.fontStyle = FontStyle.BoldAndItalic;
            AddSoftShadow(_placeTotalText.gameObject, new Color(0.05f, 0.15f, 0.35f, 0.85f));

            _placeCurrentText = CreateText("PlaceCur", root.transform, "10", 70, _boldFont,
                Color.white, TextAnchor.LowerRight,
                new Vector2(-88f, -24f), new Vector2(130f, 80f), new Vector2(1f, 1f));
            _placeCurrentText.fontStyle = FontStyle.BoldAndItalic;
            AddSoftShadow(_placeCurrentText.gameObject, new Color(0.18f, 0.45f, 0.95f, 0.75f));

            var divGo = CreateUIObject("PlaceDivider", root.transform);
            var divRt = divGo.GetComponent<RectTransform>();
            divRt.anchorMin = new Vector2(1f, 1f);
            divRt.anchorMax = new Vector2(1f, 1f);
            divRt.pivot = new Vector2(1f, 1f);
            divRt.anchoredPosition = new Vector2(0f, -112f);
            divRt.sizeDelta = new Vector2(170f, 4f);
            var divImg = divGo.AddComponent<Image>();
            divImg.sprite = _sprites.GlowLine;
            divImg.color = new Color(0.55f, 0.82f, 1f, 0.85f);
            divImg.raycastTarget = false;

            var lapsLbl = CreateText("LapsLbl", root.transform, "Laps:", 20, _font,
                new Color(0.76f, 0.86f, 0.98f, 0.92f), TextAnchor.MiddleRight,
                new Vector2(0f, -124f), new Vector2(200f, 26f), new Vector2(1f, 1f));
            lapsLbl.fontStyle = FontStyle.Italic;
            AddSoftShadow(lapsLbl.gameObject, Color.black);

            _currentLapSplitText = CreateText("CurrentLapSplit", root.transform, "0:00.00", 29, _boldFont,
                new Color(0.32f, 0.95f, 0.72f), TextAnchor.MiddleRight,
                new Vector2(-4f, -154f), new Vector2(200f, 34f), new Vector2(1f, 1f));
            _currentLapSplitText.fontStyle = FontStyle.BoldAndItalic;
            AddSoftShadow(_currentLapSplitText.gameObject, new Color(0.02f, 0.14f, 0.12f, 0.9f));

            _completedLapTexts = new Text[MaxVisibleLapSplits];
            for (int i = 0; i < MaxVisibleLapSplits; i++)
            {
                var t = CreateText($"LapSplitRow_{i}", root.transform, "", 23, _font,
                    new Color(0.62f, 0.80f, 1f, 0.92f), TextAnchor.MiddleRight,
                    new Vector2(-4f, -200f - i * 29f), new Vector2(190f, 28f), new Vector2(1f, 1f));
                t.fontStyle = FontStyle.Italic;
                AddSoftShadow(t.gameObject, new Color(0.02f, 0.08f, 0.25f, 0.9f));
                _completedLapTexts[i] = t;
            }
        }

        private void BuildBottomLeftCircularRadar(Transform parent)
        {
            // Keep exact bottom-left corner placement as requested!
            var container = CreateUIObject("BottomLeftRadarWidget", parent);
            _bottomLeftRect = container.GetComponent<RectTransform>();
            _bottomLeftRect.anchorMin = new Vector2(0f, 0f);
            _bottomLeftRect.anchorMax = new Vector2(0f, 0f);
            _bottomLeftRect.pivot = new Vector2(0f, 0f);
            _bottomLeftRect.anchoredPosition = new Vector2(44f, 36f);
            _bottomLeftRect.sizeDelta = new Vector2(RadarDiameter, RadarDiameter + 38f);

            // Transparent floating vector track area (NO dark circle backdrop, NO blue outer ring!)
            var mapArea = CreateUIObject("FloatingMinimapArea", container.transform);
            var maRt = mapArea.GetComponent<RectTransform>();
            maRt.anchorMin = new Vector2(0.5f, 1f);
            maRt.anchorMax = new Vector2(0.5f, 1f);
            maRt.pivot = new Vector2(0.5f, 1f);
            maRt.anchoredPosition = Vector2.zero;
            maRt.sizeDelta = new Vector2(RadarDiameter, RadarDiameter);

            // Crisp pure-white road line with dark charcoal outline & feathered radial fade (standard RawImage)
            var ribbonGo = CreateUIObject("MinimapRoadRibbon", mapArea.transform);
            StretchFull(ribbonGo.GetComponent<RectTransform>());
            var rawImg = ribbonGo.AddComponent<RawImage>();
            rawImg.color = Color.white;
            rawImg.raycastTarget = false;
            _minimapRibbon = ribbonGo.AddComponent<MinimapRibbonGraphic>();
            _minimapRibbon.Configure(viewRadiusMeters: 255f, pivotOffsetNormY: -0.20f, outlineHalfWidthTex: 6.0f, coreWidthRatio: 0.74f);

            // Rival markers layer (sits directly on top of the white ribbon)
            var markersGo = CreateUIObject("MinimapRivalMarkers", mapArea.transform);
            _minimapMarkersRoot = markersGo.GetComponent<RectTransform>();
            StretchFull(_minimapMarkersRoot);

            // Sleek Crimson-Red Directional Arrowhead for Player (pointing straight up in heading-up space!)
            float arrowY = _minimapRibbon.PivotOffsetNormY * (RadarDiameter * 0.5f);
            var playerArrowGo = CreateUIObject("PlayerArrowMarker", mapArea.transform);
            var paRt = playerArrowGo.GetComponent<RectTransform>();
            paRt.anchorMin = new Vector2(0.5f, 0.5f);
            paRt.anchorMax = new Vector2(0.5f, 0.5f);
            paRt.pivot = new Vector2(0.5f, 0.5f);
            paRt.anchoredPosition = new Vector2(0f, arrowY);
            paRt.sizeDelta = new Vector2(28f, 28f);
            var paImg = playerArrowGo.AddComponent<Image>();
            paImg.sprite = _sprites.PlayerArrow != null ? _sprites.PlayerArrow : _sprites.CircleDisc;
            paImg.color = (_playerIndex == 1)
                ? new Color(0.96f, 0.08f, 0.22f, 1f)  // Bold Racing Crimson Red (matching reference!)
                : new Color(0.10f, 0.88f, 1.00f, 1f); // Electric Cyan for Player 2
            paImg.raycastTarget = false;

            // Compact dark translucent race timer pill centered underneath the floating mini-map
            var pill = CreatePanel("RadarTimerPill", container.transform, new Color(0.03f, 0.05f, 0.10f, 0.68f),
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 2f), new Vector2(96f, 30f));

            _radarTimerText = CreateText("RadarTimerText", pill.transform, "00:00", 18, _boldFont,
                new Color(0.96f, 0.98f, 1f), TextAnchor.MiddleCenter,
                Vector2.zero, new Vector2(90f, 28f), new Vector2(0.5f, 0.5f));
            AddSoftShadow(_radarTimerText.gameObject, new Color(0f, 0f, 0f, 0.85f));
        }

        private void BuildBottomRightArcSpeedometer(Transform parent)
        {
            var container = CreateUIObject("BottomRightSpeedometer", parent);
            _bottomRightRect = container.GetComponent<RectTransform>();
            _bottomRightRect.anchorMin = new Vector2(1f, 0f);
            _bottomRightRect.anchorMax = new Vector2(1f, 0f);
            _bottomRightRect.pivot = new Vector2(1f, 0f);
            _bottomRightRect.anchoredPosition = new Vector2(-42f, 26f);
            _bottomRightRect.sizeDelta = new Vector2(340f, 320f);

            var vignette = CreateUIObject("GaugeVignette", container.transform);
            var vrt = vignette.GetComponent<RectTransform>();
            vrt.anchorMin = new Vector2(0.5f, 0.5f);
            vrt.anchorMax = new Vector2(0.5f, 0.5f);
            vrt.anchoredPosition = new Vector2(0f, 6f);
            vrt.sizeDelta = new Vector2(360f, 340f);
            var vImg = vignette.AddComponent<Image>();
            vImg.sprite = _sprites.Beacon;
            vImg.color = new Color(0.02f, 0.04f, 0.10f, 0.58f);
            vImg.raycastTarget = false;

            var arcCenter = CreateUIObject("ArcCenter", container.transform);
            var acRt = arcCenter.GetComponent<RectTransform>();
            acRt.anchorMin = new Vector2(0.5f, 0.5f);
            acRt.anchorMax = new Vector2(0.5f, 0.5f);
            acRt.anchoredPosition = new Vector2(0f, 20f);
            acRt.sizeDelta = new Vector2(290f, 290f);

            var innerArc = CreateUIObject("InnerGlowArc", arcCenter.transform);
            StretchFull(innerArc.GetComponent<RectTransform>());
            var innerArcImg = innerArc.AddComponent<Image>();
            innerArcImg.sprite = _sprites.InnerArc;
            innerArcImg.color = Color.white;
            innerArcImg.raycastTarget = false;

            _tachSegments = new Image[TachSegmentCount];
            _tachGlows = new Image[TachSegmentCount];
            for (int i = 0; i < TachSegmentCount; i++)
            {
                float angleZ = Mathf.Lerp(100f, -100f, (float)i / (TachSegmentCount - 1));
                bool isRedline = i >= RedlineStartIndex;

                var glowGo = CreateUIObject($"TachGlow_{i}", arcCenter.transform);
                var grt = glowGo.GetComponent<RectTransform>();
                StretchFull(grt);
                grt.localRotation = Quaternion.Euler(0f, 0f, angleZ);
                var gImg = glowGo.AddComponent<Image>();
                gImg.sprite = _sprites.TachGlow;
                gImg.color = isRedline ? new Color(1f, 0.12f, 0.28f, 0f) : new Color(0.28f, 0.65f, 1f, 0f);
                gImg.raycastTarget = false;
                _tachGlows[i] = gImg;

                var segGo = CreateUIObject($"TachSeg_{i}", arcCenter.transform);
                var srt = segGo.GetComponent<RectTransform>();
                StretchFull(srt);
                srt.localRotation = Quaternion.Euler(0f, 0f, angleZ);
                var sImg = segGo.AddComponent<Image>();
                sImg.sprite = _sprites.TachSegment;
                sImg.color = isRedline ? new Color(1f, 0.22f, 0.35f, 0.22f) : new Color(0.55f, 0.78f, 1f, 0.22f);
                sImg.raycastTarget = false;
                _tachSegments[i] = sImg;
            }

            CreateText("SpeedUnit", arcCenter.transform, "KM/H", 16, _boldFont,
                new Color(0.76f, 0.86f, 0.98f, 0.88f), TextAnchor.MiddleCenter,
                new Vector2(0f, 44f), new Vector2(100f, 24f), new Vector2(0.5f, 0.5f));

            _speedText = CreateText("SpeedNumber", arcCenter.transform, "0", 78, _boldFont,
                Color.white, TextAnchor.MiddleCenter,
                new Vector2(0f, -4f), new Vector2(210f, 84f), new Vector2(0.5f, 0.5f));
            AddSoftShadow(_speedText.gameObject, new Color(0.16f, 0.50f, 1f, 0.7f));

            var midLine = CreateUIObject("MidDivider", arcCenter.transform);
            var mlRt = midLine.GetComponent<RectTransform>();
            mlRt.anchorMin = new Vector2(0.5f, 0.5f);
            mlRt.anchorMax = new Vector2(0.5f, 0.5f);
            mlRt.anchoredPosition = new Vector2(0f, -54f);
            mlRt.sizeDelta = new Vector2(210f, 4f);
            var mlImg = midLine.AddComponent<Image>();
            mlImg.sprite = _sprites.GlowLine;
            mlImg.color = new Color(0.55f, 0.80f, 1f, 0.85f);
            mlImg.raycastTarget = false;

            var leftWing = CreateUIObject("LeftWingLine", arcCenter.transform);
            var lwRt = leftWing.GetComponent<RectTransform>();
            lwRt.anchorMin = new Vector2(0.5f, 0.5f);
            lwRt.anchorMax = new Vector2(0.5f, 0.5f);
            lwRt.anchoredPosition = new Vector2(-118f, -72f);
            lwRt.sizeDelta = new Vector2(60f, 4f);
            lwRt.localRotation = Quaternion.Euler(0f, 0f, 38f);
            var lwImg = leftWing.AddComponent<Image>();
            lwImg.sprite = _sprites.GlowLine;
            lwImg.color = new Color(0.45f, 0.78f, 1f, 0.9f);
            lwImg.raycastTarget = false;

            _modeTitleText = CreateText("ModeTitle", arcCenter.transform, "RACE", 22, _boldFont,
                new Color(1f, 0.22f, 0.28f), TextAnchor.MiddleCenter,
                new Vector2(0f, -74f), new Vector2(120f, 28f), new Vector2(0.5f, 0.5f));
            _modeTitleText.fontStyle = FontStyle.BoldAndItalic;
            AddSoftShadow(_modeTitleText.gameObject, new Color(0.8f, 0.05f, 0.1f, 0.75f));

            CreateText("ModeSub", arcCenter.transform, "Mode", 13, _font,
                new Color(0.86f, 0.90f, 0.96f, 0.85f), TextAnchor.MiddleCenter,
                new Vector2(0f, -94f), new Vector2(80f, 18f), new Vector2(0.5f, 0.5f));

            _gearText = CreateText("GearText", arcCenter.transform, "1", 34, _boldFont,
                new Color(0.92f, 0.96f, 1f), TextAnchor.MiddleCenter,
                new Vector2(-94f, -92f), new Vector2(54f, 40f), new Vector2(0.5f, 0.5f));
            _gearText.fontStyle = FontStyle.BoldAndItalic;
            AddSoftShadow(_gearText.gameObject, new Color(0.2f, 0.6f, 1f, 0.7f));

            _escStatusText = CreateText("EscStatus", arcCenter.transform, "ESC off", 20, _boldFont,
                new Color(1f, 0.68f, 0.18f, 0.35f), TextAnchor.MiddleCenter,
                new Vector2(84f, -92f), new Vector2(96f, 28f), new Vector2(0.5f, 0.5f));
            _escStatusText.fontStyle = FontStyle.Italic;
            AddSoftShadow(_escStatusText.gameObject, Color.black);

            var boostRow = CreateUIObject("BoostSegmentsRow", container.transform);
            var boostRt = boostRow.GetComponent<RectTransform>();
            boostRt.anchorMin = new Vector2(0.5f, 0f);
            boostRt.anchorMax = new Vector2(0.5f, 0f);
            boostRt.pivot = new Vector2(0.5f, 0f);
            boostRt.anchoredPosition = new Vector2(0f, 24f);
            boostRt.sizeDelta = new Vector2(210f, 10f);

            _boostSegments = new Image[BoostSegmentCount];
            float totalW = 210f;
            float gap = 4f;
            float segW = (totalW - gap * (BoostSegmentCount - 1)) / BoostSegmentCount;

            for (int i = 0; i < BoostSegmentCount; i++)
            {
                var seg = CreateUIObject($"BoostSeg_{i}", boostRow.transform);
                var srt = seg.GetComponent<RectTransform>();
                srt.anchorMin = new Vector2(0f, 0.5f);
                srt.anchorMax = new Vector2(0f, 0.5f);
                srt.pivot = new Vector2(0f, 0.5f);
                srt.anchoredPosition = new Vector2(i * (segW + gap), 0f);
                srt.sizeDelta = new Vector2(segW, 6f);
                var img = seg.AddComponent<Image>();
                img.sprite = MaterialLibrary.WhiteSprite;
                img.color = new Color(0.75f, 0.94f, 1f, 0.95f);
                img.raycastTarget = false;
                _boostSegments[i] = img;
            }

            CreateText("BoostLabel", container.transform, "BOOST", 13, _boldFont,
                new Color(0.78f, 0.90f, 1f, 0.85f), TextAnchor.MiddleCenter,
                new Vector2(0f, 6f), new Vector2(100f, 18f), new Vector2(0.5f, 0f));
        }

        private void BuildCenterAlerts(Transform parent)
        {
            _countdownText = CreateText("CountdownText", parent, "", 136, _boldFont, Color.white,
                TextAnchor.MiddleCenter, new Vector2(0f, 60f), new Vector2(500f, 180f), new Vector2(0.5f, 0.5f));
            var ol1 = _countdownText.gameObject.AddComponent<Outline>();
            ol1.effectColor = Color.black;
            ol1.effectDistance = new Vector2(4f, -4f);

            _bannerText = CreateText("BannerText", parent, "", 48, _boldFont, new Color(1f, 0.84f, 0.15f),
                TextAnchor.MiddleCenter, new Vector2(0f, 195f), new Vector2(720f, 80f), new Vector2(0.5f, 0.5f));
            var ol2 = _bannerText.gameObject.AddComponent<Outline>();
            ol2.effectColor = Color.black;
            ol2.effectDistance = new Vector2(3f, -3f);

            _wrongWayBadge = CreatePanel("WrongWayBadge", parent, new Color(0.85f, 0.1f, 0.12f, 0.92f),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 120f), new Vector2(320f, 64f));
            CreateText("WrongWayText", _wrongWayBadge.transform, "WRONG WAY!", 34, _boldFont, Color.white,
                TextAnchor.MiddleCenter, Vector2.zero, new Vector2(300f, 54f), new Vector2(0.5f, 0.5f));
            _wrongWayBadge.SetActive(false);
        }

        private void UpdateTopRightWidget(ArcadeCarController player)
        {
            if (_lastPlace != player.RacePosition)
            {
                _lastPlace = player.RacePosition;
                _placeCurrentText.text = _lastPlace.ToString();
            }

            int totalCars = _race.AllCars.Count;
            if (_lastTotalCars != totalCars)
            {
                _lastTotalCars = totalCars;
                _placeTotalText.text = $"/{totalCars}";
            }

            // Update live lap timer at 20 Hz (0.05s steps -> buttery smooth visual readout with 3x fewer string allocs & Canvas rebuilds!)
            float currentLapElapsed = Mathf.Max(0f, _race.RaceElapsedTime - player.CurrentLapStartTime);
            int lapCentisec = Mathf.FloorToInt(currentLapElapsed * 20f) * 5;
            if (_lastLapCentisec != lapCentisec)
            {
                _lastLapCentisec = lapCentisec;
                _currentLapSplitText.text = FormatShortSplit(currentLapElapsed);
            }

            var splits = player.CompletedLapTimes;
            if (_lastCompletedLapCount != splits.Count || !Mathf.Approximately(_lastBestLapTime, player.BestLapTime))
            {
                _lastCompletedLapCount = splits.Count;
                _lastBestLapTime = player.BestLapTime;
                for (int i = 0; i < _completedLapTexts.Length; i++)
                {
                    int splitIdx = splits.Count - 1 - i;
                    if (splitIdx >= 0)
                    {
                        float t = splits[splitIdx];
                        _completedLapTexts[i].text = FormatShortSplit(t);
                        bool isBest = Mathf.Abs(t - player.BestLapTime) < 0.02f;
                        _completedLapTexts[i].color = isBest
                            ? new Color(0.42f, 0.96f, 0.88f, 0.98f)
                            : new Color(0.58f, 0.76f, 1f, 0.86f);
                    }
                    else if (_completedLapTexts[i].text.Length > 0)
                    {
                        _completedLapTexts[i].text = "";
                    }
                }
            }
        }

        private void UpdateBottomLeftRadar(ArcadeCarController player)
        {
            if (_minimapRibbon != null)
            {
                _minimapRibbon.UpdateTrackView(_race.Spline, player.transform.position, player.transform.eulerAngles.y);

                for (int i = 0; i < _rivalRadarDots.Count; i++)
                {
                    var (car, dot, img, baseColor) = _rivalRadarDots[i];
                    if (car == null || dot == null || img == null) continue;

                    Vector2 localPx = _minimapRibbon.WorldToLocalPx(car.transform.position, out float normDist);
                    float alpha = 1f - MinimapRibbonGraphic.SmoothStep01(0.60f, 0.95f, normDist);
                    bool visible = alpha > 0.02f;
                    if (dot.gameObject.activeSelf != visible) dot.gameObject.SetActive(visible);
                    if (visible)
                    {
                        dot.anchoredPosition = localPx;
                        Color c = baseColor;
                        c.a = alpha;
                        img.color = c;
                    }
                }
            }

            int totalSecs = Mathf.FloorToInt(Mathf.Max(0f, _race.RaceElapsedTime));
            if (_lastRadarSec != totalSecs)
            {
                _lastRadarSec = totalSecs;
                int mins = totalSecs / 60;
                int secs = totalSecs % 60;
                _radarTimerText.text = $"{mins:00}:{secs:00}";
            }
        }

        private void UpdateBottomRightSpeedometer(ArcadeCarController player)
        {
            int speedInt = Mathf.RoundToInt(player.SpeedKmh);
            if (_lastSpeedInt != speedInt)
            {
                _lastSpeedInt = speedInt;
                _speedText.text = speedInt.ToString();
            }

            if (_lastGear != player.CurrentGear)
            {
                _lastGear = player.CurrentGear;
                _gearText.text = _lastGear < 0 ? "R" : _lastGear.ToString();
            }

            float rpmVal = Mathf.Clamp01(player.NormalizedRPM);
            float litCount = Mathf.Lerp(1.2f, TachSegmentCount, rpmVal);

            for (int i = 0; i < TachSegmentCount; i++)
            {
                bool isRedline = i >= RedlineStartIndex;
                float fill = Mathf.Clamp01(litCount - i);

                if (isRedline)
                {
                    _tachSegments[i].color = Color.Lerp(
                        new Color(1f, 0.22f, 0.34f, 0.16f),
                        new Color(1f, 0.25f, 0.38f, 0.98f),
                        fill);
                    _tachGlows[i].color = new Color(1f, 0.10f, 0.26f, fill * 0.62f);
                }
                else
                {
                    _tachSegments[i].color = Color.Lerp(
                        new Color(0.55f, 0.78f, 1f, 0.16f),
                        new Color(0.76f, 0.90f, 1f, 0.98f),
                        fill);
                    _tachGlows[i].color = new Color(0.24f, 0.62f, 1f, fill * 0.48f);
                }
            }

            int boostState = player.IsBoosting ? 1 : 0;
            if (_lastBoostState != boostState)
            {
                _lastBoostState = boostState;
                if (player.IsBoosting)
                {
                    _modeTitleText.text = "BOOST";
                    _modeTitleText.color = new Color(0.28f, 0.94f, 1f);
                }
                else
                {
                    _modeTitleText.text = "RACE";
                    _modeTitleText.color = new Color(1f, 0.24f, 0.30f);
                }
            }

            bool drifting = player.IsDrifting && _race.State == RaceState.Racing;
            float driftPulse = drifting ? (0.85f + Mathf.Sin(Time.time * 14f) * 0.15f) : 0.32f;
            _escStatusText.color = new Color(1f, 0.70f, 0.18f, driftPulse);

            float boostSegmentsLit = player.NormalizedNitro * BoostSegmentCount;
            for (int i = 0; i < BoostSegmentCount; i++)
            {
                float f = Mathf.Clamp01(boostSegmentsLit - i);
                Color litCol = player.IsBoosting
                    ? new Color(0.32f, 0.96f, 1f, 1f)
                    : new Color(0.84f, 0.93f, 1f, 0.95f);
                Color dimCol = new Color(0.45f, 0.62f, 0.80f, 0.18f);
                _boostSegments[i].color = Color.Lerp(dimCol, litCol, f);
            }
        }

        private void UpdateCenterAlerts(ArcadeCarController player)
        {
            string cdText = _race.CountdownText;
            bool showCountdown = !string.IsNullOrEmpty(cdText);
            if (_countdownText.gameObject.activeSelf != showCountdown)
                _countdownText.gameObject.SetActive(showCountdown);
            if (showCountdown)
            {
                if (_lastCountdownStr != cdText)
                {
                    _lastCountdownStr = cdText;
                    _countdownText.text = cdText;
                    _countdownText.color = cdText == "GO!"
                        ? new Color(0.2f, 1f, 0.4f)
                        : Color.white;
                }
                float scale = 1f + _race.CountdownPopTimer * 0.45f;
                _countdownText.rectTransform.localScale = Vector3.one * scale;
            }
            else
            {
                _lastCountdownStr = null;
            }

            string msg = _race.GetPlayerBanner(_playerIndex);
            bool showBanner = !string.IsNullOrEmpty(msg);
            if (_bannerText.gameObject.activeSelf != showBanner)
                _bannerText.gameObject.SetActive(showBanner);
            if (showBanner && _lastBannerStr != msg)
            {
                _lastBannerStr = msg;
                _bannerText.text = msg;
            }
            else if (!showBanner)
            {
                _lastBannerStr = null;
            }

            bool wrongWay = player.IsWrongWay && _race.State == RaceState.Racing && !player.HasFinished;
            if (_lastWrongWay != wrongWay || _wrongWayBadge.activeSelf != wrongWay)
            {
                _lastWrongWay = wrongWay;
                _wrongWayBadge.SetActive(wrongWay);
            }
        }

        private static string FormatShortSplit(float seconds)
        {
            if (seconds < 0f || seconds > 36000f) return "0:00.00";
            int mins = Mathf.FloorToInt(seconds / 60f);
            int secs = Mathf.FloorToInt(seconds % 60f);
            int hundredths = Mathf.FloorToInt((seconds * 100f) % 100f);
            return $"{mins}:{secs:00}.{hundredths:00}";
        }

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

        private static void AddSoftShadow(GameObject go, Color color)
        {
            var sh = go.AddComponent<Shadow>();
            sh.effectColor = color;
            sh.effectDistance = new Vector2(2f, -2f);
        }
    }
}
