using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenSourceTeam6.UI.Core;

namespace OpenSourceTeam6.UI.EditorTests
{
    public class DailyEventSchedulerTests
    {
        private static readonly DailyEventType[] AllCandidates =
        {
            DailyEventType.CigaretteOrder,
            DailyEventType.DiningTrash,
            DailyEventType.MessyShelf,
            DailyEventType.RainFlooding,
            DailyEventType.Shoplifter,
            DailyEventType.Arsonist
        };

        [Test]
        public void BlockedNewEventGetsAnotherPriorityAttempt()
        {
            var scheduler = new DailyEventScheduler();
            var attempts = new List<DailyEventType>();
            bool diningAvailable = false;

            bool TryStart(DailyEventType type)
            {
                attempts.Add(type);
                return type != DailyEventType.DiningTrash || diningAvailable;
            }

            Assert.That(scheduler.TryStart(4, AllCandidates, TryStart, _ => 0), Is.True);
            Assert.That(attempts, Is.EqualTo(new[] { DailyEventType.DiningTrash, DailyEventType.MessyShelf }));

            diningAvailable = true;
            attempts.Clear();
            Assert.That(scheduler.TryStart(4, AllCandidates, TryStart, _ => 0), Is.True);
            Assert.That(attempts, Is.EqualTo(new[] { DailyEventType.DiningTrash }));

            attempts.Clear();
            Assert.That(scheduler.TryStart(4, AllCandidates, TryStart, _ => 0), Is.True);
            Assert.That(attempts, Is.EqualTo(new[] { DailyEventType.CigaretteOrder }));
        }

        [Test]
        public void FailedRecurringSpawnDoesNotUseUpTheSlot()
        {
            var scheduler = new DailyEventScheduler();
            var attempts = new List<DailyEventType>();
            Assert.That(scheduler.TryStart(4, AllCandidates, _ => true, _ => 0), Is.True);
            Assert.That(scheduler.TryStart(4, AllCandidates, _ => true, _ => 0), Is.True);

            bool TryStart(DailyEventType type)
            {
                attempts.Add(type);
                return type == DailyEventType.DiningTrash;
            }

            Assert.That(scheduler.TryStart(4, AllCandidates, TryStart, _ => 0), Is.True);
            Assert.That(attempts, Is.EqualTo(new[] { DailyEventType.CigaretteOrder, DailyEventType.DiningTrash }));
        }

        [Test]
        public void DayThreeCapsCigaretteOrdersAndResetClearsTheCap()
        {
            var scheduler = new DailyEventScheduler();
            var started = new List<DailyEventType>();
            bool TryStart(DailyEventType type)
            {
                started.Add(type);
                return true;
            }

            for (int i = 0; i < 10; i++) scheduler.TryStart(3, AllCandidates, TryStart, _ => 0);
            Assert.That(started, Is.EqualTo(new[] { DailyEventType.CigaretteOrder, DailyEventType.CigaretteOrder }));

            scheduler.Reset();
            Assert.That(scheduler.TryStart(3, AllCandidates, TryStart, _ => 0), Is.True);
            Assert.That(started.Count, Is.EqualTo(3));
        }

        [TestCase(4, DailyEventType.DiningTrash, DailyEventType.MessyShelf)]
        [TestCase(5, DailyEventType.RainFlooding, null)]
        [TestCase(6, DailyEventType.Shoplifter, DailyEventType.Arsonist)]
        public void NewlyUnlockedEventsGetTheFirstSlotsAcrossSeeds(
            int day, DailyEventType first, DailyEventType? second)
        {
            for (int seed = 0; seed < 256; seed++)
            {
                var random = new Random(seed);
                var scheduler = new DailyEventScheduler();
                var started = new List<DailyEventType>();
                var available = new List<DailyEventType>(AllCandidates);
                float elapsed = NextDelay(DailyEventScheduler.FirstMinimumSeconds, DailyEventScheduler.FirstMaximumSeconds);
                while (elapsed < 120f)
                {
                    scheduler.TryStart(day, available, TryStart, random.Next);
                    if (started.Contains(DailyEventType.RainFlooding)) available.Remove(DailyEventType.RainFlooding);
                    elapsed += NextDelay(DailyEventScheduler.RepeatMinimumSeconds, DailyEventScheduler.RepeatMaximumSeconds);
                }

                Assert.That(started[0], Is.EqualTo(first), $"Day {day}, seed {seed}");
                if (second.HasValue)
                    Assert.That(started[1], Is.EqualTo(second.Value), $"Day {day}, seed {seed}");

                float NextDelay(float min, float max) => min + (float)random.NextDouble() * (max - min);
                bool TryStart(DailyEventType type)
                {
                    started.Add(type);
                    return true;
                }
            }
        }
    }
}
