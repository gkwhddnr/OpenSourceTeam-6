using System;

namespace OpenSourceTeam6.UI.Core
{
    /// <summary>
    /// 2~7일차 누적(+α) 일차별 매장 이벤트 종류.
    /// </summary>
    public enum DailyEventType
    {
        FloorSpill = 0,       // 2일차: 바닥 오염 / 청소
        CigaretteOrder = 1,   // 3일차: 담배 지정 판매
        DiningTrash = 2,      // 4일차: 취식 쓰레기 정리
        MessyShelf = 3,       // 4일차: 진상 손님 #1 (매대 어지럽히기)
        RainFlooding = 4,     // 5일차: 랜덤 폭우 & 바닥 침수/배수구
        Shoplifter = 5,       // 6일차: 도둑 손님 검거
        Arsonist = 6,         // 6일차: 방화범 침입 & 전화 경찰 신고
        HqAuditor = 7         // 7일차: 본사 감사관 (기존 이벤트 제한시간 단축 & 패널티 강화)
    }

    /// <summary>
    /// 일차별 이벤트 해금(+α 누적) 규칙 및 7일차 본사 감사관 압박 배율 계산.
    /// UnityEngine 비의존 순수 로직으로 EditMode 테스트 가능.
    /// </summary>
    public static class DailyEventRules
    {
        public const int MaxCampaignDays = 7;
        public const float AuditorTimeLimitScale = 0.60f;
        public const float AuditorPenaltyMultiplier = 1.50f;
        public const float AuditorFloodRiseMultiplier = 1.40f;
        public const float MinEffectiveTimeLimitSeconds = 4.0f;

        public static int ClampDay(int dayNumber)
        {
            if (dayNumber < 1) return 1;
            if (dayNumber > MaxCampaignDays) return MaxCampaignDays;
            return dayNumber;
        }

        public static int GetUnlockDay(DailyEventType eventType)
        {
            switch (eventType)
            {
                case DailyEventType.FloorSpill:
                    return 2;
                case DailyEventType.CigaretteOrder:
                    return 3;
                case DailyEventType.DiningTrash:
                case DailyEventType.MessyShelf:
                    return 4;
                case DailyEventType.RainFlooding:
                    return 5;
                case DailyEventType.Shoplifter:
                case DailyEventType.Arsonist:
                    return 6;
                case DailyEventType.HqAuditor:
                    return 7;
                default:
                    return 1;
            }
        }

        public static bool IsUnlockedOnDay(DailyEventType eventType, int dayNumber)
        {
            return ClampDay(dayNumber) >= GetUnlockDay(eventType);
        }

        public static string GetDisplayName(DailyEventType eventType)
        {
            switch (eventType)
            {
                case DailyEventType.FloorSpill:
                    return "바닥 오염(청소)";
                case DailyEventType.CigaretteOrder:
                    return "담배 지정 판매";
                case DailyEventType.DiningTrash:
                    return "취식 쓰레기";
                case DailyEventType.MessyShelf:
                    return "진상(매대 난장판)";
                case DailyEventType.RainFlooding:
                    return "폭우·침수(배수구)";
                case DailyEventType.Shoplifter:
                    return "도둑 검거";
                case DailyEventType.Arsonist:
                    return "방화범(전화신고)";
                case DailyEventType.HqAuditor:
                    return "본사 감사관";
                default:
                    return eventType.ToString();
            }
        }

        public static string BuildDayFeatureSummary(int dayNumber)
        {
            int day = ClampDay(dayNumber);
            switch (day)
            {
                case 1:
                    return "1일차: 기본 운영 (결제·진열·음성 지시)";
                case 2:
                    return "2일차: +바닥 청소";
                case 3:
                    return "3일차: +담배 판매 (누적: 청소)";
                case 4:
                    return "4일차: +취식 쓰레기·매대 진상 (누적: 2~3일)";
                case 5:
                    return "5일차: +폭우·침수 배수구 (누적: 2~4일)";
                case 6:
                    return "6일차: +도둑·방화범 (누적: 2~5일)";
                default:
                    return "7일차: +본사 감사관 압박 (2~6일 전체 누적)";
            }
        }

        public static float GetTimeLimitScale(bool auditorActive)
        {
            return auditorActive ? AuditorTimeLimitScale : 1.0f;
        }

        public static float GetPenaltyMultiplier(bool auditorActive)
        {
            return auditorActive ? AuditorPenaltyMultiplier : 1.0f;
        }

        public static float ComputeEffectiveTimeLimitSeconds(float baseSeconds, bool auditorActive)
        {
            float safeBase = Math.Max(1.0f, baseSeconds);
            return Math.Max(MinEffectiveTimeLimitSeconds, safeBase * GetTimeLimitScale(auditorActive));
        }

        public static int ComputeEffectivePenaltyWon(int basePenaltyWon, bool auditorActive)
        {
            if (basePenaltyWon <= 0) return 0;
            return Math.Max(100, (int)Math.Round(basePenaltyWon * GetPenaltyMultiplier(auditorActive), MidpointRounding.AwayFromZero));
        }
    }
}
