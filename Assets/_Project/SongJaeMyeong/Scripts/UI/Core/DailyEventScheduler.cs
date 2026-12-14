using System;
using System.Collections.Generic;

namespace OpenSourceTeam6.UI.Core
{
    public sealed class DailyEventScheduler
    {
        public const float FirstMinimumSeconds = 8f;
        public const float FirstMaximumSeconds = 14f;
        public const float RepeatMinimumSeconds = 12f;
        public const float RepeatMaximumSeconds = 19f;
        private const int DayThreeCigaretteOrderLimit = 2;

        private readonly HashSet<DailyEventType> startedToday = new HashSet<DailyEventType>();
        private readonly List<DailyEventType> recurringCandidates = new List<DailyEventType>(6);
        private int cigaretteOrdersStarted;

        public void Reset()
        {
            startedToday.Clear();
            recurringCandidates.Clear();
            cigaretteOrdersStarted = 0;
        }

        public bool TryStart(
            int day,
            IReadOnlyList<DailyEventType> availableEvents,
            Func<DailyEventType, bool> tryStart,
            Func<int, int> pickIndex)
        {
            recurringCandidates.Clear();
            for (int i = 0; i < availableEvents.Count; i++)
            {
                DailyEventType candidate = availableEvents[i];
                if (!DailyEventRules.IsUnlockedOnDay(candidate, day)) continue;
                if (day == 3 && candidate == DailyEventType.CigaretteOrder &&
                    cigaretteOrdersStarted >= DayThreeCigaretteOrderLimit) continue;

                // Keep a new event eligible for priority until its spawn succeeds.
                if (DailyEventRules.GetUnlockDay(candidate) == day && !startedToday.Contains(candidate))
                {
                    if (TryStartAndRecord(candidate, tryStart)) return true;
                }
                else
                {
                    recurringCandidates.Add(candidate);
                }
            }

            while (recurringCandidates.Count > 0)
            {
                int index = pickIndex(recurringCandidates.Count);
                DailyEventType candidate = recurringCandidates[index];
                recurringCandidates.RemoveAt(index);
                if (TryStartAndRecord(candidate, tryStart)) return true;
            }

            return false;
        }

        private bool TryStartAndRecord(DailyEventType candidate, Func<DailyEventType, bool> tryStart)
        {
            if (!tryStart(candidate)) return false;
            startedToday.Add(candidate);
            if (candidate == DailyEventType.CigaretteOrder) cigaretteOrdersStarted++;
            return true;
        }
    }
}
