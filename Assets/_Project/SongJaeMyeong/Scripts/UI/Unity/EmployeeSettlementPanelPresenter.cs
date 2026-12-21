using System;
using OpenSourceTeam6.UI.Core;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSourceTeam6.UI.Unity
{
    /// <summary>
    /// 일차 매출 정산(영수증 확인) 직후 열리는 [알바 정산 화면] 프리젠터.
    /// 0일차 이력서 종이(클립보드) 양식 위에 플레이어가 입력했던 이름·성격·AI 심사평과
    /// 당일 근무 후 스트레스·피로도·충성도·보유 자산을 출력하고,
    /// 하단에서 [시급 내리기] / [시급 유지] / [시급 올리기]를 선택해 다음 일차에 반영한다.
    /// </summary>
    public sealed class EmployeeSettlementPanelPresenter : MonoBehaviour
    {
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private Text headerTitleText;
        [SerializeField] private Text resumeInfoBodyText;
        [SerializeField] private Text statusAndAssetBodyText;
        [SerializeField] private Text conditionAdviceText;
        [SerializeField] private Button wageCutButton;
        [SerializeField] private Button wageFreezeButton;
        [SerializeField] private Button wageRaiseButton;
        [SerializeField] private Text wagePreviewText;
        [SerializeField] private Button confirmNextDayButton;
        [SerializeField] private Text confirmNextDayButtonLabel;

        private IStoreAudioPlayer audioPlayer;
        private ScrollRect infoScrollRect;
        private EmployeePersonaSetupData currentPersona;
        private DaySettlementResult currentDayResult;
        private EmployeeHudSnapshot currentEmployeeSnapshot;
        private WageAdjustmentOption selectedOption = WageAdjustmentOption.Freeze;

        public bool IsVisible => (panelRoot != null ? panelRoot : gameObject).activeSelf;
        public WageAdjustmentOption SelectedOption => selectedOption;

        public event Action<WageAdjustmentOption, EmployeePersonaSetupData> WageSettlementConfirmed;

        public void BindAudioPlayer(IStoreAudioPlayer player)
        {
            audioPlayer = player;
        }

        private void OnEnable()
        {
            BindButtons();
        }

        private void OnDisable()
        {
            UnbindButtons();
        }

        private void BindButtons()
        {
            UnbindButtons();
            if (wageCutButton != null) wageCutButton.onClick.AddListener(HandleWageCutClicked);
            if (wageFreezeButton != null) wageFreezeButton.onClick.AddListener(HandleWageFreezeClicked);
            if (wageRaiseButton != null) wageRaiseButton.onClick.AddListener(HandleWageRaiseClicked);
            if (confirmNextDayButton != null) confirmNextDayButton.onClick.AddListener(HandleConfirmClicked);
        }

        private void UnbindButtons()
        {
            if (wageCutButton != null) wageCutButton.onClick.RemoveListener(HandleWageCutClicked);
            if (wageFreezeButton != null) wageFreezeButton.onClick.RemoveListener(HandleWageFreezeClicked);
            if (wageRaiseButton != null) wageRaiseButton.onClick.RemoveListener(HandleWageRaiseClicked);
            if (confirmNextDayButton != null) confirmNextDayButton.onClick.RemoveListener(HandleConfirmClicked);
        }

        public void SetVisible(bool visible)
        {
            GameObject target = panelRoot != null ? panelRoot : gameObject;
            if (target.activeSelf != visible)
            {
                target.SetActive(visible);
            }
        }

        public void RenderEmployeeSettlement(
            DaySettlementResult dayResult,
            EmployeePersonaSetupData persona,
            EmployeeHudSnapshot employeeSnapshot,
            Font fallbackFont = null,
            Sprite clipboardSprite = null)
        {
            EnsureRuntimeUiBuilt(fallbackFont, clipboardSprite);
            BindButtons();

            currentDayResult = dayResult;
            currentPersona = persona;
            currentEmployeeSnapshot = employeeSnapshot;
            selectedOption = WageAdjustmentOption.Freeze;

            if (headerTitleText != null)
            {
                headerTitleText.text = $"[ {dayResult.DayNumber}일차 마감  ·  알바 이력서 및 일급 정산 ]";
            }

            int baseDailyWage = EmployeePersonaPresets.ComputeDailyOperatingCostWon(
                persona.HourlyWageWon > 0 ? persona.HourlyWageWon : EmployeePersonaPresets.DefaultHourlyWageWon);
            string evalSummary = !string.IsNullOrWhiteSpace(persona.EvaluationSummary)
                ? persona.EvaluationSummary
                : $"표준 채용 프로필 적용 · 확정 일급 {baseDailyWage:N0}원";

            if (resumeInfoBodyText != null)
            {
                resumeInfoBodyText.text =
                    $"[ 알바 기본 정보 ]\n" +
                    $"• 성명 :  {persona.EmployeeName}   |   기준 일급 :  {baseDailyWage:N0}원\n" +
                    $"• 성격 :  \"{persona.PersonalityTraits}\"\n" +
                    $"• 심사평 :  {evalSummary}";
            }

            int currentWage = persona.HourlyWageWon > 0 ? persona.HourlyWageWon : EmployeePersonaPresets.DefaultHourlyWageWon;
            int dailyWageCost = EmployeePersonaPresets.ComputeDailyOperatingCostWon(currentWage);
            int stressInt = Mathf.RoundToInt(employeeSnapshot.Stress);
            int fatigueInt = Mathf.RoundToInt(employeeSnapshot.Fatigue);
            int loyaltyInt = Mathf.RoundToInt(employeeSnapshot.Loyalty);

            if (statusAndAssetBodyText != null)
            {
                string carryText = dayResult.StartingBalanceWon < 0
                    ? $"{dayResult.StartingBalanceWon:N0}원 (적자)"
                    : $"{dayResult.StartingBalanceWon:N0}원";
                statusAndAssetBodyText.text =
                    $"[ 오늘 정산 및 알바 상태 ]\n" +
                    $"• 전일 {carryText} + 당일 매출 +{dayResult.FinalSalesRevenueWon:N0}원 = 보유 {dayResult.FinalBalanceWon:N0}원\n" +
                    $"• 현재 일급 :  {dailyWageCost:N0}원  (차감 후 {dayResult.DayNumber + 1}일차 이월 · 적자 허용)\n" +
                    $"• 알바 상태 :  스트레스 {stressInt}/100  |  피로도 {fatigueInt}/100  |  충성도 {loyaltyInt}/100";
            }

            if (conditionAdviceText != null)
            {
                string advice;
                if (stressInt >= 65)
                {
                    advice = "※ [스트레스 경고] 스트레스가 높아 매출 효율이 떨어지고 있습니다! 일급을 올려 스트레스를 낮추거나 내일 바른말·칭찬을 건네세요.";
                    conditionAdviceText.color = new Color(0.68f, 0.16f, 0.14f, 1f);
                }
                else if (fatigueInt >= 45)
                {
                    advice = "※ [피로도 누적 권고] 피로도가 쌓여 실수·농땡이 확률이 증가합니다. 내일 영업 중 '잠깐 쉬어' 휴식 명령을 권장합니다.";
                    conditionAdviceText.color = new Color(0.58f, 0.32f, 0.08f, 1f);
                }
                else if (loyaltyInt >= 80)
                {
                    advice = "※ [충성도 우수] 높은 충성도로 업무 거부 확률이 낮습니다. 일급 인상으로 충성도를 유지하면 긍정 엔딩 분기에 유리합니다.";
                    conditionAdviceText.color = new Color(0.12f, 0.42f, 0.34f, 1f);
                }
                else
                {
                    advice = "※ [안정 상태] 보유 자산과 알바의 급여 민감도를 고려하여 내일 적용할 일급을 아래에서 선택해 주세요.";
                    conditionAdviceText.color = new Color(0.18f, 0.34f, 0.30f, 1f);
                }
                conditionAdviceText.text = advice;
            }

            if (confirmNextDayButtonLabel != null)
            {
                confirmNextDayButtonLabel.text = $"일급 정산 확정  ·  {dayResult.DayNumber + 1}일차 영업 시작  →";
            }

            RefreshSelectionPreview();

            Canvas.ForceUpdateCanvases();
            if (infoScrollRect != null)
            {
                infoScrollRect.StopMovement();
                infoScrollRect.verticalNormalizedPosition = 1f;
            }
        }

        private void HandleWageCutClicked()
        {
            audioPlayer?.PlaySfx(StoreSfxId.UiClick);
            selectedOption = WageAdjustmentOption.Cut;
            RefreshSelectionPreview();
        }

        private void HandleWageFreezeClicked()
        {
            audioPlayer?.PlaySfx(StoreSfxId.UiClick);
            selectedOption = WageAdjustmentOption.Freeze;
            RefreshSelectionPreview();
        }

        private void HandleWageRaiseClicked()
        {
            audioPlayer?.PlaySfx(StoreSfxId.UiClick);
            selectedOption = WageAdjustmentOption.Raise;
            RefreshSelectionPreview();
        }

        private void HandleConfirmClicked()
        {
            audioPlayer?.PlaySfx(StoreSfxId.PencilWrite);
            EmployeePersonaSetupData updatedPersona = BuildAdjustedPersonaForNextDay(
                currentPersona,
                currentEmployeeSnapshot,
                selectedOption);
            WageSettlementConfirmed?.Invoke(selectedOption, updatedPersona);
        }

        public static EmployeePersonaSetupData BuildAdjustedPersonaForNextDay(
            EmployeePersonaSetupData persona,
            EmployeeHudSnapshot snapshot,
            WageAdjustmentOption option)
        {
            ComputeNextDayPreview(
                persona,
                snapshot,
                option,
                out int nextHourlyWage,
                out _,
                out float nextStress,
                out float nextLoyalty,
                out _,
                out _);

            EmployeePersonalityProfile p = persona.Profile;
            EmployeePersonalityProfile updatedProfile = new EmployeePersonalityProfile(
                p.Diligence,
                p.Laziness,
                nextLoyalty,
                p.Archetype,
                nextStress,
                p.WorkStressMultiplier,
                p.RestRecoveryMultiplier,
                p.TaskSwitchMultiplier,
                p.HarshToneMultiplier,
                p.PraiseRecoveryMultiplier,
                p.AmbiguousCommandPenalty,
                p.WageSensitivityMultiplier,
                p.MoveSpeedMultiplier,
                p.WorkFatigueMultiplier);

            string optionKor = option == WageAdjustmentOption.Raise
                ? "일급 인상"
                : (option == WageAdjustmentOption.Cut ? "일급 삭감" : "일급 동결");
            int nextDailyWage = EmployeePersonaPresets.ComputeDailyOperatingCostWon(nextHourlyWage);
            string summary = $"{optionKor} 적용 → 일급 {nextDailyWage:N0}원 (초기 스트레스 {Mathf.RoundToInt(nextStress)} · 충성도 {Mathf.RoundToInt(nextLoyalty)})";

            return new EmployeePersonaSetupData(
                persona.EmployeeName,
                persona.PersonalityTraits,
                nextHourlyWage,
                updatedProfile,
                summary);
        }

        private static void ComputeNextDayPreview(
            EmployeePersonaSetupData persona,
            EmployeeHudSnapshot snapshot,
            WageAdjustmentOption option,
            out int nextHourlyWageWon,
            out int nextDailyOperatingCostWon,
            out float nextInitialStress,
            out float nextLoyalty,
            out int stressDeltaInt,
            out int loyaltyDeltaInt)
        {
            int curWage = persona.HourlyWageWon > 0 ? persona.HourlyWageWon : EmployeePersonaPresets.DefaultHourlyWageWon;
            float sens = Mathf.Max(0.5f, persona.Profile.WageSensitivityMultiplier);

            switch (option)
            {
                case WageAdjustmentOption.Cut:
                    nextHourlyWageWon = Mathf.Max(6000, Mathf.RoundToInt((curWage * 0.90f) / 100f) * 100);
                    break;
                case WageAdjustmentOption.Raise:
                    nextHourlyWageWon = Mathf.Min(30000, Mathf.RoundToInt((curWage * 1.10f) / 100f) * 100);
                    break;
                default:
                    nextHourlyWageWon = curWage;
                    break;
            }

            nextDailyOperatingCostWon = EmployeePersonaPresets.ComputeDailyOperatingCostWon(nextHourlyWageWon);

            float rawStressDelta = StressRules.EvaluateWageAdjustmentStressDelta(option, persona.Profile);
            float rawLoyaltyDelta = option == WageAdjustmentOption.Raise
                ? 10f * sens
                : (option == WageAdjustmentOption.Cut ? -12f * sens : 2f);

            nextInitialStress = StressRules.ClampStat(snapshot.Stress + rawStressDelta);
            nextLoyalty = StressRules.ClampStat(snapshot.Loyalty + rawLoyaltyDelta);
            stressDeltaInt = Mathf.RoundToInt(nextInitialStress - snapshot.Stress);
            loyaltyDeltaInt = Mathf.RoundToInt(nextLoyalty - snapshot.Loyalty);
        }

        private void RefreshSelectionPreview()
        {
            ComputeNextDayPreview(
                currentPersona,
                currentEmployeeSnapshot,
                selectedOption,
                out int nextWage,
                out int nextDailyCost,
                out float nextStress,
                out float nextLoyalty,
                out int stressDelta,
                out int loyaltyDelta);

            HighlightOptionButton(wageCutButton, selectedOption == WageAdjustmentOption.Cut, new Color(0.86f, 0.42f, 0.36f, 1f));
            HighlightOptionButton(wageFreezeButton, selectedOption == WageAdjustmentOption.Freeze, new Color(0.42f, 0.56f, 0.68f, 1f));
            HighlightOptionButton(wageRaiseButton, selectedOption == WageAdjustmentOption.Raise, new Color(0.24f, 0.68f, 0.52f, 1f));

            if (wagePreviewText != null)
            {
                string optLabel = selectedOption == WageAdjustmentOption.Cut
                    ? "[일급 -10%]"
                    : (selectedOption == WageAdjustmentOption.Raise ? "[일급 +10%]" : "[일급 동결]");
                string sSign = stressDelta >= 0 ? "+" : "";
                string lSign = loyaltyDelta >= 0 ? "+" : "";
                int projectedCarryWon = currentDayResult.FinalBalanceWon - nextDailyCost;
                string carryLabel = projectedCarryWon < 0
                    ? $"{projectedCarryWon:N0}원 (적자 이월!)"
                    : $"{projectedCarryWon:N0}원";

                wagePreviewText.text =
                    $"▶ {optLabel}  일급 -{nextDailyCost:N0}원  →  {currentDayResult.DayNumber + 1}일차 이월 {carryLabel}\n" +
                    $"예상 스트레스 {Mathf.RoundToInt(nextStress)} ({sSign}{stressDelta})   |   예상 충성도 {Mathf.RoundToInt(nextLoyalty)} ({lSign}{loyaltyDelta})";
            }
        }

        private static void HighlightOptionButton(Button btn, bool isSelected, Color activeColor)
        {
            if (btn == null) return;
            Image img = btn.GetComponent<Image>();
            if (img != null)
            {
                img.color = isSelected ? activeColor : new Color(0.88f, 0.85f, 0.78f, 0.95f);
            }

            Text txt = btn.GetComponentInChildren<Text>(true);
            if (txt != null)
            {
                txt.color = isSelected ? Color.white : new Color(0.16f, 0.15f, 0.13f, 1f);
                txt.fontStyle = FontStyle.Normal;
            }
        }

        public void EnsureRuntimeUiBuilt(Font fallbackFont = null, Sprite clipboardSprite = null)
        {
            if (panelRoot == null)
            {
                panelRoot = gameObject;
            }

            Transform upgradedScroll = panelRoot.transform.Find("EmployeeSettlementPaper/PaperContentArea/SettlementContent/EmployeeInfoScrollView");
            if (upgradedScroll != null &&
                infoScrollRect != null &&
                headerTitleText != null &&
                resumeInfoBodyText != null &&
                wageFreezeButton != null &&
                resumeInfoBodyText.fontSize >= 19 &&
                (fallbackFont == null || resumeInfoBodyText.font == fallbackFont))
            {
                return;
            }

            // 구버전 레이아웃(클립보드 금속 집게·가죽 테두리 침범 버전)이 남아 있으면 정리 후 정확한 종이 규격으로 재구성
            for (int i = panelRoot.transform.childCount - 1; i >= 0; i--)
            {
                GameObject oldChild = panelRoot.transform.GetChild(i).gameObject;
                if (Application.isPlaying)
                {
                    Destroy(oldChild);
                }
                else
                {
                    DestroyImmediate(oldChild);
                }
            }

            UiCrispTypographyUtility.EnableScreenPixelAlignment(panelRoot.GetComponentInParent<Canvas>(true));
            Font font = fallbackFont != null ? fallbackFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            RectTransform rootRt = panelRoot.GetComponent<RectTransform>();
            if (rootRt == null) rootRt = panelRoot.AddComponent<RectTransform>();
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.pivot = new Vector2(0.5f, 0.5f);
            rootRt.anchoredPosition = Vector2.zero;
            rootRt.sizeDelta = Vector2.zero;

            Image dimImg = panelRoot.GetComponent<Image>();
            if (dimImg == null) dimImg = panelRoot.AddComponent<Image>();
            dimImg.color = new Color(0.02f, 0.03f, 0.05f, 0.66f);

            // 0일차 채용 이력서(PersonaSetupPanel)와 100% 동일한 클립보드 규격 (906x1326 비율 -> 697x1020)
            GameObject sheetObj = new GameObject("EmployeeSettlementPaper", typeof(RectTransform), typeof(Image));
            sheetObj.transform.SetParent(panelRoot.transform, false);
            RectTransform sheetRt = sheetObj.GetComponent<RectTransform>();
            sheetRt.anchorMin = new Vector2(0.5f, 0.5f);
            sheetRt.anchorMax = new Vector2(0.5f, 0.5f);
            sheetRt.pivot = new Vector2(0.5f, 0.5f);
            sheetRt.anchoredPosition = Vector2.zero;
            sheetRt.sizeDelta = new Vector2(697f, 1020f);

            Image sheetImg = sheetObj.GetComponent<Image>();
            if (clipboardSprite != null)
            {
                sheetImg.sprite = clipboardSprite;
                sheetImg.type = Image.Type.Simple;
                sheetImg.preserveAspect = true;
                sheetImg.color = Color.white;
            }
            else
            {
                sheetImg.color = new Color(0.96f, 0.94f, 0.88f, 0.99f);
            }

            // 클립보드 내부 실제 흰 종이 영역 (좌우 84px, 상단 금속 클립 아래 172px, 하단 88px -> 529 x 760)
            GameObject contentArea = new GameObject("PaperContentArea", typeof(RectTransform));
            contentArea.transform.SetParent(sheetObj.transform, false);
            RectTransform contentRt = contentArea.GetComponent<RectTransform>();
            contentRt.anchorMin = Vector2.zero;
            contentRt.anchorMax = Vector2.one;
            contentRt.pivot = new Vector2(0.5f, 0.5f);
            contentRt.offsetMin = new Vector2(84f, 88f);
            contentRt.offsetMax = new Vector2(-84f, -172f);

            // Render screen-space text directly at its authored display size.
            GameObject settlementContent = new GameObject("SettlementContent", typeof(RectTransform));
            settlementContent.transform.SetParent(contentArea.transform, false);
            RectTransform settlementRt = settlementContent.GetComponent<RectTransform>();
            settlementRt.anchorMin = new Vector2(0.5f, 0.5f);
            settlementRt.anchorMax = new Vector2(0.5f, 0.5f);
            settlementRt.pivot = new Vector2(0.5f, 0.5f);
            settlementRt.anchoredPosition = Vector2.zero;
            settlementRt.sizeDelta = new Vector2(529f, 760f);

            Color inkPrimary = new Color(0.14f, 0.13f, 0.12f, 1f);
            Color inkSecondary = new Color(0.36f, 0.34f, 0.30f, 1f);
            Color inkAccent = new Color(0.12f, 0.42f, 0.36f, 1f);
            Color inkRule = new Color(0.24f, 0.22f, 0.20f, 0.46f);
            Color boxBg = new Color(0.99f, 0.98f, 0.94f, 0.78f);

            Text subHeader = CreateRuntimeText(
                "SettlementSubHeader",
                settlementContent.transform,
                font,
                "일일 마감  ·  스태프 근무 평가 및 급여 정산표",
                17,
                FontStyle.Normal,
                inkSecondary,
                TextAnchor.MiddleCenter);
            SetRect(subHeader.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -2f), new Vector2(0f, 22f));

            headerTitleText = CreateRuntimeText(
                "HeaderTitleText",
                settlementContent.transform,
                font,
                "[ 1일차 마감  ·  알바 이력서 및 일급 정산 ]",
                25,
                FontStyle.Normal,
                inkPrimary,
                TextAnchor.MiddleCenter);
            SetRect(headerTitleText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -24f), new Vector2(0f, 35f));

            CreateRuntimeRule("HeaderRuleBold", settlementContent.transform, -62f, 2.25f, new Color(0.18f, 0.16f, 0.15f, 0.78f));
            CreateRuntimeRule("HeaderRuleThin", settlementContent.transform, -66f, 1f, inkRule);

            // 상단 정보 영역 (이력서 · 오늘 정산/상태 · 컨디션 권고) 자동 높이 스크롤 뷰
            GameObject scrollObj = new GameObject("EmployeeInfoScrollView", typeof(RectTransform), typeof(Image), typeof(ScrollRect));
            scrollObj.transform.SetParent(settlementContent.transform, false);
            SetRect(scrollObj.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -71f), new Vector2(0f, 388f));
            Image scrollHitImg = scrollObj.GetComponent<Image>();
            scrollHitImg.color = new Color(0f, 0f, 0f, 0f);
            scrollHitImg.raycastTarget = true;

            GameObject viewportObj = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            viewportObj.transform.SetParent(scrollObj.transform, false);
            RectTransform viewportRt = viewportObj.GetComponent<RectTransform>();
            viewportRt.anchorMin = Vector2.zero;
            viewportRt.anchorMax = Vector2.one;
            viewportRt.pivot = new Vector2(0.5f, 1f);
            viewportRt.offsetMin = Vector2.zero;
            viewportRt.offsetMax = new Vector2(-11f, 0f);
            Image viewportImg = viewportObj.GetComponent<Image>();
            viewportImg.color = new Color(0f, 0f, 0f, 0f);
            viewportImg.raycastTarget = true;

            GameObject scrollContentObj = new GameObject("ScrollContent", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            scrollContentObj.transform.SetParent(viewportObj.transform, false);
            RectTransform scrollContentRt = scrollContentObj.GetComponent<RectTransform>();
            SetRect(scrollContentRt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, Vector2.zero);
            VerticalLayoutGroup contentLayout = scrollContentObj.GetComponent<VerticalLayoutGroup>();
            contentLayout.padding = new RectOffset(1, 3, 3, 5);
            contentLayout.spacing = 8f;
            contentLayout.childAlignment = TextAnchor.UpperLeft;
            contentLayout.childControlWidth = true;
            contentLayout.childControlHeight = true;
            contentLayout.childForceExpandWidth = true;
            contentLayout.childForceExpandHeight = false;
            ContentSizeFitter contentFitter = scrollContentObj.GetComponent<ContentSizeFitter>();
            contentFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            contentFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            GameObject sbObj = new GameObject("ScrollbarVertical", typeof(RectTransform), typeof(Image), typeof(Scrollbar));
            sbObj.transform.SetParent(scrollObj.transform, false);
            SetRect(sbObj.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f), new Vector2(-1f, 0f), new Vector2(7f, 0f));
            sbObj.GetComponent<Image>().color = new Color(0.24f, 0.20f, 0.16f, 0.14f);

            GameObject slideObj = new GameObject("SlidingArea", typeof(RectTransform));
            slideObj.transform.SetParent(sbObj.transform, false);
            RectTransform slideRt = slideObj.GetComponent<RectTransform>();
            slideRt.anchorMin = Vector2.zero;
            slideRt.anchorMax = Vector2.one;
            slideRt.offsetMin = new Vector2(1f, 2f);
            slideRt.offsetMax = new Vector2(-1f, -2f);

            GameObject handleObj = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handleObj.transform.SetParent(slideObj.transform, false);
            RectTransform handleRt = handleObj.GetComponent<RectTransform>();
            handleRt.anchorMin = Vector2.zero;
            handleRt.anchorMax = Vector2.one;
            handleRt.offsetMin = Vector2.zero;
            handleRt.offsetMax = Vector2.zero;
            Image handleImg = handleObj.GetComponent<Image>();
            handleImg.color = new Color(0.28f, 0.21f, 0.15f, 0.60f);

            Scrollbar sb = sbObj.GetComponent<Scrollbar>();
            sb.direction = Scrollbar.Direction.BottomToTop;
            sb.handleRect = handleRt;
            sb.targetGraphic = handleImg;
            Navigation sbNav = sb.navigation;
            sbNav.mode = Navigation.Mode.None;
            sb.navigation = sbNav;

            infoScrollRect = scrollObj.GetComponent<ScrollRect>();
            infoScrollRect.viewport = viewportRt;
            infoScrollRect.content = scrollContentRt;
            infoScrollRect.horizontal = false;
            infoScrollRect.vertical = true;
            infoScrollRect.movementType = ScrollRect.MovementType.Clamped;
            infoScrollRect.inertia = true;
            infoScrollRect.scrollSensitivity = 18f;
            infoScrollRect.verticalScrollbar = sb;
            infoScrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

            // 1. 이력서 기재 내용 박스
            GameObject resumeBox = CreateRuntimeBox("ResumeInfoBox", scrollContentObj.transform, boxBg);
            ConfigureAutoHeightContainer(resumeBox, 12, 12, 9, 9);
            resumeInfoBodyText = CreateRuntimeText("ResumeInfoBodyText", resumeBox.transform, font, "", 20, FontStyle.Normal, inkPrimary, TextAnchor.UpperLeft);
            resumeInfoBodyText.lineSpacing = 1.18f;

            // 2. 당일 정산 자산 & 알바 상태 박스
            GameObject statusBox = CreateRuntimeBox("StatusAndAssetBox", scrollContentObj.transform, boxBg);
            ConfigureAutoHeightContainer(statusBox, 12, 12, 9, 9);
            statusAndAssetBodyText = CreateRuntimeText("StatusAndAssetBodyText", statusBox.transform, font, "", 20, FontStyle.Normal, inkPrimary, TextAnchor.UpperLeft);
            statusAndAssetBodyText.lineSpacing = 1.20f;

            // 3. 컨디션 권고 문구
            GameObject adviceBox = new GameObject("ConditionAdviceBox", typeof(RectTransform));
            adviceBox.transform.SetParent(scrollContentObj.transform, false);
            ConfigureAutoHeightContainer(adviceBox, 4, 4, 2, 2);
            conditionAdviceText = CreateRuntimeText("ConditionAdviceText", adviceBox.transform, font, "", 18, FontStyle.Normal, inkAccent, TextAnchor.UpperLeft);
            conditionAdviceText.lineSpacing = 1.16f;

            CreateRuntimeRule("MidSectionRule", settlementContent.transform, -465f, 1f, inkRule);

            // 4. 하단 일급 조정 선택 타이틀 & 3버튼 (내리기 / 유지 / 올리기)
            Text wageSectionTitle = CreateRuntimeText(
                "WageSectionTitle",
                settlementContent.transform,
                font,
                "내일 적용할 알바 일급 선택",
                19,
                FontStyle.Normal,
                inkPrimary,
                TextAnchor.MiddleLeft);
            SetRect(wageSectionTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -471f), new Vector2(0f, 24f));

            wageCutButton = CreateRuntimeButton("WageCutButton", settlementContent.transform, font, "내리기 (-10%)", 18, singleLineLabel: true);
            SetRect(wageCutButton.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -500f), new Vector2(169f, 46f));

            wageFreezeButton = CreateRuntimeButton("WageFreezeButton", settlementContent.transform, font, "유지 (동결)", 18, singleLineLabel: true);
            SetRect(wageFreezeButton.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -500f), new Vector2(169f, 46f));

            wageRaiseButton = CreateRuntimeButton("WageRaiseButton", settlementContent.transform, font, "올리기 (+10%)", 18, singleLineLabel: true);
            SetRect(wageRaiseButton.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(0f, -500f), new Vector2(169f, 46f));

            // 5. 선택 결과 미리보기 박스
            GameObject previewBox = CreateRuntimeBox("WagePreviewBox", settlementContent.transform, new Color(0.92f, 0.95f, 0.92f, 0.92f));
            SetRect(previewBox.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -553f), new Vector2(0f, 121f));
            wagePreviewText = CreateRuntimeText("WagePreviewText", previewBox.transform, font, "", 18, FontStyle.Normal, inkAccent, TextAnchor.MiddleCenter);
            wagePreviewText.lineSpacing = 1.24f;
            SetRect(wagePreviewText.rectTransform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-14f, -8f));

            // 6. 최하단 정산 확정 및 다음 일차 시작 버튼
            confirmNextDayButton = CreateRuntimeButton("ConfirmWageNextDayButton", settlementContent.transform, font, "일급 정산 확정  ·  2일차 영업 시작  →", 22);
            Image confirmImg = confirmNextDayButton.GetComponent<Image>();
            if (confirmImg != null) confirmImg.color = new Color(0.14f, 0.42f, 0.37f, 0.98f);
            confirmNextDayButtonLabel = confirmNextDayButton.GetComponentInChildren<Text>(true);
            if (confirmNextDayButtonLabel != null) confirmNextDayButtonLabel.color = Color.white;
            SetRect(confirmNextDayButton.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 9f), new Vector2(0f, 63f));
        }

        private static void CreateRuntimeRule(string name, Transform parent, float topOffsetY, float thickness, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            SetRect(go.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, topOffsetY), new Vector2(0f, thickness));
        }

        private static GameObject CreateRuntimeBox(string name, Transform parent, Color bgColor)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.color = bgColor;
            Outline outline = go.AddComponent<Outline>();
            outline.effectColor = new Color(0.24f, 0.22f, 0.18f, 0.35f);
            outline.effectDistance = new Vector2(1f, -1f);
            return go;
        }

        private static Text CreateRuntimeText(
            string name,
            Transform parent,
            Font font,
            string content,
            int fontSize,
            FontStyle style,
            Color color,
            TextAnchor anchor)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            Text txt = go.GetComponent<Text>();
            txt.font = font;
            txt.text = content;
            txt.fontSize = fontSize;
            txt.fontStyle = FontStyle.Normal;
            txt.color = color;
            txt.alignment = anchor;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            return txt;
        }

        private static void ConfigureAutoHeightContainer(GameObject go, int padLeft, int padRight, int padTop, int padBottom)
        {
            VerticalLayoutGroup layout = go.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(padLeft, padRight, padTop, padBottom);
            layout.spacing = 0f;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            ContentSizeFitter fitter = go.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        private static Button CreateRuntimeButton(string name, Transform parent, Font font, string label, int fontSize, bool singleLineLabel = false)
        {
            GameObject go = CreateRuntimeBox(name, parent, new Color(0.90f, 0.87f, 0.80f, 0.96f));
            Button btn = go.AddComponent<Button>();
            Text txt = CreateRuntimeText("Label", go.transform, font, label, fontSize, FontStyle.Normal, new Color(0.15f, 0.14f, 0.12f, 1f), TextAnchor.MiddleCenter);
            if (singleLineLabel)
            {
                txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            }
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            return btn;
        }

        private static void SetRect(
            RectTransform rt,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 anchoredPos,
            Vector2 sizeDelta)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = sizeDelta;
        }
    }
}
