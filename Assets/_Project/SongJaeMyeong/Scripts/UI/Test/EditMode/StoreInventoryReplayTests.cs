using NUnit.Framework;
using OpenSourceTeam6.UI.Core;

namespace OpenSourceTeam6.UI.EditorTests
{
    public sealed class StoreInventoryReplayTests
    {
        [Test]
        public void ReopeningDayRollsBackSalesAndStockWithoutLosingEarlierActivity()
        {
            const string itemId = "water";
            var ledger = new StoreInventoryLedger(new[]
            {
                new StoreItemRecord(itemId, "물", StoreItemCategory.Drink, 1000, 4)
            });
            Assert.That(ledger.CommitPickedItemCheckout(itemId, 1, 101, "STAFF", "08:05", out _, out _), Is.True);
            ledger.RecordBonusRevenue(500);
            Assert.That(ledger.ApplyCleanlinessPenalty(200), Is.EqualTo(200));
            ledger.BeginNewDay();
            var checkpoint = ledger.Copy();

            Assert.That(ledger.CommitPickedItemCheckout(itemId, 2, 201, "PLAYER", "08:03", out _, out _), Is.True);
            ledger.RecordBonusRevenue(100);
            ledger.ApplyCleanlinessPenalty(250);

            var retry = checkpoint.Copy();
            Assert.That(retry.TodayRevenueWon, Is.Zero);
            Assert.That(retry.TodayCleanlinessPenaltyWon, Is.Zero);
            Assert.That(retry.TodayUnitsSold, Is.Zero);
            Assert.That(retry.CumulativeRevenueWon, Is.EqualTo(1300));
            Assert.That(retry.TotalUnitsSold, Is.EqualTo(2));
            Assert.That(retry.TotalCurrentStock, Is.EqualTo(3));
            Assert.That(retry.SalesLog.Count, Is.EqualTo(1));
            Assert.That(retry.SalesLog[0].CustomerId, Is.EqualTo(101));

            Assert.That(retry.CommitPickedItemCheckout(itemId, 2, 202, "STAFF", "08:02", out _, out _), Is.True);
            Assert.That(checkpoint.SalesLog.Count, Is.EqualTo(1));
            Assert.That(checkpoint.TotalCurrentStock, Is.EqualTo(3));
            Assert.That(checkpoint.CumulativeRevenueWon, Is.EqualTo(1300));
        }
    }
}
