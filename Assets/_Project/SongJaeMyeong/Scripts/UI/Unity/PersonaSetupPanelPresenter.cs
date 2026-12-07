using System;
using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using OpenSourceTeam6.Customers.Unity;
using OpenSourceTeam6.UI.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace OpenSourceTeam6.UI.Unity
{
    using Time = UnityEngine.Time;
    /// <summary>
    /// 0일차 : 알바 채용 이력서 화면 프리젠터.
    /// 이름·성격(1~50자) 직접 입력, 채용 확정 전 비동기 AI 이력서 심사(Gateway / 로컬 밸런스) 및 1일차 시작 확정을 담당한다.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public sealed class PersonaSetupPanelPresenter : MonoBehaviour
    {
        [SerializeField] private GameObject _panelRoot;
        [SerializeField] private Button _preset1Button;
        [SerializeField] private Button _preset2Button;
        [SerializeField] private Button _preset3Button;
        [SerializeField] private Button _randomButton;
        [SerializeField] private Image _portraitImage;
        [SerializeField] private InputField _nameInputField;
        [SerializeField] private InputField _traitInputField;
        [SerializeField] private Text _traitLengthCounterText;
        [SerializeField] private Text _hourlyWageValueText;
        [SerializeField] private Button _confirmStartButton;
        [SerializeField] private Text _evaluationStatusText;

        private IStoreAudioPlayer _audioPlayer;
        private IPersonaConfirmEvaluator _confirmEvaluator;
        private EmployeePersonalityProfile _currentProfile = EmployeePersonalityProfile.CreateDefault();
        private int _currentHourlyWageWon = EmployeePersonaPresets.DefaultHourlyWageWon;
        private string _currentEvaluationSummary = string.Empty;
        private bool _appliedPresetRowRemoval;
        private bool _initializedDefault;
        private bool _isEvaluating;
        private CancellationTokenSource _evaluationCts;
        private int _evaluationGeneration;
        private Text _confirmButtonLabelText;
        private string _defaultConfirmButtonLabel = "AI 일급 심사하기  →";
        private string _lastOfflineFailedSignature = string.Empty;
        private bool _appliedCrispTypography;
        private GameObject _pledgeTextObject;
        private Text _wageSectionLabelText;
        private Image _wageBoxImage;
        private Color _defaultWageBoxColor = new Color(0.96f, 0.93f, 0.87f, 0.72f);
        private Outline _wageBoxOutline;
        private Coroutine _wageHighlightCoroutine;
        private bool _hasVerifiedEvaluation;
        private string _verifiedEvaluationSignature = string.Empty;
        private EmployeePersonaSetupData _verifiedPersonaData;
        private KoreanImeInputFieldHelper _nameInputHelper;
        private KoreanImeInputFieldHelper _traitInputHelper;

        private const int PortraitPreviewLayer = 30;
        private CharacterAppearance _boundEmployeeAppearance;
        private RawImage _portraitLiveImage;
        private RenderTexture _portraitRenderTexture;
        private GameObject _portraitStage;
        private GameObject _portraitClone;
        private Camera _portraitCamera;
        private Transform _portraitHeadBone;
        private SkinnedMeshRenderer _portraitSkin;
        private int _lastPortraitSelectionHash = int.MinValue;
        private int _portraitCameraSyncFrames;

        public bool IsVisible => (_panelRoot != null ? _panelRoot : gameObject).activeSelf;
        public bool IsEvaluating => _isEvaluating;

        public event Action<EmployeePersonaSetupData> ConfirmStartClicked;

        public void BindAudioPlayer(IStoreAudioPlayer audioPlayer)
        {
            _audioPlayer = audioPlayer;
        }

        /// <summary>
        /// 외부(VoiceMovementIntegration 브리지 등)에서 채용 확정 전 비동기 이력서 심사기를 등록한다.
        /// </summary>
        public void SetConfirmEvaluator(IPersonaConfirmEvaluator evaluator)
        {
            _confirmEvaluator = evaluator;
        }

        private void Awake()
        {
            ConfigureInputFields();
            HidePresetRowAndCompactLayout();
            EnsureRuntimeStatusTextAndButtonLabel();
        }

        private void OnEnable()
        {
            KoreanImeInputFieldHelper.ClearAndDisableIme();
            ConfigureInputFields();
            HidePresetRowAndCompactLayout();
            EnsureRuntimeStatusTextAndButtonLabel();
            ApplyCrispPaperTypography();
            CancelPendingEvaluation();

            if (!_initializedDefault)
            {
                ApplyCandidate(EmployeePersonaPresets.CreatePreset1());
                _initializedDefault = true;
            }
            else
            {
                RefreshCounterAndWage();
                _nameInputHelper?.SyncSnapshot();
                _traitInputHelper?.SyncSnapshot();
            }

            if (_nameInputField != null)
            {
                _nameInputField.onValueChanged.AddListener(HandleNameValueChanged);
                _nameInputField.onSubmit.AddListener(HandleInputFieldSubmitted);
            }

            if (_traitInputField != null)
            {
                _traitInputField.onValueChanged.AddListener(HandleTraitValueChanged);
                _traitInputField.onSubmit.AddListener(HandleInputFieldSubmitted);
            }

            if (_confirmStartButton != null)
            {
                _confirmStartButton.onClick.AddListener(HandleConfirmStartClicked);
            }

            BindAndRefreshEmployeePortrait();
        }

        private void OnDisable()
        {
            _nameInputHelper?.Dispose();
            _traitInputHelper?.Dispose();
            KoreanImeInputFieldHelper.ClearAndDisableIme();
            CancelPendingEvaluation();

            if (_nameInputField != null)
            {
                _nameInputField.onValueChanged.RemoveListener(HandleNameValueChanged);
                _nameInputField.onSubmit.RemoveListener(HandleInputFieldSubmitted);
            }

            if (_traitInputField != null)
            {
                _traitInputField.onValueChanged.RemoveListener(HandleTraitValueChanged);
                _traitInputField.onSubmit.RemoveListener(HandleInputFieldSubmitted);
            }

            if (_confirmStartButton != null)
            {
                _confirmStartButton.onClick.RemoveListener(HandleConfirmStartClicked);
            }

            UnbindEmployeePortraitEvents();
            StopPortraitCaptureStage();
        }

        private void OnDestroy()
        {
            UnbindEmployeePortraitEvents();
            StopPortraitCaptureStage();
            if (_portraitRenderTexture != null)
            {
                _portraitRenderTexture.Release();
                Destroy(_portraitRenderTexture);
                _portraitRenderTexture = null;
            }
        }

        private void Update()
        {
            _nameInputHelper?.TickUpdate();
            _traitInputHelper?.TickUpdate();
            if (!IsAnyInputFieldFocused())
            {
                KoreanImeInputFieldHelper.ClearAndDisableIme();
            }
        }

        private void LateUpdate()
        {
            _nameInputHelper?.TickLateUpdate();
            _traitInputHelper?.TickLateUpdate();
            if (!IsAnyInputFieldFocused())
            {
                KoreanImeInputFieldHelper.SetImeCompositionMode(IMECompositionMode.Off);
            }

            TickEmployeePortraitSync();
        }

        private bool IsAnyInputFieldFocused()
        {
            return (_nameInputField != null && _nameInputField.isFocused) ||
                   (_traitInputField != null && _traitInputField.isFocused);
        }

        public void SetVisible(bool isVisible)
        {
            if (!isVisible)
            {
                CancelPendingEvaluation();
                KoreanImeInputFieldHelper.ClearAndDisableIme();
                UnbindEmployeePortraitEvents();
                StopPortraitCaptureStage();
            }

            GameObject target = _panelRoot != null ? _panelRoot : gameObject;
            if (target.activeSelf != isVisible)
            {
                target.SetActive(isVisible);
            }

            if (isVisible)
            {
                HidePresetRowAndCompactLayout();
                EnsureRuntimeStatusTextAndButtonLabel();
                ApplyCrispPaperTypography();
                if (!_initializedDefault)
                {
                    ApplyCandidate(EmployeePersonaPresets.CreatePreset1());
                    _initializedDefault = true;
                }
                else if (!IsAnyInputFieldFocused())
                {
                    KoreanImeInputFieldHelper.ClearAndDisableIme();
                }
                RefreshCounterAndWage();
                BindAndRefreshEmployeePortrait();
            }
        }

        public void CancelPendingEvaluation()
        {
            _evaluationGeneration++;
            _isEvaluating = false;

            if (_evaluationCts != null)
            {
                try
                {
                    _evaluationCts.Cancel();
                    _evaluationCts.Dispose();
                }
                catch (ObjectDisposedException)
                {
                }
                _evaluationCts = null;
            }

            _confirmEvaluator?.CancelEvaluation();
            RestoreConfirmButtonState();
        }

        public EmployeePersonaSetupData BuildCurrentPersonaData()
        {
            string rawName = _nameInputField != null ? _nameInputField.text : EmployeePersonaPresets.Preset1Name;
            string rawTraits = _traitInputField != null ? _traitInputField.text : EmployeePersonaPresets.Preset1Traits;
            return new EmployeePersonaSetupData(
                rawName,
                rawTraits,
                _currentHourlyWageWon,
                _currentProfile,
                _currentEvaluationSummary);
        }

        public void ApplyCandidate(EmployeePersonaSetupData candidate)
        {
            CancelPendingEvaluation();
            ClearVerifiedEvaluationState();
            _lastOfflineFailedSignature = string.Empty;
            _currentProfile = candidate.Profile;
            _currentHourlyWageWon = candidate.HourlyWageWon > 0
                ? candidate.HourlyWageWon
                : EmployeePersonaPresets.DefaultHourlyWageWon;
            _currentEvaluationSummary = candidate.EvaluationSummary ?? string.Empty;

            if (!IsAnyInputFieldFocused())
            {
                KoreanImeInputFieldHelper.ClearAndDisableIme();
            }

            if (_nameInputField != null)
            {
                _nameInputField.SetTextWithoutNotify(candidate.EmployeeName);
                _nameInputHelper?.ResetFocusTracking();
                _nameInputField.ForceLabelUpdate();
                _nameInputHelper?.SyncSnapshot();
            }

            if (_traitInputField != null)
            {
                string clamped = EmployeePersonaPresets.ClampTraitInput(candidate.PersonalityTraits);
                _traitInputField.SetTextWithoutNotify(clamped);
                _traitInputHelper?.ResetFocusTracking();
                _traitInputField.ForceLabelUpdate();
                _traitInputHelper?.SyncSnapshot();
            }

            RefreshCounterAndWage();
            SetStatusMessage(string.Empty, isError: false);
        }

        private void ConfigureInputFields()
        {
            if (_nameInputField != null)
            {
                _nameInputField.characterLimit = EmployeePersonaPresets.MaxNameLength;
                _nameInputHelper ??= new KoreanImeInputFieldHelper(
                    _nameInputField,
                    placeCaretAtEndOnFocus: true,
                    normalizeNewlinesToSpace: false);
                _nameInputHelper.ConfigureField();
                _nameInputHelper.Attach();
                _nameInputHelper.SyncSnapshot();
            }

            if (_traitInputField != null)
            {
                _traitInputField.characterLimit = EmployeePersonaPresets.MaxTraitLength;
                _traitInputHelper ??= new KoreanImeInputFieldHelper(
                    _traitInputField,
                    placeCaretAtEndOnFocus: true,
                    normalizeNewlinesToSpace: true);
                _traitInputHelper.ConfigureField();
                _traitInputHelper.Attach();
                _traitInputHelper.SyncSnapshot();
            }

            DisableNavigation(_preset1Button);
            DisableNavigation(_preset2Button);
            DisableNavigation(_preset3Button);
            DisableNavigation(_randomButton);
            DisableNavigation(_confirmStartButton);
        }

        private static void DisableNavigation(Selectable selectable)
        {
            if (selectable == null)
            {
                return;
            }

            Navigation nav = selectable.navigation;
            nav.mode = Navigation.Mode.None;
            selectable.navigation = nav;
        }

        private void HandleInputFieldSubmitted(string _)
        {
            EventSystem es = EventSystem.current;
            if (es == null || es.alreadySelecting)
            {
                return;
            }

            GameObject selected = es.currentSelectedGameObject;
            if (selected == null)
            {
                return;
            }

            if ((_nameInputField != null && selected == _nameInputField.gameObject) ||
                (_traitInputField != null && selected == _traitInputField.gameObject))
            {
                es.SetSelectedGameObject(null);
            }
        }

        /// <summary>
        /// 손글씨 폰트(KyoboHandwriting2025lyb)에 Unity 합성 Bold가 걸리면 작은 크기에서 획이 뭉개지고 깨지므로
        /// 모든 종이 텍스트를 Normal 스타일로 보정하고, 입력창 외 라벨 텍스트는 2x 슈퍼샘플링으로 선명하게 렌더링한다.
        /// </summary>
        private void ApplyCrispPaperTypography()
        {
            if (_appliedCrispTypography)
            {
                return;
            }

            GameObject root = _panelRoot != null ? _panelRoot : gameObject;
            if (root == null || !root.activeInHierarchy)
            {
                return;
            }

            Canvas.ForceUpdateCanvases();

            HidePresetRowAndCompactLayout();
            EnlargeInputFieldsForReadability();

            Canvas rootCanvas = root.GetComponentInParent<Canvas>();
            float canvasScaleX = rootCanvas != null && Mathf.Abs(rootCanvas.transform.lossyScale.x) > 0.0001f
                ? Mathf.Abs(rootCanvas.transform.lossyScale.x)
                : 1f;

            Text[] allTexts = root.GetComponentsInChildren<Text>(true);
            for (int i = 0; i < allTexts.Length; i++)
            {
                Text txt = allTexts[i];
                if (txt == null) continue;

                // 단일 웨이트 손글씨 폰트의 합성 Bold 뭉개짐 제거
                if (txt.fontStyle == FontStyle.Bold)
                {
                    txt.fontStyle = FontStyle.Normal;
                }

                // InputField 내부 텍스트·플레이스홀더는 캐럿 정렬 유지를 위해 1x 스케일 유지
                bool isInputChild = txt.GetComponentInParent<InputField>() != null;
                if (isInputChild)
                {
                    continue;
                }

                RectTransform rt = txt.rectTransform;
                if (rt == null || rt.localScale.x < 0.75f)
                {
                    continue;
                }

                Rect currentRect = rt.rect;
                if (currentRect.width < 4f || currentRect.height < 4f)
                {
                    continue;
                }

                ResolveEnlarged1xLabelMetrics(
                    txt,
                    currentRect.width,
                    currentRect.height,
                    out int target1xFontSize,
                    out float targetWidth,
                    out float targetHeight);

                float safeFactor = UiCrispTypographyUtility.ComputeSafeSupersampleFactor(canvasScaleX, target1xFontSize);
                if (safeFactor <= 1.01f)
                {
                    txt.fontSize = Mathf.Max(14, target1xFontSize);
                    continue;
                }

                int targetScaledFontSize = Mathf.Clamp(Mathf.RoundToInt(target1xFontSize * safeFactor), 18, 140);
                float actualFactor = target1xFontSize > 0 ? (float)targetScaledFontSize / target1xFontSize : safeFactor;

                // 현재 화면상 위치를 그대로 유지하면서 화면 배율에 맞는 안전한 아틀라스 해상도로 렌더링
                Vector3 worldCenter = rt.TransformPoint(currentRect.center);
                rt.anchorMin = new Vector2(0.5f, 0.5f);
                rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(targetWidth * actualFactor, targetHeight * actualFactor);
                rt.localScale = new Vector3(1f / actualFactor, 1f / actualFactor, 1f);
                rt.position = worldCenter;
                txt.fontSize = targetScaledFontSize;
            }

            _appliedCrispTypography = true;
        }

        /// <summary>
        /// 기존 씬·프리팹에 남아 있는 프리셋 1·2·3·Random 줄을 숨기고,
        /// 상단 프로필 및 성격 입력 영역을 위로 당겨 빈 여백 없이 정렬한다.
        /// </summary>
        private void HidePresetRowAndCompactLayout()
        {
            if (_preset1Button != null) _preset1Button.gameObject.SetActive(false);
            if (_preset2Button != null) _preset2Button.gameObject.SetActive(false);
            if (_preset3Button != null) _preset3Button.gameObject.SetActive(false);
            if (_randomButton != null) _randomButton.gameObject.SetActive(false);

            Transform paperArea = ResolvePaperContentArea();
            if (paperArea == null)
            {
                return;
            }

            string[] legacyPresetObjects =
            {
                "PresetRowLabel",
                "Preset1Button",
                "Preset2Button",
                "Preset3Button",
                "RandomButton",
                "PresetBottomRule"
            };
            bool foundLegacyPresetRow = false;
            for (int i = 0; i < legacyPresetObjects.Length; i++)
            {
                Transform child = paperArea.Find(legacyPresetObjects[i]);
                if (child != null)
                {
                    foundLegacyPresetRow = true;
                    if (child.gameObject.activeSelf)
                    {
                        child.gameObject.SetActive(false);
                    }
                }
            }

            if (_appliedPresetRowRemoval || !foundLegacyPresetRow)
            {
                return;
            }

            // 이미 새 레이아웃(-116 부근)으로 빌드된 경우 중복 이동을 방지한다.
            Transform portraitBorder = paperArea.Find("PortraitFrameBorder");
            if (portraitBorder is RectTransform portraitRt && portraitRt.anchoredPosition.y > -140f)
            {
                _appliedPresetRowRemoval = true;
                return;
            }

            const float shiftUpY = 56f;
            string[] shiftTargets =
            {
                "PortraitFrameBorder",
                "NameLabel",
                "NameInputField_Border",
                "WageLabel",
                "WagePaperBox",
                "MidSectionRule",
                "TraitLabel",
                "TraitLengthCounterText",
                "TraitInputField_Border"
            };

            for (int i = 0; i < shiftTargets.Length; i++)
            {
                Transform tr = paperArea.Find(shiftTargets[i]);
                if (tr is RectTransform rt)
                {
                    rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, rt.anchoredPosition.y + shiftUpY);
                }
            }

            Transform traitBorder = paperArea.Find("TraitInputField_Border");
            if (traitBorder is RectTransform traitBorderRt && traitBorderRt.sizeDelta.y < 214f)
            {
                traitBorderRt.sizeDelta = new Vector2(traitBorderRt.sizeDelta.x, 214f);
            }

            _appliedPresetRowRemoval = true;
        }

        private Transform ResolvePaperContentArea()
        {
            if (_confirmStartButton != null && _confirmStartButton.transform.parent != null)
            {
                return _confirmStartButton.transform.parent;
            }

            if (_nameInputField != null &&
                _nameInputField.transform.parent != null &&
                _nameInputField.transform.parent.parent != null)
            {
                return _nameInputField.transform.parent.parent;
            }

            GameObject root = _panelRoot != null ? _panelRoot : gameObject;
            if (root == null) return null;

            Transform[] descendants = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < descendants.Length; i++)
            {
                if (descendants[i] != null && descendants[i].name == "PaperContentArea")
                {
                    return descendants[i];
                }
            }

            return null;
        }

        private void EnlargeInputFieldsForReadability()
        {
            if (_nameInputField != null)
            {
                if (_nameInputField.textComponent != null)
                {
                    _nameInputField.textComponent.fontStyle = FontStyle.Normal;
                    _nameInputField.textComponent.fontSize = Mathf.Max(_nameInputField.textComponent.fontSize, 28);
                    _nameInputField.textComponent.supportRichText = false;
                    _nameInputField.textComponent.horizontalOverflow = HorizontalWrapMode.Overflow;
                    _nameInputField.textComponent.verticalOverflow = VerticalWrapMode.Overflow;
                }

                if (_nameInputField.placeholder is Text namePlaceholder)
                {
                    namePlaceholder.fontStyle = FontStyle.Italic;
                    namePlaceholder.fontSize = Mathf.Max(namePlaceholder.fontSize, 24);
                }

                if (_nameInputField.transform.parent is RectTransform nameBorderRt && nameBorderRt.sizeDelta.y < 56f)
                {
                    nameBorderRt.sizeDelta = new Vector2(nameBorderRt.sizeDelta.x, 56f);
                }
            }

            if (_traitInputField != null)
            {
                if (_traitInputField.textComponent != null)
                {
                    _traitInputField.textComponent.fontStyle = FontStyle.Normal;
                    _traitInputField.textComponent.fontSize = Mathf.Max(_traitInputField.textComponent.fontSize, 26);
                    _traitInputField.textComponent.lineSpacing = 1.24f;
                    _traitInputField.textComponent.supportRichText = false;
                    _traitInputField.textComponent.horizontalOverflow = HorizontalWrapMode.Wrap;
                    _traitInputField.textComponent.verticalOverflow = VerticalWrapMode.Truncate;
                }

                if (_traitInputField.placeholder is Text traitPlaceholder)
                {
                    traitPlaceholder.fontStyle = FontStyle.Italic;
                    traitPlaceholder.fontSize = Mathf.Max(traitPlaceholder.fontSize, 22);
                }

                if (_traitInputField.transform.parent is RectTransform traitBorderRt && traitBorderRt.sizeDelta.y < 170f)
                {
                    traitBorderRt.sizeDelta = new Vector2(traitBorderRt.sizeDelta.x, 170f);
                }
            }

            Canvas.ForceUpdateCanvases();
            if (_nameInputField != null)
            {
                _nameInputField.ForceLabelUpdate();
            }

            if (_traitInputField != null)
            {
                _traitInputField.ForceLabelUpdate();
            }
        }

        private static void ResolveEnlarged1xLabelMetrics(
            Text txt,
            float currentWidth,
            float currentHeight,
            out int target1xFontSize,
            out float targetWidth,
            out float targetHeight)
        {
            targetWidth = currentWidth;
            targetHeight = currentHeight;

            string objName = txt.gameObject.name;
            string parentName = txt.transform.parent != null ? txt.transform.parent.name : string.Empty;
            string grandParentName = txt.transform.parent != null && txt.transform.parent.parent != null
                ? txt.transform.parent.parent.name
                : string.Empty;

            switch (objName)
            {
                case "ResumeDaySubHeader":
                    target1xFontSize = Mathf.Max(txt.fontSize, 20);
                    targetHeight = Mathf.Max(currentHeight, 30f);
                    return;
                case "ResumeTitleText":
                    target1xFontSize = Mathf.Max(txt.fontSize, 44);
                    targetHeight = Mathf.Max(currentHeight, 56f);
                    return;
                case "PresetRowLabel":
                    target1xFontSize = Mathf.Max(txt.fontSize, 22);
                    targetWidth = Mathf.Max(currentWidth, 128f);
                    targetHeight = Mathf.Max(currentHeight, 40f);
                    return;
                case "NameLabel":
                    target1xFontSize = Mathf.Max(txt.fontSize, 24);
                    targetHeight = Mathf.Max(currentHeight, 32f);
                    return;
                case "WageLabel":
                    target1xFontSize = Mathf.Max(txt.fontSize, 23);
                    targetHeight = Mathf.Max(currentHeight, 32f);
                    return;
                case "HourlyWageValueText":
                    target1xFontSize = Mathf.Max(txt.fontSize, 24);
                    return;
                case "TraitLabel":
                    target1xFontSize = Mathf.Max(txt.fontSize, 25);
                    targetHeight = Mathf.Max(currentHeight, 34f);
                    return;
                case "TraitLengthCounterText":
                    target1xFontSize = Mathf.Max(txt.fontSize, 21);
                    targetHeight = Mathf.Max(currentHeight, 32f);
                    return;
                case "ResumePledgeText":
                    target1xFontSize = Mathf.Max(txt.fontSize, 18);
                    targetHeight = Mathf.Max(currentHeight, 38f);
                    return;
                case "EvaluationStatusText":
                    target1xFontSize = Mathf.Max(txt.fontSize, 20);
                    targetHeight = Mathf.Max(currentHeight, 44f);
                    return;
                case "Label":
                    if (parentName == "ConfirmStartButton" || grandParentName == "ConfirmStartButton")
                    {
                        target1xFontSize = Mathf.Max(txt.fontSize, 26);
                        return;
                    }
                    if (parentName == "Preset1Button" || grandParentName == "Preset1Button" ||
                        parentName == "Preset2Button" || grandParentName == "Preset2Button" ||
                        parentName == "Preset3Button" || grandParentName == "Preset3Button" ||
                        parentName == "RandomButton" || grandParentName == "RandomButton")
                    {
                        target1xFontSize = Mathf.Max(txt.fontSize, 23);
                        return;
                    }
                    break;
            }

            target1xFontSize = Mathf.Max(txt.fontSize, Mathf.RoundToInt(txt.fontSize * 1.25f));
        }

        private void EnsureRuntimeStatusTextAndButtonLabel()
        {
            if (_confirmStartButton != null && _confirmButtonLabelText == null)
            {
                _confirmButtonLabelText = _confirmStartButton.GetComponentInChildren<Text>(true);
                if (_confirmButtonLabelText != null)
                {
                    _confirmButtonLabelText.text = _defaultConfirmButtonLabel;
                }
            }

            Transform parent = _confirmStartButton != null ? _confirmStartButton.transform.parent : null;
            if (parent != null)
            {
                if (_wageSectionLabelText == null)
                {
                    Transform wageLabelTr = parent.Find("WageLabel");
                    if (wageLabelTr != null)
                    {
                        _wageSectionLabelText = wageLabelTr.GetComponent<Text>();
                        if (_wageSectionLabelText != null)
                        {
                            _wageSectionLabelText.text = "일급 (1일 인건비)";
                        }
                    }
                }

                if (_wageBoxImage == null && _hourlyWageValueText != null && _hourlyWageValueText.transform.parent != null)
                {
                    _wageBoxImage = _hourlyWageValueText.transform.parent.GetComponent<Image>();
                    if (_wageBoxImage != null)
                    {
                        _defaultWageBoxColor = _wageBoxImage.color;
                        _wageBoxOutline = _wageBoxImage.GetComponent<Outline>();
                        if (_wageBoxOutline == null)
                        {
                            _wageBoxOutline = _wageBoxImage.gameObject.AddComponent<Outline>();
                        }
                        _wageBoxOutline.effectColor = new Color(0.86f, 0.62f, 0.14f, 0f);
                        _wageBoxOutline.effectDistance = new Vector2(3f, -3f);
                    }
                }
            }

            if (_evaluationStatusText != null || _confirmStartButton == null)
            {
                return;
            }

            if (parent == null) return;

            if (_pledgeTextObject == null)
            {
                Transform pledgeTr = parent.Find("ResumePledgeText");
                if (pledgeTr != null)
                {
                    _pledgeTextObject = pledgeTr.gameObject;
                }
            }

            Transform existing = parent.Find("EvaluationStatusText");
            if (existing != null)
            {
                _evaluationStatusText = existing.GetComponent<Text>();
                return;
            }

            GameObject statusObj = new GameObject("EvaluationStatusText", typeof(RectTransform), typeof(Text));
            statusObj.transform.SetParent(parent, false);
            RectTransform statusRt = statusObj.GetComponent<RectTransform>();
            RectTransform btnRt = _confirmStartButton.GetComponent<RectTransform>();
            if (btnRt != null)
            {
                statusRt.anchorMin = new Vector2(0f, 0f);
                statusRt.anchorMax = new Vector2(1f, 0f);
                statusRt.pivot = new Vector2(0.5f, 0f);
                statusRt.anchoredPosition = new Vector2(0f, btnRt.anchoredPosition.y + btnRt.sizeDelta.y + 8f);
                statusRt.sizeDelta = new Vector2(0f, 44f);
            }

            Text txt = statusObj.GetComponent<Text>();
            Font referenceFont = _hourlyWageValueText != null
                ? _hourlyWageValueText.font
                : (_confirmButtonLabelText != null ? _confirmButtonLabelText.font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));
            txt.font = referenceFont;
            txt.fontSize = 20;
            txt.fontStyle = FontStyle.Normal;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.raycastTarget = false;
            txt.color = new Color(0.16f, 0.36f, 0.32f, 1f);
            txt.text = string.Empty;
            _evaluationStatusText = txt;
        }

        private void RestoreConfirmButtonState()
        {
            if (_confirmStartButton != null)
            {
                _confirmStartButton.interactable = true;
            }

            if (_confirmButtonLabelText != null)
            {
                _confirmButtonLabelText.text = _defaultConfirmButtonLabel;
            }
        }

        private void SetStatusMessage(string message, bool isError)
        {
            EnsureRuntimeStatusTextAndButtonLabel();
            bool hasMessage = !string.IsNullOrWhiteSpace(message);

            if (_pledgeTextObject != null && _pledgeTextObject.activeSelf == hasMessage)
            {
                _pledgeTextObject.SetActive(!hasMessage);
            }

            if (_evaluationStatusText == null) return;

            _evaluationStatusText.text = message ?? string.Empty;
            _evaluationStatusText.color = isError
                ? new Color(0.68f, 0.16f, 0.14f, 1f)
                : new Color(0.14f, 0.38f, 0.32f, 1f);
        }

        private void HandleNameValueChanged(string newValue)
        {
            CancelPendingEvaluation();
            ClearVerifiedEvaluationState();
            _lastOfflineFailedSignature = string.Empty;
            SetStatusMessage(string.Empty, isError: false);

            if (_nameInputField == null) return;
            bool isComposingIme = !string.IsNullOrEmpty(KoreanImeInputFieldHelper.GetCurrentImeCompositionString());
            if (!isComposingIme && newValue != null && newValue.Length > EmployeePersonaPresets.MaxNameLength)
            {
                _nameInputField.SetTextWithoutNotify(newValue.Substring(0, EmployeePersonaPresets.MaxNameLength));
            }
        }

        private void HandleTraitValueChanged(string newValue)
        {
            CancelPendingEvaluation();
            ClearVerifiedEvaluationState();
            _lastOfflineFailedSignature = string.Empty;

            bool isComposingIme = !string.IsNullOrEmpty(KoreanImeInputFieldHelper.GetCurrentImeCompositionString());
            string clamped = EmployeePersonaPresets.ClampTraitInput(newValue);
            if (!isComposingIme && _traitInputField != null && clamped != newValue)
            {
                _traitInputField.SetTextWithoutNotify(clamped);
            }

            _currentProfile = EmployeePersonaPresets.InferProfileFromTraits(clamped);
            string rawName = _nameInputField != null && !string.IsNullOrWhiteSpace(_nameInputField.text)
                ? _nameInputField.text
                : EmployeePersonaPresets.Preset1Name;
            EmployeePersonaSetupData previewBaseline = new EmployeePersonaSetupData(
                rawName,
                clamped,
                EmployeePersonaPresets.DefaultHourlyWageWon,
                _currentProfile);
            PersonaEvaluationOutcome preview = EmployeePersonaPresets.EvaluateLocalPersonaBalance(
                rawName,
                clamped,
                previewBaseline);
            if (preview.Succeeded)
            {
                _currentHourlyWageWon = preview.PreparedPersona.HourlyWageWon;
                _currentProfile = preview.PreparedPersona.Profile;
                _currentEvaluationSummary = preview.SummaryReason;
            }
            else
            {
                _currentHourlyWageWon = EmployeePersonaPresets.DefaultHourlyWageWon;
                _currentEvaluationSummary = string.Empty;
            }

            RefreshCounterAndWage();
            SetStatusMessage(string.Empty, isError: false);
        }

        private void RefreshCounterAndWage()
        {
            string currentTraitText = _traitInputField != null ? _traitInputField.text : string.Empty;
            if (_traitLengthCounterText != null)
            {
                _traitLengthCounterText.text = EmployeePersonaPresets.FormatTraitLengthCounter(currentTraitText);
            }

            if (_hourlyWageValueText != null)
            {
                int wage = _currentHourlyWageWon > 0 ? _currentHourlyWageWon : EmployeePersonaPresets.DefaultHourlyWageWon;
                int dailyCost = EmployeePersonaPresets.ComputeDailyOperatingCostWon(wage);
                _hourlyWageValueText.text = _hasVerifiedEvaluation
                    ? $"확정 일급  {dailyCost:N0}원"
                    : $"예상 일급  {dailyCost:N0}원  (심사 전)";
            }
        }

        private void HandleConfirmStartClicked()
        {
            if (_isEvaluating || (_confirmEvaluator != null && _confirmEvaluator.IsEvaluationPending))
            {
                return;
            }

            string rawName = KoreanImeInputFieldHelper.GetResolvedInputText(_nameInputField);
            string rawTraits = KoreanImeInputFieldHelper.GetResolvedInputText(_traitInputField);
            if (!EmployeePersonaPresets.TryValidateRawInputs(
                    rawName,
                    rawTraits,
                    out string trimmedName,
                    out string trimmedTraits,
                    out string validationError))
            {
                _audioPlayer?.PlaySfx(StoreSfxId.ReactionComplain);
                SetStatusMessage(validationError, isError: true);
                return;
            }

            // 2단계: 이미 AI 일급 심사가 끝난 상태라면 확정된 일급으로 1일차 바로 시작
            string signature = $"{trimmedName}|{trimmedTraits}";
            if (_hasVerifiedEvaluation && string.Equals(_verifiedEvaluationSignature, signature, StringComparison.Ordinal))
            {
                _audioPlayer?.PlaySfx(StoreSfxId.PencilWrite);
                ConfirmStartClicked?.Invoke(_verifiedPersonaData);
                return;
            }

            // 1단계: 아직 미심사 상태라면 AI 일급 심사 요청 후 결과를 강조 표시
            _audioPlayer?.PlaySfx(StoreSfxId.UiClick);
            _ = EvaluateAndConfirmAsync(trimmedName, trimmedTraits);
        }

        private async Task EvaluateAndConfirmAsync(string expectedName, string expectedTraits)
        {
            CancelPendingEvaluation();
            int generation = ++_evaluationGeneration;
            _isEvaluating = true;
            CancellationTokenSource cts = new CancellationTokenSource();
            _evaluationCts = cts;

            if (_confirmStartButton != null)
            {
                _confirmStartButton.interactable = false;
            }

            if (_confirmButtonLabelText != null)
            {
                _confirmButtonLabelText.text = "AI 일급 심사 중...";
            }

            SetStatusMessage("AI 면접관이 성격을 분석하여 일급과 성향 배율을 심사 중입니다...", isError: false);

            EmployeePersonalityProfile baselineProfile = EmployeePersonaPresets.InferProfileFromTraits(expectedTraits);
            EmployeePersonaSetupData baseline = new EmployeePersonaSetupData(
                expectedName,
                expectedTraits,
                EmployeePersonaPresets.DefaultHourlyWageWon,
                baselineProfile);

            PersonaEvaluationOutcome outcome;
            try
            {
                if (_confirmEvaluator != null)
                {
                    outcome = await _confirmEvaluator.EvaluateAndPrepareAsync(
                        expectedName,
                        expectedTraits,
                        baseline,
                        cts.Token);
                }
                else
                {
                    outcome = EmployeePersonaPresets.EvaluateLocalPersonaBalance(
                        expectedName,
                        expectedTraits,
                        baseline);
                }
            }
            catch (OperationCanceledException)
            {
                if (generation == _evaluationGeneration)
                {
                    _isEvaluating = false;
                    RestoreConfirmButtonState();
                }
                return;
            }
            catch (Exception ex)
            {
                outcome = PersonaEvaluationOutcome.Failure(ex.Message, isServerUnreachable: false, fallbackBaseline: baseline);
            }

            if (this == null || !isActiveAndEnabled || !IsVisible || generation != _evaluationGeneration || cts.IsCancellationRequested)
            {
                if (generation == _evaluationGeneration)
                {
                    _isEvaluating = false;
                    RestoreConfirmButtonState();
                }
                return;
            }

            string currentName = _nameInputField != null && _nameInputField.text != null ? _nameInputField.text.Trim() : string.Empty;
            string currentTraits = _traitInputField != null && _traitInputField.text != null
                ? _traitInputField.text.Replace("\r", string.Empty).Replace("\n", " ").Trim()
                : string.Empty;
            if (!string.Equals(currentName, expectedName, StringComparison.Ordinal) ||
                !string.Equals(currentTraits, expectedTraits, StringComparison.Ordinal))
            {
                _isEvaluating = false;
                _confirmEvaluator?.CancelEvaluation();
                RestoreConfirmButtonState();
                SetStatusMessage("이력서가 변경되어 다시 심사해야 합니다.", isError: true);
                return;
            }

            if (!outcome.Succeeded)
            {
                string signature = $"{expectedName}|{expectedTraits}";
                if (outcome.IsServerUnreachable &&
                    string.Equals(_lastOfflineFailedSignature, signature, StringComparison.Ordinal))
                {
                    // 로컬 중계서버가 꺼져 있는 상태에서 동일 입력으로 재시도한 경우 자체 밸런스 심사 결과로 진행 허용
                    outcome = EmployeePersonaPresets.EvaluateLocalPersonaBalance(expectedName, expectedTraits, baseline);
                }
                else
                {
                    _isEvaluating = false;
                    if (outcome.IsServerUnreachable)
                    {
                        _lastOfflineFailedSignature = signature;
                        SetStatusMessage($"{outcome.ErrorMessage} (한 번 더 누르면 오프라인 자체 심사로 시작)", isError: true);
                    }
                    else
                    {
                        _lastOfflineFailedSignature = string.Empty;
                        SetStatusMessage(outcome.ErrorMessage, isError: true);
                    }

                    RestoreConfirmButtonState();
                    if (_confirmButtonLabelText != null)
                    {
                        _confirmButtonLabelText.text = "채용 확정 재시도  (1일차 영업 시작)";
                    }
                    return;
                }
            }

            _lastOfflineFailedSignature = string.Empty;
            _isEvaluating = false;
            RestoreConfirmButtonState();

            EmployeePersonaSetupData rawConfirmed = outcome.PreparedPersona;
            int confirmedDailyWage = EmployeePersonaPresets.ComputeDailyOperatingCostWon(rawConfirmed.HourlyWageWon);
            string formattedSummary = FormatSummaryForDailyWage(outcome.SummaryReason, confirmedDailyWage);
            EmployeePersonaSetupData confirmed = new EmployeePersonaSetupData(
                rawConfirmed.EmployeeName,
                rawConfirmed.PersonalityTraits,
                rawConfirmed.HourlyWageWon,
                rawConfirmed.Profile,
                formattedSummary);

            _currentProfile = confirmed.Profile;
            _currentHourlyWageWon = confirmed.HourlyWageWon;
            _currentEvaluationSummary = formattedSummary;
            _verifiedPersonaData = confirmed;
            _verifiedEvaluationSignature = $"{expectedName}|{expectedTraits}";
            _hasVerifiedEvaluation = true;

            RefreshCounterAndWage();
            SetStatusMessage($"[심사 완료] {formattedSummary}", isError: false);

            if (_confirmButtonLabelText != null)
            {
                _confirmButtonLabelText.text = $"일급 {confirmedDailyWage:N0}원으로 채용 확정 · 시작 →";
            }

            _audioPlayer?.PlaySfx(StoreSfxId.CheckoutCoin, 0.85f);
            PlayWageHighlightEffect();
        }

        private void ClearVerifiedEvaluationState()
        {
            _hasVerifiedEvaluation = false;
            _verifiedEvaluationSignature = string.Empty;
            if (_wageHighlightCoroutine != null)
            {
                StopCoroutine(_wageHighlightCoroutine);
                _wageHighlightCoroutine = null;
            }

            if (_wageBoxImage != null)
            {
                _wageBoxImage.color = _defaultWageBoxColor;
                _wageBoxImage.rectTransform.localScale = Vector3.one;
            }

            if (_wageBoxOutline != null)
            {
                Color c = _wageBoxOutline.effectColor;
                c.a = 0f;
                _wageBoxOutline.effectColor = c;
            }

            if (_confirmButtonLabelText != null && !_isEvaluating)
            {
                _confirmButtonLabelText.text = _defaultConfirmButtonLabel;
            }
        }

        private void PlayWageHighlightEffect()
        {
            if (_wageHighlightCoroutine != null)
            {
                StopCoroutine(_wageHighlightCoroutine);
            }

            if (isActiveAndEnabled && _wageBoxImage != null)
            {
                _wageHighlightCoroutine = StartCoroutine(CoPlayWageHighlightEffect());
            }
        }

        private IEnumerator CoPlayWageHighlightEffect()
        {
            RectTransform boxRt = _wageBoxImage.rectTransform;
            Color flashColor = new Color(1.0f, 0.90f, 0.46f, 0.96f);
            Color settledHighlightColor = new Color(1.0f, 0.95f, 0.72f, 0.92f);
            Color borderColor = new Color(0.84f, 0.52f, 0.10f, 1f);

            // 1. 스케일 펀치 + 황금빛 플래시 (0.45초)
            const float punchDuration = 0.45f;
            float elapsed = 0f;
            while (elapsed < punchDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / punchDuration);
                float bump = Mathf.Sin(t * Mathf.PI);
                boxRt.localScale = Vector3.one * (1f + 0.10f * bump);
                _wageBoxImage.color = Color.Lerp(flashColor, settledHighlightColor, t);
                if (_wageBoxOutline != null)
                {
                    borderColor.a = Mathf.Lerp(1f, 0.85f, t);
                    _wageBoxOutline.effectColor = borderColor;
                }
                yield return null;
            }

            boxRt.localScale = Vector3.one;
            _wageBoxImage.color = settledHighlightColor;
            if (_wageBoxOutline != null)
            {
                borderColor.a = 0.85f;
                _wageBoxOutline.effectColor = borderColor;
            }

            // 2. 확정 상태가 유지되는 동안 은은한 황금 테두리 맥동
            while (_hasVerifiedEvaluation && _wageBoxImage != null)
            {
                if (_wageBoxOutline != null)
                {
                    float pulse = 0.55f + 0.35f * Mathf.Sin(Time.unscaledTime * 3.8f);
                    borderColor.a = pulse;
                    _wageBoxOutline.effectColor = borderColor;
                }
                yield return null;
            }

            _wageHighlightCoroutine = null;
        }

        private static string FormatSummaryForDailyWage(string rawSummary, int dailyWageWon)
        {
            if (string.IsNullOrWhiteSpace(rawSummary))
            {
                return $"확정 일급은 {dailyWageWon:N0}원입니다.";
            }

            string replaced = Regex.Replace(
                rawSummary,
                @"시급은\s*[0-9,]+원입니다\.?",
                $"확정 일급은 {dailyWageWon:N0}원입니다.");
            if (replaced == rawSummary)
            {
                replaced = $"{rawSummary.Trim()} (확정 일급 {dailyWageWon:N0}원)";
            }

            return replaced;
        }

        private void BindAndRefreshEmployeePortrait()
        {
            if (_portraitImage == null)
            {
                Transform targetRoot = _panelRoot != null ? _panelRoot.transform : transform;
                Transform found = targetRoot.Find("ResumeClipboard/PaperContentArea/PortraitFrameBorder/PortraitPhotoMat/PortraitImage");
                if (found != null)
                {
                    _portraitImage = found.GetComponent<Image>();
                }
            }

            if (_portraitImage == null)
            {
                return;
            }

            CharacterAppearance resolved = ResolveEmployeeAppearance();
            if (_boundEmployeeAppearance != resolved)
            {
                UnbindEmployeePortraitEvents();
                _boundEmployeeAppearance = resolved;
                if (_boundEmployeeAppearance != null)
                {
                    _boundEmployeeAppearance.AppearanceChanged += HandleEmployeeAppearanceChanged;
                }
            }

            RebuildEmployeePortraitStage();
        }

        private void UnbindEmployeePortraitEvents()
        {
            if (_boundEmployeeAppearance != null)
            {
                _boundEmployeeAppearance.AppearanceChanged -= HandleEmployeeAppearanceChanged;
                _boundEmployeeAppearance = null;
            }
        }

        private void HandleEmployeeAppearanceChanged()
        {
            RebuildEmployeePortraitStage();
        }

        private void StopPortraitCaptureStage()
        {
            if (_portraitStage != null)
            {
                _portraitStage.SetActive(false);
                Destroy(_portraitStage);
                _portraitStage = null;
            }

            _portraitClone = null;
            _portraitCamera = null;
            _portraitHeadBone = null;
            _portraitSkin = null;
            _portraitCameraSyncFrames = 0;
            _lastPortraitSelectionHash = int.MinValue;
        }

        private void TickEmployeePortraitSync()
        {
            if (!IsVisible || _portraitImage == null)
            {
                return;
            }

            if (_boundEmployeeAppearance == null)
            {
                CharacterAppearance resolved = ResolveEmployeeAppearance();
                if (resolved != null)
                {
                    _boundEmployeeAppearance = resolved;
                    _boundEmployeeAppearance.AppearanceChanged += HandleEmployeeAppearanceChanged;
                }
            }

            int currentHash = ComputeAppearanceSelectionHash(_boundEmployeeAppearance);
            if (_portraitStage == null || _portraitClone == null || currentHash != _lastPortraitSelectionHash)
            {
                RebuildEmployeePortraitStage();
            }
            else if (_portraitCamera != null && _portraitCameraSyncFrames > 0)
            {
                _portraitCameraSyncFrames--;
                UpdatePortraitCameraFraming();
            }
        }

        private static int ComputeAppearanceSelectionHash(CharacterAppearance appearance)
        {
            if (appearance == null) return 0;
            int h = 17;
            h = h * 31 + appearance.SelectedIndex(AppearancePart.Model);
            h = h * 31 + appearance.SelectedIndex(AppearancePart.Hair);
            h = h * 31 + appearance.SelectedIndex(AppearancePart.Top);
            h = h * 31 + appearance.SelectedIndex(AppearancePart.Trousers);
            return h;
        }

        private static CharacterAppearance ResolveEmployeeAppearance()
        {
            GameObject empObj = GameObject.Find("Demo_Employee_NPC");
            if (empObj != null)
            {
                CharacterAppearance onEmp = empObj.GetComponent<CharacterAppearance>();
                if (onEmp != null) return onEmp;
            }

            CharacterAppearance[] all = FindObjectsByType<CharacterAppearance>(FindObjectsInactive.Include);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].IsEmployeeRole)
                {
                    return all[i];
                }
            }

            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].gameObject.name.IndexOf("Employee", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return all[i];
                }
            }

            return null;
        }

        private static GameObject ResolveEmployeePortraitVisualSource(CharacterAppearance appearance)
        {
            if (appearance != null && appearance.ActiveVisual != null)
            {
                return appearance.ActiveVisual;
            }

            GameObject empObj = GameObject.Find("Demo_Employee_NPC");
            if (empObj != null)
            {
                SkinnedMeshRenderer smr = empObj.GetComponentInChildren<SkinnedMeshRenderer>(false);
                if (smr != null)
                {
                    Animator anim = smr.GetComponentInParent<Animator>();
                    return anim != null ? anim.gameObject : smr.gameObject;
                }
            }

            return null;
        }

        private void EnsurePortraitRawImage()
        {
            if (_portraitImage == null) return;

            // CharacterCustomizationPanel과 동일한 기본 RenderTexture 설정(antiAliasing = 1)을 사용해
            // URP(m_MSAA = 1) 환경에서 MSAA 불일치로 텍스처가 비어 보이는 현상을 방지한다.
            if (_portraitRenderTexture == null)
            {
                _portraitRenderTexture = new RenderTexture(300, 384, 24);
                _portraitRenderTexture.Create();
            }
            else if (!_portraitRenderTexture.IsCreated())
            {
                _portraitRenderTexture.Create();
            }

            Transform container = _portraitImage.transform.parent != null
                ? _portraitImage.transform.parent
                : _portraitImage.transform;

            if (_portraitLiveImage == null)
            {
                Transform existing = container.Find("EmployeeLivePortrait");
                if (existing != null)
                {
                    _portraitLiveImage = existing.GetComponent<RawImage>();
                }
            }

            if (_portraitLiveImage == null)
            {
                GameObject rawObj = new GameObject("EmployeeLivePortrait", typeof(RectTransform), typeof(RawImage));
                rawObj.transform.SetParent(container, false);
                _portraitLiveImage = rawObj.GetComponent<RawImage>();
            }

            RectTransform srcRect = _portraitImage.rectTransform;
            RectTransform dstRect = _portraitLiveImage.rectTransform;
            if (container == _portraitImage.transform.parent)
            {
                dstRect.anchorMin = srcRect.anchorMin;
                dstRect.anchorMax = srcRect.anchorMax;
                dstRect.pivot = srcRect.pivot;
                dstRect.anchoredPosition = srcRect.anchoredPosition;
                dstRect.sizeDelta = srcRect.sizeDelta;
                dstRect.localScale = Vector3.one;
                dstRect.SetSiblingIndex(_portraitImage.transform.GetSiblingIndex() + 1);
            }
            else
            {
                dstRect.anchorMin = Vector2.zero;
                dstRect.anchorMax = Vector2.one;
                dstRect.offsetMin = Vector2.zero;
                dstRect.offsetMax = Vector2.zero;
                dstRect.localScale = Vector3.one;
            }

            _portraitLiveImage.texture = _portraitRenderTexture;
            _portraitLiveImage.uvRect = new Rect(0f, 0f, 1f, 1f);
            _portraitLiveImage.color = Color.white;
            _portraitLiveImage.raycastTarget = false;
            _portraitLiveImage.enabled = true;
            _portraitImage.enabled = false;
        }

        private void RebuildEmployeePortraitStage()
        {
            if (!isActiveAndEnabled || !IsVisible || _portraitImage == null)
            {
                return;
            }

            CharacterAppearance appearance = _boundEmployeeAppearance != null
                ? _boundEmployeeAppearance
                : ResolveEmployeeAppearance();
            GameObject visualSource = ResolveEmployeePortraitVisualSource(appearance);
            if (visualSource == null)
            {
                return;
            }

            StopPortraitCaptureStage();
            EnsurePortraitRawImage();

            // 이력서 화면이 열려 있는 동안만 전용 레이어(30) 카메라가 RenderTexture를 실시간 유지한다.
            // (OnDisable / SetVisible(false) / OnDestroy 시 즉시 파괴되어 인게임 부하 0 유지)
            _portraitStage = new GameObject("ResumeEmployeePortraitStage");
            _portraitStage.transform.position = new Vector3(0f, -2100f, 0f);

            GameObject staging = new GameObject("PortraitModelStaging");
            staging.transform.SetParent(_portraitStage.transform, false);
            staging.SetActive(false);

            _portraitClone = Instantiate(visualSource, staging.transform, false);
            _portraitClone.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

            foreach (Behaviour b in _portraitClone.GetComponentsInChildren<Behaviour>(true))
            {
                if (b != null && !(b is Animator))
                {
                    b.enabled = false;
                }
            }

            foreach (Collider col in _portraitClone.GetComponentsInChildren<Collider>(true))
            {
                if (col != null) col.enabled = false;
            }

            foreach (Rigidbody rb in _portraitClone.GetComponentsInChildren<Rigidbody>(true))
            {
                if (rb != null) rb.isKinematic = true;
            }

            _portraitSkin = _portraitClone.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (_portraitSkin != null)
            {
                _portraitSkin.shadowCastingMode = ShadowCastingMode.Off;
                _portraitSkin.updateWhenOffscreen = true;
                if (appearance != null)
                {
                    appearance.ApplyCurrentSelectionTo(_portraitClone, forceVisibleShadows: false);
                }
            }

            foreach (Transform tr in _portraitClone.GetComponentsInChildren<Transform>(true))
            {
                if (tr != null) tr.gameObject.layer = PortraitPreviewLayer;
            }

            foreach (Renderer r in _portraitClone.GetComponentsInChildren<Renderer>(true))
            {
                if (r != null)
                {
                    r.enabled = true;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                }
            }

            _portraitClone.SetActive(true);
            _portraitClone.transform.SetParent(_portraitStage.transform, false);
            Destroy(staging);

            Animator anim = _portraitClone.GetComponentInChildren<Animator>(true);
            if (anim != null)
            {
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                anim.enabled = true;
            }

            _portraitHeadBone = ResolvePortraitHeadBone(_portraitClone, anim);

            GameObject camObj = new GameObject("PortraitCamera", typeof(Camera));
            camObj.transform.SetParent(_portraitStage.transform, false);
            _portraitCamera = camObj.GetComponent<Camera>();
            _portraitCamera.clearFlags = CameraClearFlags.SolidColor;
            _portraitCamera.backgroundColor = new Color(0.84f, 0.89f, 0.94f, 1f);
            _portraitCamera.cullingMask = 1 << PortraitPreviewLayer;
            _portraitCamera.orthographic = true;
            _portraitCamera.orthographicSize = 0.31f;
            _portraitCamera.nearClipPlane = 0.1f;
            _portraitCamera.farClipPlane = 8f;
            _portraitCamera.allowMSAA = false;
            _portraitCamera.targetTexture = _portraitRenderTexture;

            GameObject keyLightObj = new GameObject("PortraitKeyLight", typeof(Light));
            keyLightObj.transform.SetParent(_portraitStage.transform, false);
            keyLightObj.transform.localPosition = new Vector3(0.75f, 2.25f, 2.4f);
            Light keyLight = keyLightObj.GetComponent<Light>();
            keyLight.type = LightType.Point;
            keyLight.color = new Color(1.00f, 0.98f, 0.95f, 1f);
            keyLight.shadows = LightShadows.None;
            keyLight.cullingMask = 1 << PortraitPreviewLayer;
            keyLight.range = 8f;
            keyLight.intensity = 5.5f;

            GameObject fillLightObj = new GameObject("PortraitFillLight", typeof(Light));
            fillLightObj.transform.SetParent(_portraitStage.transform, false);
            fillLightObj.transform.localPosition = new Vector3(-0.80f, 1.70f, 2.1f);
            Light fillLight = fillLightObj.GetComponent<Light>();
            fillLight.type = LightType.Point;
            fillLight.color = new Color(0.92f, 0.96f, 1.00f, 1f);
            fillLight.shadows = LightShadows.None;
            fillLight.cullingMask = 1 << PortraitPreviewLayer;
            fillLight.range = 8f;
            fillLight.intensity = 2.4f;

            _lastPortraitSelectionHash = ComputeAppearanceSelectionHash(appearance);
            _portraitCameraSyncFrames = 3;
            UpdatePortraitCameraFraming();
        }

        private static Transform ResolvePortraitHeadBone(GameObject clone, Animator anim)
        {
            if (anim != null && anim.isHuman)
            {
                Transform humanHead = anim.GetBoneTransform(HumanBodyBones.Head);
                if (humanHead != null) return humanHead;
            }

            if (clone != null)
            {
                foreach (Transform tr in clone.GetComponentsInChildren<Transform>(true))
                {
                    if (tr != null && (tr.name == "Head_M" || tr.name == "Head"))
                    {
                        return tr;
                    }
                }
            }

            return null;
        }

        private void UpdatePortraitCameraFraming()
        {
            if (_portraitStage == null || _portraitCamera == null)
            {
                return;
            }

            Vector3 headLocalFocus = new Vector3(0f, 1.56f, 0f);
            if (_portraitHeadBone != null)
            {
                Vector3 localBone = _portraitStage.transform.InverseTransformPoint(_portraitHeadBone.position);
                if (localBone.y >= 0.8f && localBone.y <= 2.3f)
                {
                    headLocalFocus = new Vector3(localBone.x, localBone.y + 0.04f, localBone.z);
                }
            }
            else if (_portraitSkin != null)
            {
                Bounds b = _portraitSkin.bounds;
                Vector3 localTop = _portraitStage.transform.InverseTransformPoint(new Vector3(b.center.x, b.max.y - 0.24f, b.center.z));
                if (localTop.y >= 0.8f && localTop.y <= 2.3f)
                {
                    headLocalFocus = localTop;
                }
            }

            _portraitCamera.transform.SetLocalPositionAndRotation(
                headLocalFocus + Vector3.forward * 3.2f,
                Quaternion.LookRotation(Vector3.back, Vector3.up));
        }
    }

    /// <summary>
    /// Unity uGUI 레거시 InputField의 한글 IME 조합 충돌을 보완한다.
    /// 1) 첫 클릭 시 자동 전체 선택(SelectAll)을 해제하고 문장 끝으로 캐럿을 배치해 한글 덮어쓰기/캐럿 어긋남을 막고,
    /// 2) Windows IME가 비포커스/전환 상태에서 들고 있던 잔존 조합 문자열('ㅇ' 등)을 취소·차단하며,
    /// 3) Unity 6 InputField.Insert()가 조합 중 caretPositionInternal(+compositionString.Length)을
    ///    누적 가산해 커서가 매 글자마다 +1씩 뒤로 밀리는 버그를 보정하고,
    /// 4) Ctrl+A/드래그 선택 상태에서 한글 조합 시작 시 선택 영역을 먼저 삭제한 뒤 조합을 받는다.
    /// </summary>
    internal sealed class KoreanImeInputFieldHelper
    {
        private static readonly FieldInfo s_caretPositionField =
            typeof(InputField).GetField("m_CaretPosition", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo s_caretSelectPositionField =
            typeof(InputField).GetField("m_CaretSelectPosition", BindingFlags.Instance | BindingFlags.NonPublic);

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        private const uint NiCompositionStr = 0x0015;
        private const uint CpsCancel = 0x0004;

        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        [DllImport("imm32.dll")]
        private static extern IntPtr ImmGetContext(IntPtr hWnd);

        [DllImport("imm32.dll")]
        private static extern bool ImmNotifyIME(IntPtr hImc, uint dwAction, uint dwIndex, uint dwValue);

        [DllImport("imm32.dll")]
        private static extern bool ImmReleaseContext(IntPtr hWnd, IntPtr hImc);
#endif

        private readonly InputField _field;
        private readonly bool _placeCaretAtEndOnFocus;
        private readonly bool _normalizeNewlinesToSpace;
        private bool _wasFocused;
        private bool _listening;
        private bool _isInternalTextMutation;
        private string _lastText = string.Empty;
        private int _lastRawCaretPos;
        private bool _hadSelectionBeforeComposition;
        private int _prevCompLen;

        public KoreanImeInputFieldHelper(
            InputField field,
            bool placeCaretAtEndOnFocus,
            bool normalizeNewlinesToSpace)
        {
            _field = field;
            _placeCaretAtEndOnFocus = placeCaretAtEndOnFocus;
            _normalizeNewlinesToSpace = normalizeNewlinesToSpace;
            ConfigureField();
            Attach();
            SyncSnapshot();
        }

        public void ConfigureField()
        {
            if (_field == null)
            {
                return;
            }

            Navigation nav = _field.navigation;
            nav.mode = Navigation.Mode.None;
            _field.navigation = nav;

            _field.customCaretColor = true;
            _field.caretWidth = Mathf.Max(_field.caretWidth, 2);

            if (_field.textComponent != null)
            {
                _field.textComponent.supportRichText = false;
                _field.textComponent.horizontalOverflow = _field.multiLine
                    ? HorizontalWrapMode.Wrap
                    : HorizontalWrapMode.Overflow;
                _field.textComponent.verticalOverflow = _field.multiLine
                    ? VerticalWrapMode.Truncate
                    : VerticalWrapMode.Overflow;
            }

            if (_normalizeNewlinesToSpace)
            {
                _field.onValidateInput = ValidateSingleLineTraitChar;
            }

            Attach();
        }

        public void Attach()
        {
            if (_field == null || _listening)
            {
                return;
            }

            _field.onValueChanged.AddListener(HandleFieldValueChanged);
            _listening = true;
        }

        public void Dispose()
        {
            if (_field != null && _listening)
            {
                _field.onValueChanged.RemoveListener(HandleFieldValueChanged);
            }

            _listening = false;
            _wasFocused = false;
            _hadSelectionBeforeComposition = false;
            _prevCompLen = 0;
        }

        public void ResetFocusTracking()
        {
            _wasFocused = _field != null && _field.isFocused;
        }

        public void SyncSnapshot()
        {
            if (_field == null)
            {
                _lastText = string.Empty;
                _lastRawCaretPos = 0;
                _prevCompLen = 0;
                _hadSelectionBeforeComposition = false;
                return;
            }

            _lastText = _field.text ?? string.Empty;
            _lastRawCaretPos = TryGetRawCaretPositions(out int anchor, out _)
                ? Mathf.Clamp(anchor, 0, _lastText.Length)
                : _lastText.Length;
            _prevCompLen = GetCurrentImeCompositionString().Length;
            _hadSelectionBeforeComposition = false;
        }

        public void TickUpdate()
        {
            if (_field == null || !_field.isFocused)
            {
                return;
            }

            ResolveSelectionBeforeImeComposition();
        }

        public void TickLateUpdate()
        {
            if (_field == null)
            {
                return;
            }

            bool isFocusedNow = _field.isFocused;
            if (isFocusedNow && !_wasFocused)
            {
                if (!string.IsNullOrEmpty(GetCurrentImeCompositionString()))
                {
                    CancelWindowsImeComposition();
                    SetImeCompositionMode(IMECompositionMode.Off);
                    SetImeCompositionMode(IMECompositionMode.On);
                }
                else
                {
                    SetImeCompositionMode(IMECompositionMode.On);
                }

                if (_placeCaretAtEndOnFocus)
                {
                    int endIndex = (_field.text ?? string.Empty).Length;
                    SetRawCaretPositions(endIndex, endIndex);
                    _field.ForceLabelUpdate();
                }

                SyncSnapshot();
            }

            if (isFocusedNow)
            {
                ResolveSelectionBeforeImeComposition();
            }

            _wasFocused = isFocusedNow;
        }

        public static void CancelWindowsImeComposition()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            IntPtr hWnd = IntPtr.Zero;
            IntPtr hImc = IntPtr.Zero;
            try
            {
                hWnd = GetActiveWindow();
                if (hWnd == IntPtr.Zero)
                {
                    return;
                }

                hImc = ImmGetContext(hWnd);
                if (hImc != IntPtr.Zero)
                {
                    ImmNotifyIME(hImc, NiCompositionStr, CpsCancel, 0);
                }
            }
            catch
            {
            }
            finally
            {
                if (hWnd != IntPtr.Zero && hImc != IntPtr.Zero)
                {
                    try
                    {
                        ImmReleaseContext(hWnd, hImc);
                    }
                    catch
                    {
                    }
                }
            }
#endif
        }

        public static void SetImeCompositionMode(IMECompositionMode mode)
        {
            try
            {
                EventSystem es = EventSystem.current;
                BaseInputModule module = es != null ? es.currentInputModule : null;
                BaseInput input = module != null ? module.input : null;
                if (input != null && input.imeCompositionMode != mode)
                {
                    input.imeCompositionMode = mode;
                }
            }
            catch
            {
            }
        }

        public static void ClearAndDisableIme()
        {
            if (!string.IsNullOrEmpty(GetCurrentImeCompositionString()))
            {
                CancelWindowsImeComposition();
            }

            SetImeCompositionMode(IMECompositionMode.Off);
        }

        public static string GetCurrentImeCompositionString()
        {
            try
            {
                EventSystem es = EventSystem.current;
                BaseInputModule module = es != null ? es.currentInputModule : null;
                BaseInput input = module != null ? module.input : null;
                return input != null && !string.IsNullOrEmpty(input.compositionString)
                    ? input.compositionString
                    : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        public static string GetResolvedInputText(InputField field)
        {
            if (field == null)
            {
                return string.Empty;
            }

            string combined = field.text ?? string.Empty;
            if (!field.isFocused)
            {
                return combined;
            }

            string composing = GetCurrentImeCompositionString();
            if (!string.IsNullOrEmpty(composing) && !combined.EndsWith(composing, StringComparison.Ordinal))
            {
                combined += composing;
            }

            return combined;
        }

        private static char ValidateSingleLineTraitChar(string text, int charIndex, char addedChar)
        {
            return addedChar == '\r' || addedChar == '\n' ? ' ' : addedChar;
        }

        private void HandleFieldValueChanged(string newText)
        {
            string safeNew = newText ?? string.Empty;
            if (_isInternalTextMutation || _field == null || !_field.isFocused)
            {
                _lastText = safeNew;
                _lastRawCaretPos = TryGetRawCaretPositions(out int anchor, out _)
                    ? Mathf.Clamp(anchor, 0, safeNew.Length)
                    : safeNew.Length;
                return;
            }

            int compLen = GetCurrentImeCompositionString().Length;
            int deltaLen = safeNew.Length - _lastText.Length;
            if (compLen > 0 &&
                deltaLen > 0 &&
                TryGetRawCaretPositions(out int curAnchor, out int curFocus) &&
                curAnchor == curFocus)
            {
                int expectedPos = Mathf.Clamp(_lastRawCaretPos + deltaLen, 0, safeNew.Length);
                if (curAnchor > expectedPos && (curAnchor - expectedPos) <= compLen)
                {
                    SetRawCaretPositions(expectedPos, expectedPos);
                }
            }

            _lastText = safeNew;
            _lastRawCaretPos = TryGetRawCaretPositions(out int updatedAnchor, out _)
                ? Mathf.Clamp(updatedAnchor, 0, safeNew.Length)
                : safeNew.Length;
        }

        private void ResolveSelectionBeforeImeComposition()
        {
            int compLen = GetCurrentImeCompositionString().Length;
            string currentText = _field.text ?? string.Empty;

            if (compLen == 0)
            {
                if (TryGetRawCaretPositions(out int anchor, out int focus))
                {
                    _hadSelectionBeforeComposition = anchor != focus;
                    _lastText = currentText;
                    _lastRawCaretPos = Mathf.Clamp(anchor, 0, currentText.Length);
                }
                else
                {
                    _hadSelectionBeforeComposition = false;
                }

                _prevCompLen = 0;
                return;
            }

            if (_prevCompLen == 0 &&
                _hadSelectionBeforeComposition &&
                TryGetRawCaretPositions(out int rawAnchor, out int rawFocus) &&
                rawAnchor != rawFocus)
            {
                int start = Mathf.Clamp(Mathf.Min(rawAnchor, rawFocus), 0, currentText.Length);
                int end = Mathf.Clamp(Mathf.Max(rawAnchor, rawFocus), 0, currentText.Length);
                string replaced = currentText.Substring(0, start) + currentText.Substring(end);

                _isInternalTextMutation = true;
                try
                {
                    _field.text = replaced;
                }
                finally
                {
                    _isInternalTextMutation = false;
                }

                SetRawCaretPositions(start, start);
                _field.ForceLabelUpdate();
                _lastText = replaced;
                _lastRawCaretPos = start;
                _hadSelectionBeforeComposition = false;
            }
            else if (string.Equals(currentText, _lastText, StringComparison.Ordinal) &&
                     TryGetRawCaretPositions(out int curAnchor, out int curFocus) &&
                     curAnchor == curFocus)
            {
                _lastRawCaretPos = Mathf.Clamp(curAnchor, 0, currentText.Length);
            }

            _prevCompLen = compLen;
        }

        private bool TryGetRawCaretPositions(out int anchor, out int focus)
        {
            if (s_caretPositionField == null || s_caretSelectPositionField == null)
            {
                anchor = 0;
                focus = 0;
                return false;
            }

            anchor = s_caretPositionField.GetValue(_field) is int rawAnchor ? rawAnchor : 0;
            focus = s_caretSelectPositionField.GetValue(_field) is int rawFocus ? rawFocus : 0;
            return true;
        }

        private void SetRawCaretPositions(int anchor, int focus)
        {
            string cur = _field.text ?? string.Empty;
            int clampedAnchor = Mathf.Clamp(anchor, 0, cur.Length);
            int clampedFocus = Mathf.Clamp(focus, 0, cur.Length);

            if (s_caretPositionField != null)
            {
                s_caretPositionField.SetValue(_field, clampedAnchor);
            }

            if (s_caretSelectPositionField != null)
            {
                s_caretSelectPositionField.SetValue(_field, clampedFocus);
            }
        }
    }
}
