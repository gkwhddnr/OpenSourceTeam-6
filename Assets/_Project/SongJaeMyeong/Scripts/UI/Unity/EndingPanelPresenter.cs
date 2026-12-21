using System;
using System.Collections.Generic;
using OpenSourceTeam6.UI.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace OpenSourceTeam6.UI.Unity
{
    /// <summary>
    /// 하루 마감 또는 7일차 종료 후 출력되는 엔딩 화면(EndingPanel) 프리젠터.
    /// 추후 2D 애니메이션/3D 녹화 영상이 들어갈 컷신 슬롯과
    /// 엔딩 4종(노말엔딩 1·2 / 실패엔딩 1·2) × 알바 성격·스트레스 기반 텍스트를 표시한다.
    /// </summary>
    public sealed class EndingPanelPresenter : MonoBehaviour
    {
        [SerializeField] private GameObject _panelRoot;
        [SerializeField] private Image _headerBanner;
        [SerializeField] private Text _headerTitleText;
        [SerializeField] private Text _conditionSummaryText;
        [SerializeField] private Text _cutscenePlaceholderText;
        [SerializeField] private Text _personaSummaryText;
        [SerializeField] private Text _narrativeBodyText;

        [Header("Demo Quick Preview Buttons (4 Endings)")]
        [SerializeField] private Button _previewNormal1Button;
        [SerializeField] private Button _previewNormal2Button;
        [SerializeField] private Button _previewBad1Button;
        [SerializeField] private Button _previewBad2Button;

        [Header("Navigation Buttons")]
        [SerializeField] private Button _retryGameButton;
        [SerializeField] private Button _returnLobbyButton;

        private IStoreAudioPlayer _audioPlayer;
        private EmployeePersonaSetupData _currentPersona = EmployeePersonaPresets.CreatePreset1();
        private int _currentTargetBalanceWon = 15000;
        private bool _currentUsesSalesTarget = false;
        private bool _appliedReadabilityBoost;
        private bool _narrativeScrollInitialized;
        private ScrollRect _narrativeScrollRect;
        private RectTransform _narrativeViewport;
        private RectTransform _narrativeContent;
        private Scrollbar _narrativeScrollbar;
        private float _lastViewportWidth;
        private Button _viewCinematicButton;
        private GameOverRetryButtons _retryOptions;
        private bool _showRetryOptions;
        private readonly List<GameObject> _hiddenPreviewButtons = new(4);
        private Vector2 _defaultLobbyButtonPosition;
        private Vector2 _defaultLobbyButtonSize;
        private float? _defaultCutsceneCaptionBottomInset;

        public bool IsVisible => (_panelRoot != null ? _panelRoot : gameObject).activeSelf;
        public StoreEndingType CurrentEndingType { get; private set; }

        public event Action RetryClicked;
        public event Action ReturnLobbyClicked;
        public event Action ViewCinematicRequested;
        public event Action<StoreEndingType, StoreEndingReport> PreviewEndingSelected;

        public void BindAudioPlayer(IStoreAudioPlayer audioPlayer)
        {
            _audioPlayer = audioPlayer;
        }

        public static bool IsFailureEnding(StoreEndingType endingType) =>
            endingType == StoreEndingType.BadEnding1_TargetShortfall ||
            endingType == StoreEndingType.BadEnding2_StressOverflow ||
            endingType == StoreEndingType.BadEnding3_Arsonist;

        public void ConfigureRetryOptions(int dayNumber, bool canRetryCurrent, bool canRetryPrevious, Action<GameOverRetryChoice> onRetry)
        {
            _showRetryOptions = dayNumber > 0 && onRetry != null;
            if (isActiveAndEnabled) ApplyPreviewButtonsVisibility();

            RectTransform lobbyRect = _returnLobbyButton != null ? (RectTransform)_returnLobbyButton.transform : null;
            if (_retryOptions == null)
            {
                if (!_showRetryOptions) return;

                Transform parent = lobbyRect != null ? lobbyRect.parent : (_panelRoot != null ? _panelRoot.transform : transform);
                _retryOptions = new GameOverRetryButtons(parent, _headerTitleText != null ? _headerTitleText.font : null, 20);
                var row = _retryOptions.Root;
                row.anchorMin = row.anchorMax = row.pivot = new Vector2(0.5f, 0f);
                row.anchoredPosition = new Vector2(-118f, 24f);
                row.sizeDelta = new Vector2(644f, 54f);
                if (lobbyRect != null)
                {
                    _defaultLobbyButtonPosition = lobbyRect.anchoredPosition;
                    _defaultLobbyButtonSize = lobbyRect.sizeDelta;
                }
            }

            if (lobbyRect != null)
            {
                lobbyRect.anchoredPosition = _showRetryOptions ? new Vector2(336f, 24f) : _defaultLobbyButtonPosition;
                lobbyRect.sizeDelta = _showRetryOptions ? new Vector2(212f, 54f) : _defaultLobbyButtonSize;
            }

            Action<GameOverRetryChoice> callback = null;
            if (_showRetryOptions)
            {
                callback = choice =>
                {
                    _audioPlayer?.PlaySfx(StoreSfxId.UiClick);
                    onRetry(choice);
                };
            }

            _retryOptions.Configure(_showRetryOptions && canRetryCurrent, _showRetryOptions && dayNumber > 1 && canRetryPrevious, callback);
        }

        private void ApplyPreviewButtonsVisibility()
        {
            if (!_showRetryOptions)
            {
                RestorePreviewButtons();
                return;
            }

            HidePreviewButton(_previewNormal1Button);
            HidePreviewButton(_previewNormal2Button);
            HidePreviewButton(_previewBad1Button);
            HidePreviewButton(_previewBad2Button);
        }

        private void HidePreviewButton(Button button)
        {
            if (button == null || !button.gameObject.activeSelf) return;

            _hiddenPreviewButtons.Add(button.gameObject);
            button.gameObject.SetActive(false);
        }

        private void RestorePreviewButtons()
        {
            foreach (GameObject button in _hiddenPreviewButtons)
            {
                if (button != null) button.SetActive(true);
            }
            _hiddenPreviewButtons.Clear();
        }

        private void OnEnable()
        {
            if (_previewNormal1Button != null)
            {
                _previewNormal1Button.onClick.AddListener(HandlePreviewNormal1Clicked);
            }

            if (_previewNormal2Button != null)
            {
                _previewNormal2Button.onClick.AddListener(HandlePreviewNormal2Clicked);
            }

            if (_previewBad1Button != null)
            {
                _previewBad1Button.onClick.AddListener(HandlePreviewBad1Clicked);
            }

            if (_previewBad2Button != null)
            {
                _previewBad2Button.onClick.AddListener(HandlePreviewBad2Clicked);
            }

            if (_retryGameButton != null)
            {
                _retryGameButton.onClick.AddListener(HandleRetryClicked);
                _retryGameButton.gameObject.SetActive(false);
            }

            if (_returnLobbyButton != null)
            {
                _returnLobbyButton.onClick.AddListener(HandleReturnLobbyClicked);
                Text lobbyLabel = _returnLobbyButton.GetComponentInChildren<Text>(true);
                if (lobbyLabel != null)
                {
                    lobbyLabel.text = "메인 화면으로";
                }
            }

            ApplyPreviewButtonsVisibility();
            ApplyCrispTypography();
        }

        private void OnDisable()
        {
            RestorePreviewButtons();

            if (_previewNormal1Button != null)
            {
                _previewNormal1Button.onClick.RemoveListener(HandlePreviewNormal1Clicked);
            }

            if (_previewNormal2Button != null)
            {
                _previewNormal2Button.onClick.RemoveListener(HandlePreviewNormal2Clicked);
            }

            if (_previewBad1Button != null)
            {
                _previewBad1Button.onClick.RemoveListener(HandlePreviewBad1Clicked);
            }

            if (_previewBad2Button != null)
            {
                _previewBad2Button.onClick.RemoveListener(HandlePreviewBad2Clicked);
            }

            if (_retryGameButton != null)
            {
                _retryGameButton.onClick.RemoveListener(HandleRetryClicked);
            }

            if (_returnLobbyButton != null)
            {
                _returnLobbyButton.onClick.RemoveListener(HandleReturnLobbyClicked);
            }
        }

        private void Update()
        {
            if (!IsVisible || _narrativeScrollRect == null)
            {
                return;
            }

            if (_narrativeViewport != null && Mathf.Abs(_narrativeViewport.rect.width - _lastViewportWidth) > 1f)
            {
                RefreshNarrativeScrollLayout(resetToTop: false);
            }

            if (_narrativeScrollbar == null || !_narrativeScrollbar.gameObject.activeSelf)
            {
                return;
            }

            Keyboard kb = Keyboard.current;
            if (kb == null)
            {
                return;
            }

            float pos = _narrativeScrollRect.verticalNormalizedPosition;
            if (kb.pageUpKey.wasPressedThisFrame)
            {
                _narrativeScrollRect.verticalNormalizedPosition = Mathf.Clamp01(pos + 0.35f);
            }
            else if (kb.pageDownKey.wasPressedThisFrame)
            {
                _narrativeScrollRect.verticalNormalizedPosition = Mathf.Clamp01(pos - 0.35f);
            }
            else if (kb.upArrowKey.isPressed)
            {
                _narrativeScrollRect.verticalNormalizedPosition = Mathf.Clamp01(pos + 1.4f * UnityEngine.Time.unscaledDeltaTime);
            }
            else if (kb.downArrowKey.isPressed)
            {
                _narrativeScrollRect.verticalNormalizedPosition = Mathf.Clamp01(pos - 1.4f * UnityEngine.Time.unscaledDeltaTime);
            }
        }

        public void SetVisible(bool isVisible)
        {
            GameObject target = _panelRoot != null ? _panelRoot : gameObject;
            if (target.activeSelf != isVisible)
            {
                target.SetActive(isVisible);
            }

            if (isVisible)
            {
                ApplyCrispTypography();
            }
        }

        private void ApplyCrispTypography()
        {
            GameObject root = _panelRoot != null ? _panelRoot : gameObject;
            if (root == null || !root.activeInHierarchy)
            {
                return;
            }

            EnsureScrollableNarrativeArea();

            if (!_appliedReadabilityBoost)
            {
                _appliedReadabilityBoost = true;
                BoostMinFontSize(_conditionSummaryText, 18);
                BoostButtonLabelMinFontSize(_previewNormal1Button, 18);
                BoostButtonLabelMinFontSize(_previewNormal2Button, 18);
                BoostButtonLabelMinFontSize(_previewBad1Button, 18);
                BoostButtonLabelMinFontSize(_previewBad2Button, 18);
                BoostButtonLabelMinFontSize(_retryGameButton, 22);
                BoostButtonLabelMinFontSize(_returnLobbyButton, 22);
            }

            UiCrispTypographyUtility.ApplyToHierarchy(root);
            RefreshNarrativeScrollLayout(resetToTop: false);
        }

        private void EnsureScrollableNarrativeArea()
        {
            if (_narrativeScrollInitialized)
            {
                return;
            }

            if (_personaSummaryText == null && _narrativeBodyText == null)
            {
                return;
            }

            Transform boxTransform = _narrativeBodyText != null
                ? _narrativeBodyText.transform.parent
                : _personaSummaryText.transform.parent;
            if (boxTransform == null)
            {
                return;
            }

            Image boxImage = boxTransform.GetComponent<Image>();
            if (boxImage != null)
            {
                boxImage.raycastTarget = true;
            }

            RectTransform viewportRt = FindChildRect(boxTransform, "EndingNarrativeScrollViewport");
            if (viewportRt == null)
            {
                GameObject viewportObj = new GameObject("EndingNarrativeScrollViewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
                viewportRt = viewportObj.GetComponent<RectTransform>();
                viewportRt.SetParent(boxTransform, worldPositionStays: false);
                Image viewportImg = viewportObj.GetComponent<Image>();
                viewportImg.color = Color.clear;
                viewportImg.raycastTarget = true;
            }
            else if (viewportRt.GetComponent<RectMask2D>() == null)
            {
                viewportRt.gameObject.AddComponent<RectMask2D>();
            }

            viewportRt.anchorMin = Vector2.zero;
            viewportRt.anchorMax = Vector2.one;
            viewportRt.pivot = new Vector2(0.5f, 0.5f);
            viewportRt.offsetMin = Vector2.zero;
            viewportRt.offsetMax = new Vector2(-18f, 0f);
            _narrativeViewport = viewportRt;

            RectTransform contentRt = FindChildRect(viewportRt, "EndingNarrativeScrollContent");
            if (contentRt == null)
            {
                GameObject contentObj = new GameObject("EndingNarrativeScrollContent", typeof(RectTransform));
                contentRt = contentObj.GetComponent<RectTransform>();
                contentRt.SetParent(viewportRt, worldPositionStays: false);
            }

            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.anchoredPosition = Vector2.zero;
            contentRt.sizeDelta = new Vector2(0f, 224f);
            _narrativeContent = contentRt;

            ConfigureScrollableCrispText(_personaSummaryText, contentRt, supersampledFontSize: 36, lineSpacing: 1.25f);
            ConfigureScrollableCrispText(_narrativeBodyText, contentRt, supersampledFontSize: 38, lineSpacing: 1.38f);

            RectTransform scrollbarRt = FindChildRect(boxTransform, "EndingNarrativeScrollbar");
            Scrollbar scrollbar = scrollbarRt != null ? scrollbarRt.GetComponent<Scrollbar>() : null;
            if (scrollbar == null)
            {
                GameObject scrollbarObj = new GameObject("EndingNarrativeScrollbar", typeof(RectTransform), typeof(Image), typeof(Scrollbar));
                scrollbarRt = scrollbarObj.GetComponent<RectTransform>();
                scrollbarRt.SetParent(boxTransform, worldPositionStays: false);
                scrollbarRt.anchorMin = new Vector2(1f, 0f);
                scrollbarRt.anchorMax = new Vector2(1f, 1f);
                scrollbarRt.pivot = new Vector2(1f, 0.5f);
                scrollbarRt.offsetMin = new Vector2(-14f, 10f);
                scrollbarRt.offsetMax = new Vector2(-6f, -10f);

                Image trackImage = scrollbarObj.GetComponent<Image>();
                trackImage.color = new Color(1f, 1f, 1f, 0.12f);

                RectTransform slidingArea = CreateFullStretchRect("SlidingArea", scrollbarRt);
                RectTransform handleRt = CreateFullStretchRect("Handle", slidingArea);
                Image handleImg = handleRt.gameObject.AddComponent<Image>();
                handleImg.color = new Color(0.70f, 0.80f, 0.94f, 0.72f);

                scrollbar = scrollbarObj.GetComponent<Scrollbar>();
                scrollbar.direction = Scrollbar.Direction.BottomToTop;
                scrollbar.handleRect = handleRt;
                scrollbar.targetGraphic = handleImg;
                Navigation nav = scrollbar.navigation;
                nav.mode = Navigation.Mode.None;
                scrollbar.navigation = nav;
                ColorBlock colors = scrollbar.colors;
                colors.normalColor = new Color(0.70f, 0.80f, 0.94f, 0.72f);
                colors.highlightedColor = new Color(0.84f, 0.91f, 1f, 0.92f);
                colors.pressedColor = new Color(0.56f, 0.70f, 0.88f, 1f);
                scrollbar.colors = colors;
            }
            _narrativeScrollbar = scrollbar;

            ScrollRect scrollRect = boxTransform.GetComponent<ScrollRect>();
            if (scrollRect == null)
            {
                scrollRect = boxTransform.gameObject.AddComponent<ScrollRect>();
            }
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.inertia = true;
            scrollRect.decelerationRate = 0.12f;
            scrollRect.scrollSensitivity = 32f;
            scrollRect.viewport = _narrativeViewport;
            scrollRect.content = _narrativeContent;
            scrollRect.verticalScrollbar = _narrativeScrollbar;
            scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            _narrativeScrollRect = scrollRect;

            _narrativeScrollInitialized = true;
        }

        private static void ConfigureScrollableCrispText(Text txt, RectTransform contentRt, int supersampledFontSize, float lineSpacing)
        {
            if (txt == null)
            {
                return;
            }

            if (txt.transform.parent != contentRt)
            {
                txt.transform.SetParent(contentRt, worldPositionStays: false);
            }

            txt.fontStyle = FontStyle.Normal;
            Shadow[] shadows = txt.GetComponents<Shadow>();
            for (int i = 0; i < shadows.Length; i++)
            {
                if (shadows[i] != null && !(shadows[i] is Outline))
                {
                    shadows[i].enabled = false;
                }
            }

            txt.alignment = TextAnchor.UpperLeft;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.lineSpacing = lineSpacing;
            txt.fontSize = supersampledFontSize;

            RectTransform rt = txt.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.localScale = new Vector3(0.5f, 0.5f, 1f);
        }

        private void RefreshNarrativeScrollLayout(bool resetToTop)
        {
            if (!_narrativeScrollInitialized || _narrativeViewport == null || _narrativeContent == null)
            {
                return;
            }

            Canvas.ForceUpdateCanvases();

            float viewportWidth = _narrativeViewport.rect.width;
            if (viewportWidth < 100f)
            {
                viewportWidth = 870f;
            }

            float viewportHeight = _narrativeViewport.rect.height;
            if (viewportHeight < 50f)
            {
                viewportHeight = 224f;
            }

            _lastViewportWidth = viewportWidth;

            const float leftPad = 22f;
            const float rightPad = 14f;
            const float topPad = 14f;
            const float bottomPad = 16f;
            const float sectionGap = 12f;
            const float textScale = 0.5f;

            float visualWidth = Mathf.Max(200f, viewportWidth - leftPad - rightPad);
            float localWidth = visualWidth / textScale;
            float yCursor = topPad;

            if (_personaSummaryText != null)
            {
                float summaryLocalHeight = MeasureLocalPreferredHeight(_personaSummaryText, localWidth);
                RectTransform rt = _personaSummaryText.rectTransform;
                rt.anchoredPosition = new Vector2(leftPad, -yCursor);
                rt.sizeDelta = new Vector2(localWidth, summaryLocalHeight + 8f);
                yCursor += summaryLocalHeight * textScale + sectionGap;
            }

            if (_narrativeBodyText != null)
            {
                float bodyLocalHeight = MeasureLocalPreferredHeight(_narrativeBodyText, localWidth);
                RectTransform rt = _narrativeBodyText.rectTransform;
                rt.anchoredPosition = new Vector2(leftPad, -yCursor);
                rt.sizeDelta = new Vector2(localWidth, bodyLocalHeight + 12f);
                yCursor += bodyLocalHeight * textScale + bottomPad;
            }

            float totalHeight = Mathf.Max(viewportHeight, yCursor);
            _narrativeContent.sizeDelta = new Vector2(0f, totalHeight);

            if (_narrativeScrollbar != null)
            {
                _narrativeScrollbar.gameObject.SetActive(yCursor > viewportHeight + 2f);
            }

            Canvas.ForceUpdateCanvases();

            if (resetToTop && _narrativeScrollRect != null)
            {
                _narrativeScrollRect.velocity = Vector2.zero;
                _narrativeScrollRect.verticalNormalizedPosition = 1f;
            }
        }

        private static float MeasureLocalPreferredHeight(Text txt, float localWidth)
        {
            TextGenerationSettings settings = txt.GetGenerationSettings(new Vector2(localWidth, 0f));
            float ppu = Mathf.Max(0.01f, txt.pixelsPerUnit);
            return txt.cachedTextGeneratorForLayout.GetPreferredHeight(txt.text ?? string.Empty, settings) / ppu;
        }

        private static RectTransform FindChildRect(Transform parent, string childName)
        {
            Transform found = parent != null ? parent.Find(childName) : null;
            return found != null ? found.GetComponent<RectTransform>() : null;
        }

        private static RectTransform CreateFullStretchRect(string name, Transform parent)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform));
            RectTransform rt = obj.GetComponent<RectTransform>();
            rt.SetParent(parent, worldPositionStays: false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return rt;
        }

        private static void BoostMinFontSize(Text txt, int minSize)
        {
            if (txt != null && txt.fontSize < minSize)
            {
                txt.fontSize = minSize;
            }
        }

        private static void BoostButtonLabelMinFontSize(Button btn, int minSize)
        {
            if (btn == null)
            {
                return;
            }

            Text label = btn.GetComponentInChildren<Text>(true);
            BoostMinFontSize(label, minSize);
        }

        public void RenderEnding(DaySettlementResult settlement, EmployeePersonaSetupData persona)
        {
            _currentPersona = persona;
            _currentUsesSalesTarget = settlement.UsesSalesRevenueTarget;
            _currentTargetBalanceWon = settlement.EffectiveTargetWon > 0 ? settlement.EffectiveTargetWon : 10000;
            StoreEndingReport report = StoreEndingRules.EvaluateAndBuildReport(settlement, persona);
            RenderReport(report);
        }

        public void RenderSpecialEnding(
            StoreEndingType endingType,
            EmployeePersonaSetupData persona,
            float endingStress,
            int finalBalanceWon,
            int targetBalanceWon,
            bool usesSalesTarget)
        {
            _currentPersona = persona;
            _currentUsesSalesTarget = usesSalesTarget;
            _currentTargetBalanceWon = targetBalanceWon > 0 ? targetBalanceWon : 10000;
            StoreEndingReport report = StoreEndingRules.BuildReport(
                endingType,
                persona,
                endingStress,
                finalBalanceWon,
                _currentTargetBalanceWon,
                usesSalesTarget);
            RenderReport(report);
        }

        public void RenderReport(StoreEndingReport report)
        {
            ApplyCrispTypography();
            CurrentEndingType = report.EndingType;
            if (!IsFailureEnding(report.EndingType))
            {
                ConfigureRetryOptions(0, false, false, null);
            }

            if (_headerBanner != null)
            {
                switch (report.EndingType)
                {
                    case StoreEndingType.NormalEnding1_SuccessLowStress:
                        _headerBanner.color = new Color(0.10f, 0.56f, 0.40f, 1f);
                        break;
                    case StoreEndingType.NormalEnding2_SuccessHighStress:
                        _headerBanner.color = new Color(0.74f, 0.44f, 0.12f, 1f);
                        break;
                    case StoreEndingType.BadEnding1_TargetShortfall:
                        _headerBanner.color = new Color(0.56f, 0.22f, 0.28f, 1f);
                        break;
                    case StoreEndingType.BadEnding3_Arsonist:
                        _headerBanner.color = new Color(0.84f, 0.22f, 0.08f, 1f);
                        break;
                    default:
                        _headerBanner.color = new Color(0.72f, 0.14f, 0.16f, 1f);
                        break;
                }
            }

            if (_headerTitleText != null)
            {
                _headerTitleText.text = report.HeaderTitle;
            }

            if (_conditionSummaryText != null)
            {
                _conditionSummaryText.text = report.ConditionSummary;
            }

            bool hasCinematic = StoreEndingCinematicDirector.SupportsCinematic(report.EndingType);
            if (_cutscenePlaceholderText != null)
            {
                _cutscenePlaceholderText.text = hasCinematic
                    ? BuildActiveCinematicSlotCaption(report.EndingType)
                    : report.CutscenePlaceholderLabel;
            }

            EnsureViewCinematicButton();
            if (_viewCinematicButton != null)
            {
                _viewCinematicButton.gameObject.SetActive(hasCinematic);
                RectTransform caption = _cutscenePlaceholderText.rectTransform;
                RectTransform action = (RectTransform)_viewCinematicButton.transform;
                Vector2 captionInset = caption.offsetMin;
                _defaultCutsceneCaptionBottomInset ??= captionInset.y;
                captionInset.y = hasCinematic
                    ? Mathf.Max(_defaultCutsceneCaptionBottomInset.Value, action.anchoredPosition.y + action.sizeDelta.y + 8f)
                    : _defaultCutsceneCaptionBottomInset.Value;
                caption.offsetMin = captionInset;
            }
            if (_retryGameButton != null)
            {
                _retryGameButton.gameObject.SetActive(false);
            }

            if (_personaSummaryText != null)
            {
                _personaSummaryText.text = report.PersonaSummaryLine;
            }

            if (_narrativeBodyText != null)
            {
                _narrativeBodyText.text = report.NarrativeBodyText;
            }

            RefreshNarrativeScrollLayout(resetToTop: true);
        }

        private void HandlePreviewNormal1Clicked()
        {
            _audioPlayer?.PlaySfx(StoreSfxId.UiClick);
            StoreEndingReport report = StoreEndingRules.BuildReport(
                StoreEndingType.NormalEnding1_SuccessLowStress,
                _currentPersona,
                endingStress: 28f,
                finalBalanceWon: _currentTargetBalanceWon + 12000,
                targetBalanceWon: _currentTargetBalanceWon,
                isSalesTarget: _currentUsesSalesTarget);
            RenderReport(report);
            PreviewEndingSelected?.Invoke(report.EndingType, report);
        }

        private void HandlePreviewNormal2Clicked()
        {
            _audioPlayer?.PlaySfx(StoreSfxId.UiClick);
            StoreEndingReport report = StoreEndingRules.BuildReport(
                StoreEndingType.NormalEnding2_SuccessHighStress,
                _currentPersona,
                endingStress: 84f,
                finalBalanceWon: _currentTargetBalanceWon + 5000,
                targetBalanceWon: _currentTargetBalanceWon,
                isSalesTarget: _currentUsesSalesTarget);
            RenderReport(report);
            PreviewEndingSelected?.Invoke(report.EndingType, report);
        }

        private void HandlePreviewBad1Clicked()
        {
            _audioPlayer?.PlaySfx(StoreSfxId.UiClick);
            ConfigureRetryOptions(0, false, false, null);
            StoreEndingReport report = StoreEndingRules.BuildReport(
                StoreEndingType.BadEnding1_TargetShortfall,
                _currentPersona,
                endingStress: 55f,
                finalBalanceWon: Math.Max(0, _currentTargetBalanceWon - 12000),
                targetBalanceWon: _currentTargetBalanceWon,
                isSalesTarget: _currentUsesSalesTarget);
            RenderReport(report);
            PreviewEndingSelected?.Invoke(report.EndingType, report);
        }

        private void HandlePreviewBad2Clicked()
        {
            _audioPlayer?.PlaySfx(StoreSfxId.UiClick);
            ConfigureRetryOptions(0, false, false, null);
            StoreEndingReport report = StoreEndingRules.BuildReport(
                StoreEndingType.BadEnding2_StressOverflow,
                _currentPersona,
                endingStress: 100f,
                finalBalanceWon: Math.Max(0, _currentTargetBalanceWon - 15000),
                targetBalanceWon: _currentTargetBalanceWon,
                isSalesTarget: _currentUsesSalesTarget);
            RenderReport(report);
            PreviewEndingSelected?.Invoke(report.EndingType, report);
        }

        private void EnsureViewCinematicButton()
        {
            if (_viewCinematicButton != null || _cutscenePlaceholderText == null)
            {
                return;
            }

            Transform slotParent = _cutscenePlaceholderText.transform.parent;
            if (slotParent == null)
            {
                return;
            }

            Transform existing = slotParent.Find("Btn_View3DCinematic");
            if (existing != null)
            {
                _viewCinematicButton = existing.GetComponent<Button>();
                return;
            }

            GameObject btnObj = new GameObject("Btn_View3DCinematic", typeof(RectTransform), typeof(Image), typeof(Button));
            btnObj.transform.SetParent(slotParent, worldPositionStays: false);

            RectTransform rt = btnObj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = new Vector2(-16f, 12f);
            rt.sizeDelta = new Vector2(236f, 44f);

            Image img = btnObj.GetComponent<Image>();
            img.color = new Color(0.14f, 0.44f, 0.66f, 0.96f);

            Button btn = btnObj.GetComponent<Button>();
            btn.targetGraphic = img;
            Navigation nav = btn.navigation;
            nav.mode = Navigation.Mode.None;
            btn.navigation = nav;
            btn.onClick.AddListener(HandleViewCinematicClicked);

            GameObject labelObj = new GameObject("Label", typeof(RectTransform), typeof(Text));
            labelObj.transform.SetParent(btnObj.transform, worldPositionStays: false);
            RectTransform labelRt = labelObj.GetComponent<RectTransform>();
            labelRt.anchorMin = Vector2.zero;
            labelRt.anchorMax = Vector2.one;
            labelRt.offsetMin = new Vector2(8f, 2f);
            labelRt.offsetMax = new Vector2(-8f, -2f);

            Text label = labelObj.GetComponent<Text>();
            label.font = _cutscenePlaceholderText.font != null
                ? _cutscenePlaceholderText.font
                : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.text = "▶ 3D 컷신 보기";
            label.fontSize = 18;
            label.color = Color.white;
            label.alignment = TextAnchor.MiddleCenter;
            label.raycastTarget = false;

            _viewCinematicButton = btn;
        }

        private static string BuildActiveCinematicSlotCaption(StoreEndingType endingType)
        {
            switch (endingType)
            {
                case StoreEndingType.NormalEnding1_SuccessLowStress:
                    return "[ 3D 시네마틱 재생 중 · 진엔딩 : 억만장자 펜트하우스 ]\n우측 하단 '▶ 3D 컷신 보기' 또는 [Esc]로 전체 화면 컷신으로 돌아갈 수 있습니다.";
                case StoreEndingType.NormalEnding2_SuccessHighStress:
                    return "[ 3D 시네마틱 재생 중 · 노말엔딩 2 : 고독한 성공 (홀로 남은 억만장자) ]\n우측 하단 '▶ 3D 컷신 보기' 또는 [Esc]로 전체 화면 컷신으로 돌아갈 수 있습니다.";
                case StoreEndingType.BadEnding1_TargetShortfall:
                    return "[ 3D 시네마틱 재생 중 · 매출 실패 엔딩 : 본사 추심원 강제 사출 ]\n우측 하단 '▶ 3D 컷신 보기' 또는 [Esc]로 전체 화면 컷신으로 돌아갈 수 있습니다.";
                case StoreEndingType.BadEnding2_StressOverflow:
                    return "[ 3D 시네마틱 재생 중 · 알바 폭주 엔딩 : 시한폭탄 폭파 ]\n우측 하단 '▶ 3D 컷신 보기' 또는 [Esc]로 전체 화면 컷신으로 돌아갈 수 있습니다.";
                case StoreEndingType.BadEnding3_Arsonist:
                    return "[ 3D 시네마틱 재생 중 · 방화범 엔딩 : 편의점 전소 화재 ]\n우측 하단 '▶ 3D 컷신 보기' 또는 [Esc]로 전체 화면 컷신으로 돌아갈 수 있습니다.";
                default:
                    return string.Empty;
            }
        }

        private void HandleViewCinematicClicked()
        {
            _audioPlayer?.PlaySfx(StoreSfxId.UiClick);
            ViewCinematicRequested?.Invoke();
        }

        private void HandleRetryClicked()
        {
            _audioPlayer?.PlaySfx(StoreSfxId.UiClick);
            RetryClicked?.Invoke();
        }

        private void HandleReturnLobbyClicked()
        {
            _audioPlayer?.PlaySfx(StoreSfxId.UiClick);
            ReturnLobbyClicked?.Invoke();
        }
    }
}
