using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenSourceTeam6.UI.Core;

namespace OpenSourceTeam6.UI.EditorTests
{
    public sealed class EconomyAndUiRulesTests
    {
        [TestCase("말을 못 알아듣는 외국인", true)]
        [TestCase("외국인이라 한국말을 잘 알아듣지 못한다.", true)]
        [TestCase("한국어가 서툰 직원", true)]
        [TestCase("특이사항: 한국어가 서툼", true)]
        [TestCase("한국말을 알아듣기 어려워한다", true)]
        [TestCase("음성 지시를 가끔 잘 못 알아들어요", true)]
        [TestCase("외국인이지만 한국어에 능숙하다", false)]
        [TestCase("외국인", false)]
        [TestCase("계산이 서툴고 말을 잘 못한다", false)]
        [TestCase(EmployeePersonaPresets.Preset1Traits, false)]
        [TestCase(null, false)]
        public void SpokenLanguageDifficulty_RequiresExplicitDifficulty(string traits, bool expected)
        {
            Assert.AreEqual(expected, EmployeePersonaPresets.HasSpokenLanguageDifficulty(traits));
        }

        [Test]
        public void StressRules_ClassifyAndEfficiency_FollowsThresholds()
        {
            Assert.AreEqual(StressBand.Stable, StressRules.Classify(0f));
            Assert.AreEqual(StressBand.Stable, StressRules.Classify(39.9f));
            Assert.AreEqual(1.0f, StressRules.GetEfficiencyMultiplier(39.9f), 0.0001f);

            Assert.AreEqual(StressBand.Complaining, StressRules.Classify(40f));
            Assert.AreEqual(StressBand.Complaining, StressRules.Classify(79.9f));
            Assert.AreEqual(0.8f, StressRules.GetEfficiencyMultiplier(60f), 0.0001f);

            Assert.AreEqual(StressBand.Angry, StressRules.Classify(80f));
            Assert.AreEqual(StressBand.Angry, StressRules.Classify(100f));
            Assert.AreEqual(0.5f, StressRules.GetEfficiencyMultiplier(95f), 0.0001f);
        }

        [Test]
        public void SettlementCalculator_BalancedWork_AchievesStableSuccessWithoutPenalty()
        {
            DaySettlementSettings settings = DaySettlementSettings.CreateDefault();
            DaySettlementInput input = new DaySettlementInput(
                dayNumber: 1,
                startingBalanceWon: 50000,
                rawCheckoutSeconds: 90f,
                rawRestockSeconds: 30f,
                effectiveCheckoutSeconds: 90f,
                effectiveRestockSeconds: 30f,
                endingStress: 52f,
                angerRefusalCount: 0);

            DaySettlementResult result = DaySettlementCalculator.Calculate(settings, input);

            Assert.IsFalse(result.RestockShortagePenaltyApplied);
            Assert.AreEqual(87000, result.FinalSalesRevenueWon);
            Assert.AreEqual(26100, result.CostOfGoodsWon);
            Assert.AreEqual(85900, result.FinalBalanceWon);
            Assert.AreEqual(DayOutcomeGrade.StableSuccess, result.OutcomeGrade);
        }

        [Test]
        public void SettlementCalculator_DemoPreset120s_AchievesStableSuccessAndReflects15sThreshold()
        {
            DaySettlementSettings demoSettings = DaySettlementSettings.CreateDemoPreset();
            // 120초 데모 중 계산 60초(60,000) + 진열 20초(13,000) = 73,000원 매출
            // 원가 30%(21,900) + 고정비(20,000) = 41,900원 비용 -> 순이익 +31,100 -> 최종 잔액 81,100원 (>= 80,000)
            DaySettlementInput input = new DaySettlementInput(
                dayNumber: 1,
                startingBalanceWon: 50000,
                rawCheckoutSeconds: 60f,
                rawRestockSeconds: 20f,
                effectiveCheckoutSeconds: 60f,
                effectiveRestockSeconds: 20f,
                endingStress: 45f,
                angerRefusalCount: 0);

            DaySettlementResult result = DaySettlementCalculator.Calculate(demoSettings, input);

            Assert.IsFalse(result.RestockShortagePenaltyApplied);
            Assert.AreEqual(15f, result.MinEffectiveRestockSeconds, 0.0001f);
            Assert.AreEqual(81100, result.FinalBalanceWon);
            Assert.AreEqual(DayOutcomeGrade.StableSuccess, result.OutcomeGrade);
        }

        [Test]
        public void SettlementCalculator_InsufficientRestock_AppliesShortagePenalty()
        {
            DaySettlementSettings settings = DaySettlementSettings.CreateDefault();
            DaySettlementInput input = new DaySettlementInput(
                dayNumber: 1,
                startingBalanceWon: 50000,
                rawCheckoutSeconds: 100f,
                rawRestockSeconds: 10f,
                effectiveCheckoutSeconds: 100f,
                effectiveRestockSeconds: 10f,
                endingStress: 40f,
                angerRefusalCount: 0);

            DaySettlementResult result = DaySettlementCalculator.Calculate(settings, input);

            Assert.IsTrue(result.RestockShortagePenaltyApplied);
            Assert.AreEqual(85000, result.GrossBaseRevenueWon);
            Assert.AreEqual(68000, result.FinalSalesRevenueWon);
            Assert.AreEqual(DayOutcomeGrade.FailedTargetShortfall, result.OutcomeGrade);
        }

        [Test]
        public void SettlementCalculator_TargetReachedWithHighAnger_ReturnsUnstableAngerSuccess()
        {
            DaySettlementSettings settings = DaySettlementSettings.CreateDefault();
            DaySettlementInput input = new DaySettlementInput(
                dayNumber: 1,
                startingBalanceWon: 50000,
                rawCheckoutSeconds: 100f,
                rawRestockSeconds: 30f,
                effectiveCheckoutSeconds: 95f,
                effectiveRestockSeconds: 30f,
                endingStress: 84f,
                angerRefusalCount: 3);

            DaySettlementResult result = DaySettlementCalculator.Calculate(settings, input);

            Assert.GreaterOrEqual(result.FinalBalanceWon, settings.TargetBalanceWon);
            Assert.AreEqual(DayOutcomeGrade.UnstableAngerSuccess, result.OutcomeGrade);
        }

        [Test]
        public void EmotionReactionRules_StressBandsAndRestIntent_FollowSpecWeights()
        {
            EmployeePersonalityProfile profile = EmployeePersonalityProfile.CreateDefault();

            EmotionReactionWeights stable = EmotionReactionRules.ComputeWeights(
                StoreCommandIntent.Checkout, stress: 25f, fatigue: 15f, profile);
            Assert.AreEqual(0f, stable.RefuseEmotion, 0.0001f);
            Assert.Greater(stable.AcceptNormal, stable.AcceptComplain);

            EmotionReactionWeights complaining = EmotionReactionRules.ComputeWeights(
                StoreCommandIntent.Checkout, stress: 60f, fatigue: 40f, profile);
            Assert.Greater(complaining.AcceptComplain, complaining.AcceptNormal);
            Assert.Greater(complaining.RefuseEmotion, 0f);

            EmotionReactionWeights angry = EmotionReactionRules.ComputeWeights(
                StoreCommandIntent.Restock, stress: 90f, fatigue: 60f, profile);
            Assert.Greater(angry.RefuseEmotion, angry.AcceptNormal);
            Assert.AreEqual(EmployeeReaction.RefuseEmotion, EmotionReactionRules.SampleReaction(angry, 0.95f));

            // 분노 상태여도 휴식(REST) 지시는 100% 정상 수락 보장
            EmotionReactionWeights restWhileAngry = EmotionReactionRules.ComputeWeights(
                StoreCommandIntent.Rest, stress: 98f, fatigue: 90f, profile);
            Assert.AreEqual(EmployeeReaction.AcceptNormal, EmotionReactionRules.SampleReaction(restWhileAngry, 0.99f));
        }

        [Test]
        public void EmotionReactionRules_ParseKoreanIntent_ClassifiesStoreCommands()
        {
            Assert.AreEqual(StoreCommandIntent.Checkout, EmotionReactionRules.ParseKoreanIntent("민수야 계산대 좀 봐줘"));
            Assert.AreEqual(StoreCommandIntent.Restock, EmotionReactionRules.ParseKoreanIntent("진열대에 물건 채워줘"));
            Assert.AreEqual(StoreCommandIntent.Rest, EmotionReactionRules.ParseKoreanIntent("힘들지 잠깐 쉬어"));
            Assert.AreEqual(StoreCommandIntent.Unsupported, EmotionReactionRules.ParseKoreanIntent("3번 테이블 서빙해줘"));
            Assert.AreEqual(StoreCommandIntent.Clarify, EmotionReactionRules.ParseKoreanIntent("저기 그거 좀 해봐"));
        }

        [Test]
        public void DaySettlementSession_SettleOnce_PreventsDuplicatePayoutAndPostSettleAccumulation()
        {
            DaySettlementSettings settings = DaySettlementSettings.CreateDefault();
            DaySettlementSession session = new DaySettlementSession(settings);

            session.RecordWorkSample(StaffWorkRole.Checkout, currentStress: 20f, deltaSeconds: 90f);
            session.RecordWorkSample(StaffWorkRole.Restock, currentStress: 20f, deltaSeconds: 30f);

            DaySettlementResult first = session.SettleOnce(endingStress: 35f);
            session.RecordWorkSample(StaffWorkRole.Checkout, currentStress: 20f, deltaSeconds: 50f);
            DaySettlementResult second = session.SettleOnce(endingStress: 10f);

            Assert.IsTrue(session.IsSettled);
            Assert.AreEqual(first.FinalBalanceWon, second.FinalBalanceWon);
            Assert.AreEqual(90f, session.EffectiveCheckoutSeconds, 0.0001f);
        }

        [Test]
        public void DaySettlementSession_NegativeOrNaNDelta_ThrowsArgumentOutOfRange()
        {
            DaySettlementSession session = new DaySettlementSession(DaySettlementSettings.CreateDefault());

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                session.RecordWorkSample(StaffWorkRole.Checkout, 20f, -1f));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                session.RecordWorkSample(StaffWorkRole.Checkout, float.NaN, 1f));
        }

        [Test]
        public void DaySettlementSession_UseActualItemSalesOnly_UsesOnlyItemSalesWithoutTimeRevenueOrRestockPenalty()
        {
            DaySettlementSettings settings = DaySettlementSettings.CreateDemoPreset();
            settings.TargetSalesRevenueWon = 10000;
            settings.UseActualItemSalesOnly = true;

            DaySettlementSession sessionShortfall = new DaySettlementSession(settings);
            sessionShortfall.RecordWorkSample(StaffWorkRole.Checkout, currentStress: 20f, deltaSeconds: 90f);
            Assert.AreEqual(0, sessionShortfall.EstimateLiveGrossSalesWon());

            DaySettlementResult shortfall = sessionShortfall.SettleOnce(endingStress: 40f, extraItemSalesRevenueWon: 4800);
            Assert.AreEqual(4800, shortfall.FinalSalesRevenueWon);
            Assert.AreEqual(0, shortfall.CheckoutRevenueWon);
            Assert.AreEqual(0, shortfall.RestockRevenueWon);
            Assert.IsFalse(shortfall.RestockShortagePenaltyApplied);
            Assert.AreEqual(1440, shortfall.CostOfGoodsWon);
            Assert.AreEqual(-16640, shortfall.NetProfitWon);
            Assert.AreEqual(33360, shortfall.FinalBalanceWon);
            Assert.AreEqual(DayOutcomeGrade.FailedTargetShortfall, shortfall.OutcomeGrade);

            DaySettlementSession sessionSuccess = new DaySettlementSession(settings);
            sessionSuccess.RecordWorkSample(StaffWorkRole.Checkout, currentStress: 20f, deltaSeconds: 90f);
            DaySettlementResult success = sessionSuccess.SettleOnce(endingStress: 40f, extraItemSalesRevenueWon: 12000);
            Assert.AreEqual(12000, success.FinalSalesRevenueWon);
            Assert.AreEqual(3600, success.CostOfGoodsWon);
            Assert.AreEqual(-11600, success.NetProfitWon);
            Assert.AreEqual(38400, success.FinalBalanceWon);
            Assert.AreEqual(DayOutcomeGrade.StableSuccess, success.OutcomeGrade);
        }

        [Test]
        public void NestedLockCounter_PartialAndDuplicateDispose_KeepsLockUntilAllReleased()
        {
            NestedLockCounter counter = new NestedLockCounter();

            IDisposable tokenA = counter.Acquire("CommandOverlay");
            IDisposable tokenB = counter.Acquire("PausePopup");

            Assert.IsTrue(counter.IsLocked);
            tokenA.Dispose();
            tokenA.Dispose();
            Assert.IsTrue(counter.IsLocked);

            tokenB.Dispose();
            Assert.IsFalse(counter.IsLocked);
        }

        [Test]
        public void StoreAudioRules_VolumeStateAndBgmResolution_FollowsScreenAndStressThresholds()
        {
            StoreAudioVolumeState vol = new StoreAudioVolumeState(0.5f, 0.8f, 0.6f, isBgmMuted: false);
            Assert.AreEqual(0.4f, vol.EffectiveBgmVolume, 0.0001f);
            Assert.AreEqual(0.3f, vol.EffectiveSfxVolume, 0.0001f);

            StoreAudioVolumeState muted = new StoreAudioVolumeState(0.5f, 0.8f, 0.6f, isBgmMuted: true);
            Assert.AreEqual(0f, muted.EffectiveBgmVolume, 0.0001f);
            Assert.AreEqual(0.3f, muted.EffectiveSfxVolume, 0.0001f);

            Assert.AreEqual(StoreBgmTrack.Lobby, StoreAudioRules.ResolveBgmForState(UiScreenMode.Lobby, 20f));
            Assert.AreEqual(StoreBgmTrack.DayNormal, StoreAudioRules.ResolveBgmForState(UiScreenMode.InGame, 79.9f));
            Assert.AreEqual(StoreBgmTrack.DayCrisis, StoreAudioRules.ResolveBgmForState(UiScreenMode.InGame, 80f));
            Assert.AreEqual(StoreBgmTrack.SettlementOrEnding, StoreAudioRules.ResolveBgmForState(UiScreenMode.Settlement, 90f));
        }

        [Test]
        public void StoreAudioRules_VoiceAndFeedbackSfxResolution_MapsCorrectClips()
        {
            Assert.IsTrue(StoreAudioRules.TryResolveVoiceStageSfx(
                VoiceProcessStage.Idle, VoiceProcessStage.Listening, out StoreSfxId startSfx));
            Assert.AreEqual(StoreSfxId.MicRecordStart, startSfx);

            Assert.IsTrue(StoreAudioRules.TryResolveVoiceStageSfx(
                VoiceProcessStage.Listening, VoiceProcessStage.Processing, out StoreSfxId stopSfx));
            Assert.AreEqual(StoreSfxId.MicRecordStop, stopSfx);

            Assert.IsFalse(StoreAudioRules.TryResolveVoiceStageSfx(
                VoiceProcessStage.Processing, VoiceProcessStage.Completed, out _));

            Assert.IsTrue(StoreAudioRules.TryResolveFeedbackSfx(CommandFeedbackKind.Accepted, out StoreSfxId acc));
            Assert.AreEqual(StoreSfxId.ReactionAccept, acc);

            Assert.IsTrue(StoreAudioRules.TryResolveFeedbackSfx(CommandFeedbackKind.RefusedByEmotion, out StoreSfxId refSfx));
            Assert.AreEqual(StoreSfxId.ReactionRefuseOrCrisis, refSfx);

            Assert.AreEqual(StoreSfxId.ReactionComplain, StoreAudioRules.ResolveReactionSfx(EmployeeReaction.AcceptComplain));
        }

        [Test]
        public void EmployeePersonaPresets_Preset1RandomAnd50CharClamp_FollowSpec()
        {
            EmployeePersonaSetupData preset1 = EmployeePersonaPresets.CreatePreset1();
            Assert.AreEqual("김민수", preset1.EmployeeName);
            Assert.LessOrEqual(preset1.PersonalityTraits.Length, EmployeePersonaPresets.MaxTraitLength);
            Assert.AreEqual(10030, preset1.HourlyWageWon);

            Assert.AreEqual("(0/50)", EmployeePersonaPresets.FormatTraitLengthCounter(string.Empty));
            string over50 = new string('가', 65);
            string clamped = EmployeePersonaPresets.ClampTraitInput(over50);
            Assert.AreEqual(50, clamped.Length);
            Assert.AreEqual("(50/50)", EmployeePersonaPresets.FormatTraitLengthCounter(over50));

            for (int i = 0; i < EmployeePersonaPresets.RandomPoolCount; i++)
            {
                EmployeePersonaSetupData candidate = EmployeePersonaPresets.GetRandomCandidate(i);
                Assert.IsFalse(string.IsNullOrWhiteSpace(candidate.EmployeeName));
                Assert.IsFalse(string.IsNullOrWhiteSpace(candidate.PersonalityTraits));
                Assert.LessOrEqual(candidate.PersonalityTraits.Length, EmployeePersonaPresets.MaxTraitLength);
            }
        }

        [Test]
        public void PersonaStressAndReactionRules_PresetsAndToneMultipliers_FollowPrototypeSpec()
        {
            EmployeePersonaSetupData p1 = EmployeePersonaPresets.CreatePreset1();
            EmployeePersonaSetupData p2 = EmployeePersonaPresets.CreatePreset2();
            EmployeePersonaSetupData p3 = EmployeePersonaPresets.CreatePreset3();

            Assert.AreEqual(PersonaArchetype.DiligentStandard, p1.Profile.Archetype);
            Assert.AreEqual(PersonaArchetype.LazyComplainer, p2.Profile.Archetype);
            Assert.AreEqual(PersonaArchetype.FragileTimid, p3.Profile.Archetype);

            // 1. 자유 입력 키워드 매핑 검증
            EmployeePersonalityProfile inferredLazy = EmployeePersonaPresets.InferProfileFromTraits("일하기 귀찮아하고 한숨을 자주 쉰다");
            Assert.AreEqual(PersonaArchetype.LazyComplainer, inferredLazy.Archetype);

            EmployeePersonalityProfile inferredTimid = EmployeePersonaPresets.InferProfileFromTraits("소심하고 상처를 잘 받는 유리멘탈");
            Assert.AreEqual(PersonaArchetype.FragileTimid, inferredTimid.Archetype);

            // 2. 김민수(프리셋 1)는 작업 중 업무 강제 전환 시 페널티가 기본(12)보다 1.6배(+19.2) 적용
            float switchDeltaP1 = StressRules.EvaluateCommandStressDelta(
                StoreCommandIntent.Restock,
                UtteranceTone.Neutral,
                StaffWorkRole.Checkout,
                StaffWorkRole.Restock,
                p1.Profile);
            Assert.AreEqual(19.2f, switchDeltaP1, 0.01f);

            // 3. 최소심(프리셋 3)은 강압적 말투(+18 * 1.7 = +30.6) 및 칭찬 말투(-8 * 1.6 = -12.8)에 민감하게 반응
            Assert.AreEqual(UtteranceTone.HarshOrNagging, EmotionReactionRules.ParseKoreanTone("빨리 계산대 안 가?!"));
            float harshDeltaP3 = StressRules.EvaluateCommandStressDelta(
                StoreCommandIntent.Checkout,
                UtteranceTone.HarshOrNagging,
                StaffWorkRole.Idle,
                StaffWorkRole.Checkout,
                p3.Profile);
            Assert.AreEqual(30.6f, harshDeltaP3, 0.01f);

            Assert.AreEqual(35f, StressRules.InsultBasePenalty, 0.01f);
            Assert.AreEqual(17f, StressRules.EvaluateInsultExtraStressDelta(EmployeePersonalityProfile.CreateDefault()), 0.01f);
            Assert.AreEqual(28.9f, StressRules.EvaluateInsultExtraStressDelta(p3.Profile), 0.01f);

            Assert.AreEqual(UtteranceTone.PoliteOrPraise, EmotionReactionRules.ParseKoreanTone("고마워 계산대 좀 부탁할게"));
            float praiseDeltaP3 = StressRules.EvaluateCommandStressDelta(
                StoreCommandIntent.Checkout,
                UtteranceTone.PoliteOrPraise,
                StaffWorkRole.Idle,
                StaffWorkRole.Checkout,
                p3.Profile);
            Assert.AreEqual(-12.8f, praiseDeltaP3, 0.01f);

            // 4. 박태만(프리셋 2)은 정산 시 시급 인상(-25 * 1.5 = -37.5) / 삭감(+25 * 1.5 = +37.5)에 더 크게 반응
            Assert.AreEqual(-37.5f, StressRules.EvaluateWageAdjustmentStressDelta(WageAdjustmentOption.Raise, p2.Profile), 0.01f);
            Assert.AreEqual(37.5f, StressRules.EvaluateWageAdjustmentStressDelta(WageAdjustmentOption.Cut, p2.Profile), 0.01f);

            // 5. 과부하 구간(70~89)에서 실수(Mistake) 가중치 존재 검증
            EmotionReactionWeights overloadWeights = EmotionReactionRules.ComputeWeights(
                StoreCommandIntent.Checkout, stress: 75f, fatigue: 50f, p3.Profile);
            Assert.Greater(overloadWeights.Mistake, 20f);
        }

        [Test]
        public void StoreEndingRules_FourEndingsAndPersonaNarrative_FollowSpec()
        {
            EmployeePersonaSetupData p1 = EmployeePersonaPresets.CreatePreset1();
            EmployeePersonaSetupData p2 = EmployeePersonaPresets.CreatePreset2();
            EmployeePersonaSetupData p3 = EmployeePersonaPresets.CreatePreset3();

            // 1. 노말엔딩 1: 목표 달성 + 스트레스 완화 (< 60)
            StoreEndingType e1 = StoreEndingRules.EvaluateEnding(
                finalBalanceWon: 85000, targetBalanceWon: 80000, endingStress: 32f, angerRefusalCount: 0);
            Assert.AreEqual(StoreEndingType.NormalEnding1_SuccessLowStress, e1);
            StoreEndingReport r1 = StoreEndingRules.BuildReport(e1, p1, 32f, 85000, 80000);
            StringAssert.Contains("노말엔딩 1", r1.HeaderTitle);
            StringAssert.Contains("김민수", r1.NarrativeBodyText);
            StringAssert.Contains("32/100", r1.NarrativeBodyText);

            // 2. 노말엔딩 2: 목표 달성 + 스트레스 악화 (>= 60)
            StoreEndingType e2 = StoreEndingRules.EvaluateEnding(
                finalBalanceWon: 82000, targetBalanceWon: 80000, endingStress: 84f, angerRefusalCount: 2);
            Assert.AreEqual(StoreEndingType.NormalEnding2_SuccessHighStress, e2);
            StoreEndingReport r2 = StoreEndingRules.BuildReport(e2, p2, 84f, 82000, 80000);
            StringAssert.Contains("노말엔딩 2", r2.HeaderTitle);
            StringAssert.Contains("박태만", r2.NarrativeBodyText);
            StringAssert.Contains("84/100", r2.NarrativeBodyText);

            // 3. 실패 엔딩 1: 일차 목표 금액 미달
            StoreEndingType e3 = StoreEndingRules.EvaluateEnding(
                finalBalanceWon: 64000, targetBalanceWon: 80000, endingStress: 45f, angerRefusalCount: 0);
            Assert.AreEqual(StoreEndingType.BadEnding1_TargetShortfall, e3);
            StoreEndingReport r3 = StoreEndingRules.BuildReport(e3, p3, 45f, 64000, 80000);
            StringAssert.Contains("실패 엔딩 1", r3.HeaderTitle);
            StringAssert.Contains("최소심", r3.NarrativeBodyText);

            // 4. 실패 엔딩 2: 알바 스트레스 100 초과 (최우선 판정)
            StoreEndingType e4 = StoreEndingRules.EvaluateEnding(
                finalBalanceWon: 90000, targetBalanceWon: 80000, endingStress: 100f, angerRefusalCount: 3);
            Assert.AreEqual(StoreEndingType.BadEnding2_StressOverflow, e4);
            StoreEndingReport r4 = StoreEndingRules.BuildReport(e4, p3, 100f, 90000, 80000);
            StringAssert.Contains("실패 엔딩 2", r4.HeaderTitle);
            StringAssert.Contains("100/100", r4.NarrativeBodyText);
        }

        [Test]
        public void StoreDayTimeRules_ProgressAndDayNightTransition_MatchesTimeSystemSpec()
        {
            // 1. 시작 시점(남은 시간 120/120 -> 진행률 0.0 -> 08:00 낮)
            float pStart = StoreDayTimeRules.ComputeDayProgress(120f, 120f);
            Assert.AreEqual(0f, pStart, 0.0001f);
            float hStart = StoreDayTimeRules.ComputeGameHour(pStart);
            Assert.AreEqual(8f, hStart, 0.0001f);
            Assert.AreEqual(StoreTimeOfDayPhase.Day, StoreDayTimeRules.ClassifyPhase(hStart));
            Assert.IsFalse(StoreDayTimeRules.IsNightTime(hStart));
            Assert.AreEqual("08:00 (낮)  ·  남은 02:00", StoreDayTimeRules.FormatHudClockAndTimer(120f, 120f));

            // 2. 노을·일몰 구간(18:30 -> 진행률 10.5/24 = 0.4375 -> 남은 시간 67.5초)
            float pSunset = StoreDayTimeRules.ComputeDayProgress(67.5f, 120f);
            float hSunset = StoreDayTimeRules.ComputeGameHour(pSunset);
            Assert.AreEqual(18.5f, hSunset, 0.001f);
            Assert.AreEqual(StoreTimeOfDayPhase.Sunset, StoreDayTimeRules.ClassifyPhase(hSunset));
            Assert.IsTrue(StoreDayTimeRules.IsNightTime(hSunset));
            StringAssert.Contains("18:30 (노을)", StoreDayTimeRules.FormatHudClockAndTimer(67.5f, 120f));

            // 3. 야간 구간(남은 시간 60/120 -> 진행률 0.5 -> 20:00 밤)
            float pNight = StoreDayTimeRules.ComputeDayProgress(60f, 120f);
            float hNight = StoreDayTimeRules.ComputeGameHour(pNight);
            Assert.AreEqual(20f, hNight, 0.001f);
            Assert.AreEqual(StoreTimeOfDayPhase.Night, StoreDayTimeRules.ClassifyPhase(hNight));
            Assert.IsTrue(StoreDayTimeRules.IsNightTime(hNight));
            Assert.AreEqual("20:00 (밤)  ·  남은 01:00", StoreDayTimeRules.FormatHudClockAndTimer(60f, 120f));

            // 4. 새벽 일출 구간(06:00 -> 진행률 22/24 -> 남은 시간 10초)
            float pDawn = StoreDayTimeRules.ComputeDayProgress(10f, 120f);
            float hDawn = StoreDayTimeRules.ComputeGameHour(pDawn);
            Assert.AreEqual(6f, hDawn, 0.01f);
            Assert.AreEqual(StoreTimeOfDayPhase.Dawn, StoreDayTimeRules.ClassifyPhase(hDawn));

            // 5. 1일차는 맑은 낮·밤 유지, 2·3일차 비 날씨 이벤트 옵션 검증
            Assert.IsFalse(StoreDayTimeRules.ShouldRainForDay(1, enableDay2Or3RainEvent: false));
            Assert.IsFalse(StoreDayTimeRules.ShouldRainForDay(1, enableDay2Or3RainEvent: true));
            Assert.IsFalse(StoreDayTimeRules.ShouldRainForDay(2, enableDay2Or3RainEvent: false));
            Assert.IsTrue(StoreDayTimeRules.ShouldRainForDay(2, enableDay2Or3RainEvent: true));
            Assert.IsTrue(StoreDayTimeRules.ShouldRainForDay(3, enableDay2Or3RainEvent: true));
        }

        [Test]
        public void StoreInventoryLedger_CleanlinessPenalty_DeductsRevenueAndResetsNextDay()
        {
            StoreInventoryLedger ledger = new StoreInventoryLedger();
            string anyItemId = ledger.Items[0].ItemId;
            int price = ledger.Items[0].UnitPriceWon;

            Assert.IsTrue(ledger.TrySellItem(anyItemId, 1, out int soldWon));
            Assert.AreEqual(price, ledger.TodayRevenueWon);

            int expectedDeduct = Math.Min(soldWon, 500);
            int actualDeducted = ledger.ApplyCleanlinessPenalty(500);
            Assert.AreEqual(expectedDeduct, actualDeducted);
            Assert.AreEqual(500, ledger.TodayCleanlinessPenaltyWon);
            Assert.AreEqual(Math.Max(0, soldWon - 500), ledger.TodayRevenueWon);
            Assert.AreEqual(Math.Max(0, soldWon - 500), ledger.CumulativeRevenueWon);

            ledger.BeginNewDay();
            Assert.AreEqual(0, ledger.TodayRevenueWon);
            Assert.AreEqual(0, ledger.TodayCleanlinessPenaltyWon);
        }

        [Test]
        public void DailyEventRules_CumulativeUnlocksAuditorPressureAndArsonistEnding_MatchSpec()
        {
            Assert.IsFalse(DailyEventRules.IsUnlockedOnDay(DailyEventType.FloorSpill, 1));
            Assert.IsTrue(DailyEventRules.IsUnlockedOnDay(DailyEventType.FloorSpill, 2));
            Assert.IsTrue(DailyEventRules.IsUnlockedOnDay(DailyEventType.CigaretteOrder, 3));
            Assert.IsFalse(DailyEventRules.IsUnlockedOnDay(DailyEventType.DiningTrash, 3));
            Assert.IsTrue(DailyEventRules.IsUnlockedOnDay(DailyEventType.DiningTrash, 4));
            Assert.IsTrue(DailyEventRules.IsUnlockedOnDay(DailyEventType.MessyShelf, 4));
            Assert.IsTrue(DailyEventRules.IsUnlockedOnDay(DailyEventType.RainFlooding, 5));
            Assert.IsTrue(DailyEventRules.IsUnlockedOnDay(DailyEventType.Shoplifter, 6));
            Assert.IsTrue(DailyEventRules.IsUnlockedOnDay(DailyEventType.Arsonist, 6));
            Assert.IsFalse(DailyEventRules.IsUnlockedOnDay(DailyEventType.HqAuditor, 6));
            Assert.IsTrue(DailyEventRules.IsUnlockedOnDay(DailyEventType.HqAuditor, 7));

            // 7일차 누적(+α): 2~6일차 모든 이벤트 동시 해금
            Assert.IsTrue(DailyEventRules.IsUnlockedOnDay(DailyEventType.FloorSpill, 7));
            Assert.IsTrue(DailyEventRules.IsUnlockedOnDay(DailyEventType.CigaretteOrder, 7));
            Assert.IsTrue(DailyEventRules.IsUnlockedOnDay(DailyEventType.RainFlooding, 7));
            Assert.IsTrue(DailyEventRules.IsUnlockedOnDay(DailyEventType.Arsonist, 7));

            // 감사관 압박 배율: 제한시간 단축, 패널티 증가
            Assert.Less(DailyEventRules.ComputeEffectiveTimeLimitSeconds(15f, auditorActive: true), 15f);
            Assert.Greater(DailyEventRules.ComputeEffectivePenaltyWon(1000, auditorActive: true), 1000);

            // 6일차 방화범 엔딩 보고서 검증
            StoreEndingReport arsonReport = StoreEndingRules.BuildReport(
                StoreEndingType.BadEnding3_Arsonist,
                EmployeePersonaPresets.CreatePreset1(),
                endingStress: 40f,
                finalBalanceWon: 12000,
                targetBalanceWon: 60000,
                isSalesTarget: true);
            Assert.AreEqual(StoreEndingType.BadEnding3_Arsonist, arsonReport.EndingType);
            StringAssert.Contains("방화범 엔딩", arsonReport.HeaderTitle);
            StringAssert.Contains("전화기", arsonReport.NarrativeBodyText);
        }

        [Test]
        public void UnifiedCumulativePreset_ZeroCogsDailyWageAndNegativeCarryOver_MatchSpec()
        {
            // 기본 일급 15,000원 및 시급 인상(+10%)/삭감(-10%) 양방향 비례 반영 검증
            Assert.AreEqual(15000, EmployeePersonaPresets.ComputeDailyOperatingCostWon(EmployeePersonaPresets.DefaultHourlyWageWon));
            Assert.AreEqual(13500, EmployeePersonaPresets.ComputeDailyOperatingCostWon(9000));
            Assert.AreEqual(16500, EmployeePersonaPresets.ComputeDailyOperatingCostWon(11000));

            // 1~7일차 목표 재화 테이블 검증
            int[] expectedTargets = { 12000, 20000, 38000, 56000, 74000, 92000, 110000 };
            for (int day = 1; day <= expectedTargets.Length; day++)
            {
                Assert.AreEqual(expectedTargets[day - 1], DaySettlementSettings.ResolveCumulativeTargetBalanceForDay(day));
            }

            // 1일차: 0원 시작, 13,000원 판매 → 원가 0원, 일급 차감 전 13,000원 >= 12,000원 통과
            DaySettlementSettings settings = DaySettlementSettings.CreateUnifiedCumulativePreset();
            DaySettlementSession session = new DaySettlementSession(settings);
            DaySettlementResult day1 = session.SettleOnce(endingStress: 30f, extraItemSalesRevenueWon: 13000);
            Assert.IsFalse(day1.UsesSalesRevenueTarget);
            Assert.AreEqual(0, day1.CostOfGoodsWon);
            Assert.AreEqual(0, day1.FixedOperatingCostWon);
            Assert.AreEqual(13000, day1.FinalBalanceWon);
            Assert.AreEqual(DayOutcomeGrade.StableSuccess, day1.OutcomeGrade);

            // 알바 정산: 일급 인상(16,500원) 차감 → -3,500원 적자 이월 허용
            int carryToDay2 = day1.FinalBalanceWon - EmployeePersonaPresets.ComputeDailyOperatingCostWon(11000);
            Assert.AreEqual(-3500, carryToDay2);

            // 2일차: -3,500원 적자 시작, 28,000원 판매 → 24,500원 >= 20,000원 통과
            session.SetTargetBalanceWon(DaySettlementSettings.ResolveCumulativeTargetBalanceForDay(2));
            session.Reset(2, carryToDay2);
            DaySettlementResult day2 = session.SettleOnce(endingStress: 35f, extraItemSalesRevenueWon: 28000);
            Assert.AreEqual(-3500, day2.StartingBalanceWon);
            Assert.AreEqual(24500, day2.FinalBalanceWon);
            Assert.AreEqual(DayOutcomeGrade.StableSuccess, day2.OutcomeGrade);

            // 4일차: 21,000원 이월 + 35,000원 매출 = 56,000원으로 일차 통과.
            session.SetTargetBalanceWon(DaySettlementSettings.ResolveCumulativeTargetBalanceForDay(4));
            session.Reset(4, 21000);
            DaySettlementResult day4 = session.SettleOnce(endingStress: 35f, extraItemSalesRevenueWon: 35000);
            Assert.AreEqual(56000, day4.EffectiveTargetWon);
            Assert.AreEqual(56000, day4.FinalBalanceWon);
            Assert.AreEqual(DayOutcomeGrade.StableSuccess, day4.OutcomeGrade);

            session.Reset(4, 21000);
            DaySettlementResult day4Shortfall = session.SettleOnce(endingStress: 35f, extraItemSalesRevenueWon: 34999);
            Assert.AreEqual(DayOutcomeGrade.FailedTargetShortfall, day4Shortfall.OutcomeGrade);
        }

        [Test]
        public void StoreEndingRules_SevenDayAverageClosingStress_DeterminesNormalEndingBranch()
        {
            EmployeePersonaSetupData p1 = EmployeePersonaPresets.CreatePreset1();

            // 1. 7일차 당일 마감 스트레스가 75여도 1~7일 마감 평균이 47 (< 60)이면 노말엔딩 1
            var lowAvgHistory = new Dictionary<int, float>
            {
                { 1, 30f },
                { 2, 40f },
                { 3, 45f },
                { 4, 50f },
                { 5, 40f },
                { 6, 49f },
                { 7, 75f }
            };
            float lowAvg = StoreEndingRules.ComputeAverageClosingStress(lowAvgHistory, fallbackStress: 75f);
            Assert.AreEqual(47f, lowAvg, 0.001f);

            DaySettlementSettings settings = DaySettlementSettings.CreateUnifiedCumulativePreset();
            DaySettlementSession session = new DaySettlementSession(settings);
            session.SetTargetBalanceWon(DaySettlementSettings.ResolveCumulativeTargetBalanceForDay(7));
            session.Reset(7, 130000);
            DaySettlementResult day7LowAvg = session.SettleOnce(endingStress: 75f, extraItemSalesRevenueWon: 35000);

            StoreEndingReport reportLow = StoreEndingRules.EvaluateAndBuildReport(
                day7LowAvg,
                p1,
                averageClosingStress: lowAvg,
                recordedStressDayCount: lowAvgHistory.Count);
            Assert.AreEqual(StoreEndingType.NormalEnding1_SuccessLowStress, reportLow.EndingType);
            StringAssert.Contains("7일 마감 평균 스트레스: 47 / 100", reportLow.PersonaSummaryLine);
            StringAssert.Contains("7일 마감 시점 평균 스트레스 60 미만 유지", reportLow.ConditionSummary);
            StringAssert.Contains("47/100", reportLow.NarrativeBodyText);

            // 2. 7일차 당일 마감 스트레스가 40이어도 1~7일 마감 평균이 60 (>= 60)이면 노말엔딩 2
            var highAvgHistory = new Dictionary<int, float>
            {
                { 1, 65f },
                { 2, 70f },
                { 3, 65f },
                { 4, 60f },
                { 5, 60f },
                { 6, 60f },
                { 7, 40f }
            };
            float highAvg = StoreEndingRules.ComputeAverageClosingStress(highAvgHistory, fallbackStress: 40f);
            Assert.AreEqual(60f, highAvg, 0.001f);

            StoreEndingType highAvgEnding = StoreEndingRules.EvaluateEnding(
                finalBalanceWon: 140000,
                targetBalanceWon: 135000,
                endingStress: 40f,
                angerRefusalCount: 0,
                averageClosingStress: highAvg);
            Assert.AreEqual(StoreEndingType.NormalEnding2_SuccessHighStress, highAvgEnding);

            // 3. 평균이 60 미만이어도 당일 스트레스가 100에 도달하면 즉시 실패 엔딩 2 (최종 스트레스 기준 보고)
            session.Reset(7, 130000);
            DaySettlementResult day7Overflow = session.SettleOnce(endingStress: 100f, extraItemSalesRevenueWon: 35000);
            StoreEndingReport reportOverflow = StoreEndingRules.EvaluateAndBuildReport(
                day7Overflow,
                p1,
                averageClosingStress: lowAvg,
                recordedStressDayCount: 7);
            Assert.AreEqual(StoreEndingType.BadEnding2_StressOverflow, reportOverflow.EndingType);
            StringAssert.Contains("최종 스트레스 지수: 100 / 100", reportOverflow.PersonaSummaryLine);

            // 4. 평균이 60 미만이어도 목표 재화 미달이면 즉시 실패 엔딩 1
            StoreEndingType shortfallEnding = StoreEndingRules.EvaluateEnding(
                finalBalanceWon: 120000,
                targetBalanceWon: 135000,
                endingStress: 30f,
                angerRefusalCount: 0,
                averageClosingStress: lowAvg);
            Assert.AreEqual(StoreEndingType.BadEnding1_TargetShortfall, shortfallEnding);
        }
    }
}
