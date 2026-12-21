using System;
using System.Collections.Generic;

namespace EmployeeVoice
{
    internal enum VisitReply { None, Directions, Unavailable, TimedOut }

    internal sealed class StoreVisitReviews
    {
        private sealed class Visit
        {
            public readonly int GroupSize;
            public readonly float? ArrivalDirt;
            public string AcquiredTag;
            public float? CheckoutSeconds;
            public bool Purchased;

            public double ReviewWeight => 1d + 0.5d * (GroupSize - 1);

            public Visit(int groupSize, float? arrivalDirt)
            {
                GroupSize = Math.Clamp(groupSize, 1, 4);
                ArrivalDirt = arrivalDirt;
            }
        }

        private readonly Dictionary<int, Visit> openVisits = new();
        private readonly HashSet<int> finishedVisits = new();
        private int day;
        private bool closed;
        private double weightedScoreTotal;
        private double reviewWeightTotal;
        private double checkoutLoss, productLoss, replyLoss, cleanlinessLoss;
        private double eventPenaltyTotal;
        private int eventPenaltyCount;
        private readonly Dictionary<string, double> eventPenaltyByReason = new();

        public int ReviewCount { get; private set; }
        public int GroupReviewCount { get; private set; }
        public double Average => reviewWeightTotal == 0d ? 0d : weightedScoreTotal / reviewWeightTotal;
        public double EffectiveAverage => ReviewCount == 0 ? 0d : Math.Clamp(Average - eventPenaltyTotal, 0d, 100d);
        public int EventPenaltyCount => eventPenaltyCount;
        public double EventPenaltyTotal => eventPenaltyTotal;
        public double Reputation { get; private set; } = 70d;
        public float ArrivalIntervalFactor => Reputation >= 80d ? 0.8f : Reputation >= 60d ? 1f : 1.25f;

        public void BeginDay(int nextDay)
        {
            if (nextDay != 1 && nextDay == day) return;
            if (nextDay == 1) Reputation = 70d;
            ResetDailyReviews(nextDay);
        }

        public void RestartDay(int nextDay, double startingReputation)
        {
            Reputation = Math.Clamp(startingReputation, 0d, 100d);
            ResetDailyReviews(nextDay);
        }

        private void ResetDailyReviews(int nextDay)
        {
            day = nextDay;
            closed = false;
            openVisits.Clear();
            finishedVisits.Clear();
            weightedScoreTotal = reviewWeightTotal = 0d;
            checkoutLoss = productLoss = replyLoss = cleanlinessLoss = 0d;
            eventPenaltyTotal = 0d;
            eventPenaltyCount = 0;
            eventPenaltyByReason.Clear();
            ReviewCount = GroupReviewCount = 0;
        }

        public void RecordEventPenalty(string reason, double penaltyPoints)
        {
            if (day <= 0 || closed || penaltyPoints <= 0d) return;
            string key = string.IsNullOrWhiteSpace(reason) ? "돌발 이벤트 미처리" : reason.Trim();
            eventPenaltyTotal += penaltyPoints;
            eventPenaltyCount++;
            eventPenaltyByReason.TryGetValue(key, out double prev);
            eventPenaltyByReason[key] = prev + penaltyPoints;
        }

        public void Enter(int id, float? arrivalDirt = null, int groupSize = 1)
        {
            if (day > 0 && !closed && !finishedVisits.Contains(id))
                openVisits.TryAdd(id, new Visit(groupSize, arrivalDirt));
        }

        public void Acquired(int id, string itemTag)
        {
            if (openVisits.TryGetValue(id, out var visit)) visit.AcquiredTag = itemTag;
        }

        public void Purchase(int id, string itemTag, float? checkoutSeconds)
        {
            if (!openVisits.TryGetValue(id, out var visit) || visit.Purchased) return;
            visit.AcquiredTag = itemTag;
            visit.Purchased = true;
            visit.CheckoutSeconds = checkoutSeconds;
        }

        public void Discard(int id)
        {
            if (openVisits.Remove(id)) finishedVisits.Add(id);
        }

        public bool Exit(int id, string wantedTag, bool confirmedStockout, VisitReply reply, float? departureDirt = null)
        {
            if (!openVisits.Remove(id, out var visit)) return false;
            finishedVisits.Add(id);
            double points = 0d;
            int weights = 0;
            // A party member still submits one review. Their influence increases with party size.
            double visitWeight = visit.ReviewWeight;
            if (visit.CheckoutSeconds is float seconds)
                Add(CheckoutScore(seconds), 35, visitWeight, ref points, ref weights, ref checkoutLoss);

            bool wantedItem = !string.IsNullOrEmpty(wantedTag);
            bool gotWantedItem = wantedItem && wantedTag == visit.AcquiredTag;
            if (gotWantedItem)
                Add(100d, 30, visitWeight, ref points, ref weights, ref productLoss);
            else if (wantedItem && visit.Purchased)
                Add(60d, 30, visitWeight, ref points, ref weights, ref productLoss);
            else if (confirmedStockout)
                Add(20d, 30, visitWeight, ref points, ref weights, ref productLoss);

            if (reply == VisitReply.Directions && gotWantedItem)
                Add(100d, 20, visitWeight, ref points, ref weights, ref replyLoss);
            else if (reply == VisitReply.Unavailable)
                Add(70d, 20, visitWeight, ref points, ref weights, ref replyLoss);
            else if (reply == VisitReply.TimedOut)
                Add(0d, 20, visitWeight, ref points, ref weights, ref replyLoss);

            if (weights == 0) return false;
            if (visit.ArrivalDirt is float arrival && departureDirt is float departure)
                Add(100d - (arrival + departure) / 2d, 15, visitWeight, ref points, ref weights, ref cleanlinessLoss);
            weightedScoreTotal += points / weights * visitWeight;
            reviewWeightTotal += visitWeight;
            ReviewCount++;
            if (visit.GroupSize > 1) GroupReviewCount++;
            return true;
        }

        public void CloseDay()
        {
            if (closed) return;
            closed = true;
            openVisits.Clear();
            if (ReviewCount >= 3)
            {
                double dayScore = eventPenaltyCount > 0 ? EffectiveAverage : Average;
                Reputation = Math.Clamp(0.7d * Reputation + 0.3d * dayScore, 0d, 100d);
            }
            else if (eventPenaltyCount > 0)
            {
                Reputation = Math.Clamp(Reputation - eventPenaltyTotal * 0.35d, 0d, 100d);
            }
        }

        public string TopEventPenaltyReason
        {
            get
            {
                string bestReason = "없음";
                double bestValue = 0d;
                foreach (var entry in eventPenaltyByReason)
                {
                    if (entry.Value > bestValue)
                    {
                        bestValue = entry.Value;
                        bestReason = entry.Key;
                    }
                }
                return bestReason;
            }
        }

        public string MainIssue
        {
            get
            {
                double max = Math.Max(Math.Max(checkoutLoss, productLoss), Math.Max(replyLoss, cleanlinessLoss));
                string topEventReason = null;
                double topEventPenalty = 0d;
                foreach (var entry in eventPenaltyByReason)
                {
                    if (entry.Value > topEventPenalty)
                    {
                        topEventPenalty = entry.Value;
                        topEventReason = entry.Key;
                    }
                }

                if (topEventPenalty > 0d && (max == 0d || topEventPenalty * 15d >= max))
                {
                    return topEventReason;
                }

                if (max == 0d) return "없음";
                if (max == checkoutLoss) return "결제 지연";
                if (max == productLoss) return "상품 부족";
                return max == replyLoss ? "상품 안내" : "매장 청결";
            }
        }

        public static double CheckoutScore(float seconds) =>
            100d - 80d * Math.Clamp((seconds - 6d) / 14d, 0d, 1d);

        public static float DirtScore(int spills, int trash, int messyShelves, float floodLevel01) =>
            Math.Clamp(15f * spills + 10f * trash + 10f * messyShelves + 35f * floodLevel01, 0f, 100f);

        public static bool IsStockingMistake(int stress, int fatigue, double roll)
        {
            double average = (Math.Clamp(stress, 0, 100) + Math.Clamp(fatigue, 0, 100)) / 2d;
            return roll < 0.03d + 0.09d * average / 100d;
        }

        private static void Add(double score, int weight, double visitWeight,
            ref double points, ref int weights, ref double loss)
        {
            points += score * weight;
            weights += weight;
            loss += (100d - score) * weight * visitWeight;
        }
    }
}
