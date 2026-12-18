using System;
using System.Collections.Generic;
using System.Linq;
using WarAndEconomy.Equipment;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the pure greedy survivors-share loot selection without a campaign, scene, or inventory.</summary>
    public class EquipmentBattleLootSelectionTests {
        /// <summary>Returns every index when the share is 100%.</summary>
        [Fact]
        public void Select_FullShare_DeliversEntirePool() {
            LootSelection result = EquipmentBattleLootSelection.Select(
                new[] { new LootCandidate(0, 100), new LootCandidate(1, 400) }, 100);
            Assert.Equal(new[] { 0, 1 }, result.Selected.OrderBy(x => x));
            Assert.Equal(500, result.SumValue);
            Assert.Equal(500, result.TargetValue);
        }

        /// <summary>Takes the most expensive item first, stopping on the first item that meets the target.</summary>
        [Fact]
        public void Select_GreedyOrder_TakesMostExpensiveFirst() {
            // Values 100 and 400; total 500. 30% targets 150. The most expensive (400) already
            // exceeds 150, so it is taken alone and the loop stops.
            LootSelection result = EquipmentBattleLootSelection.Select(
                new[] { new LootCandidate(0, 100), new LootCandidate(1, 400) }, 30);
            Assert.Equal(new[] { 1 }, result.Selected);
            Assert.Equal(400, result.SumValue);
            Assert.Equal(150, result.TargetValue);
        }

        /// <summary>Stops on the first item that exceeds the target, even when it overshoots.</summary>
        [Fact]
        public void Select_LastItemExceedsTarget_StillTakesIt() {
            // Values 300, 200, 100; total 600. 50% targets 300. Most expensive is 300 which
            // equals the target, so it is taken and the loop stops; nothing else is added.
            var pool = new[] { new LootCandidate(0, 300), new LootCandidate(1, 200), new LootCandidate(2, 100) };
            LootSelection result = EquipmentBattleLootSelection.Select(pool, 50);
            Assert.Equal(new[] { 0 }, result.Selected);
            Assert.Equal(300, result.SumValue);
        }

        /// <summary>Accumulates several cheap items until the running sum passes the target.</summary>
        [Fact]
        public void Select_CheapItems_AccumulateUntilTargetPassed() {
            // Values 100, 100, 100, 100; total 400. 40% targets 160. Greedy takes 100, then 100
            // (sum 200 >= 160) and stops; it does not take the third or fourth.
            var pool = new[] { new LootCandidate(0, 100), new LootCandidate(1, 100), new LootCandidate(2, 100), new LootCandidate(3, 100) };
            LootSelection result = EquipmentBattleLootSelection.Select(pool, 40);
            Assert.Equal(2, result.Selected.Count);
            Assert.Equal(200, result.SumValue);
        }

        /// <summary>A single cheap item below the target is still delivered (no-zero-loot rule).</summary>
        [Fact]
        public void Select_SingleCandidateBelowTarget_DeliversIt() {
            LootSelection result = EquipmentBattleLootSelection.Select(new[] { new LootCandidate(0, 400) }, 30);
            Assert.Equal(new[] { 0 }, result.Selected);
            Assert.Equal(400, result.SumValue);
        }

        /// <summary>Even a tiny positive share delivers the most expensive single item.</summary>
        [Fact]
        public void Select_SmallShare_StillDeliversMostExpensive() {
            var pool = new[] { new LootCandidate(0, 100), new LootCandidate(1, 400) };
            LootSelection result = EquipmentBattleLootSelection.Select(pool, 1);
            Assert.Equal(new[] { 1 }, result.Selected);
            Assert.Equal(400, result.SumValue);
        }

        /// <summary>Returns the original soldier slot instead of the temporary position in the dead pool.</summary>
        [Fact]
        public void Select_OnlySecondSoldierDied_ReturnsSecondSlot() {
            LootSelection result = EquipmentBattleLootSelection.Select(new[] { new LootCandidate(1, 400) }, 30);
            Assert.Equal(new[] { 1 }, result.Selected);
        }

        /// <summary>Preserves candidate identifiers that need not equal their positions.</summary>
        [Fact]
        public void Select_NonContiguousIdentifiers_ReturnsIdentifiers() {
            var pool = new[] { new LootCandidate(42, 100), new LootCandidate(99, 100) };
            LootSelection result = EquipmentBattleLootSelection.Select(pool, 50);
            // Equal values; stable order by index keeps 42 first, and 50% of 200 targets 100,
            // so the first item alone meets the target.
            Assert.Equal(new[] { 42 }, result.Selected);
        }

        /// <summary>Breaks equal-value ties by ascending pool index, deterministically.</summary>
        [Fact]
        public void Select_EqualValues_TiesBrokenByIndex() {
            var pool = new[] { new LootCandidate(5, 200), new LootCandidate(3, 200) };
            LootSelection result = EquipmentBattleLootSelection.Select(pool, 50);
            Assert.Equal(new[] { 3 }, result.Selected);
        }

        /// <summary>Handles an all-zero-value pool without dividing by zero.</summary>
        [Fact]
        public void Select_ZeroValuePool_ReturnsFirstCandidate() {
            var pool = new[] { new LootCandidate(0, 0), new LootCandidate(1, 0) };
            LootSelection result = EquipmentBattleLootSelection.Select(pool, 50);
            Assert.Equal(0, result.TargetValue);
            Assert.Equal(0, result.SumValue);
            // Target is 0; the first candidate already meets it, so only one is taken.
            Assert.Single(result.Selected);
        }

        /// <summary>Rejects empty pools and out-of-range shares before selecting.</summary>
        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        [InlineData(101)]
        public void Select_InvalidShare_Throws(int share) {
            Assert.Throws<InvalidOperationException>(() =>
                EquipmentBattleLootSelection.Select(new[] { new LootCandidate(0, 100) }, share));
        }

        /// <summary>Rejects negative candidate values that would break the sum arithmetic.</summary>
        [Fact]
        public void Select_NegativeValue_Throws() {
            Assert.Throws<InvalidOperationException>(() =>
                EquipmentBattleLootSelection.Select(new[] { new LootCandidate(0, -5) }, 50));
        }

        /// <summary>No deaths produce no items and a zero-valued result.</summary>
        [Fact]
        public void Select_EmptyPool_ReturnsEmpty() {
            LootSelection result = EquipmentBattleLootSelection.Select(Array.Empty<LootCandidate>(), 50);
            Assert.Empty(result.Selected);
            Assert.Equal(0, result.SumValue);
            Assert.Equal(0, result.TargetValue);
        }

        /// <summary>The whole battle's equipment is not limited by the two personal-sword bits.</summary>
        [Fact]
        public void Select_LargePool_SelectsNormally() {
            var pool = Enumerable.Range(0, 10000).Select(i => new LootCandidate(i, 100)).ToArray();
            LootSelection result = EquipmentBattleLootSelection.Select(pool, 50);
            Assert.Equal(5000, result.Selected.Count);
            Assert.Equal(500000, result.SumValue);
        }

        /// <summary>Wide totals are preserved rather than overflowing the result back to a negative integer.</summary>
        [Fact]
        public void Select_LargeValues_PreservesLongTotalAndFractionalTarget() {
            var pool = new[] { new LootCandidate(0, int.MaxValue), new LootCandidate(1, int.MaxValue) };
            LootSelection result = EquipmentBattleLootSelection.Select(pool, 99);
            Assert.Equal(4252017621.06m, result.TargetValue);
            Assert.Equal(4294967294L, result.SumValue);
            Assert.Equal(2, result.Selected.Count);
        }

        /// <summary>A full share keeps zero-valued trailing items as well as valuable ones.</summary>
        [Fact]
        public void Select_FullShareWithZeroValues_DeliversEveryInstance() {
            var pool = new[] { new LootCandidate(0, 100), new LootCandidate(1, 0), new LootCandidate(2, 0) };
            Assert.Equal(new[] { 0, 1, 2 }, EquipmentBattleLootSelection.Select(pool, 100).Selected);
        }

        /// <summary>The target itself is not rounded before the greedy threshold comparison.</summary>
        [Fact]
        public void Select_FractionalTarget_PreservesFraction() {
            LootSelection result = EquipmentBattleLootSelection.Select(new[] { new LootCandidate(0, 101) }, 33);
            Assert.Equal(33.33m, result.TargetValue);
        }

        /// <summary>Duplicate identifiers cannot deliver the same selected position twice.</summary>
        [Fact]
        public void Select_DuplicateIdentifiers_Rejects() {
            Assert.Throws<InvalidOperationException>(() =>
                EquipmentBattleLootSelection.Select(new[] { new LootCandidate(0, 1), new LootCandidate(0, 2) }, 50));
        }

        /// <summary>The approved share remains 1/N, including heroes and wounded survivors in N.</summary>
        [Theory]
        [InlineData(1, 100)]
        [InlineData(2, 50)]
        [InlineData(3, 33)]
        [InlineData(5, 20)]
        [InlineData(25, 4)]
        [InlineData(100, 1)]
        [InlineData(200, 1)]
        [InlineData(int.MaxValue, 1)]
        public void SurvivorSharePercent_LivingFighters_UsesReciprocal(int living, int expected) {
            Assert.Equal(expected, EquipmentBattleLootSelection.SurvivorSharePercent(living));
        }

        /// <summary>An empty winning side is invalid rather than an invented full-share winner.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void SurvivorSharePercent_NoLivingFighters_Rejects(int living) {
            Assert.Throws<InvalidOperationException>(() => EquipmentBattleLootSelection.SurvivorSharePercent(living));
        }
    }

    /// <summary>Verifies the ledger's once-per-battle loot commitment and discard accounting.</summary>
    public class EquipmentBattleLootLedgerTests {
        /// <summary>A shared-pool position cannot be committed as a personal sword without that soldier's death.</summary>
        [Fact]
        public void ResolveLootShare_UnrelatedEnemyIndex_RejectsBeforeSavingInvalidMask() {
            EquipmentBattleLedger ledger = BeginBoth();
            Assert.Throws<InvalidOperationException>(() => ledger.ResolveLootShare(new[] { 0 }));
            Assert.False(ledger.LootResolved);
        }

        /// <summary>Commits a survivor share once and never recomputes after a save round-trip.</summary>
        [Fact]
        public void ResolveLootShare_CommittedOnce_NotRecomputed() {
            EquipmentBattleLedger ledger = BeginBoth();
            Assert.True(ledger.RecordCasualty(0, true));
            Assert.True(ledger.RecordCasualty(1, true));
            ledger.ResolveLootShare(new[] { 0 });
            Assert.True(ledger.LootResolved);
            Assert.Equal(new[] { 0 }, ledger.LootShare);
            ledger.ResolveLootShare(new[] { 0, 1 });
            Assert.Equal(new[] { 0 }, ledger.LootShare);
            Assert.True(ledger.Discard(1));
            int lootCount = 0;
            Assert.True(ledger.Deliver(0, () => lootCount, delta => lootCount += delta, out _));
            Assert.Equal(1, lootCount);
            Assert.True(ledger.Settle());

            var loaded = new EquipmentBattleLedger();
            Assert.True(loaded.Restore(ledger.Snapshot()));
            Assert.Equal(new[] { 0 }, loaded.LootShare);
            Assert.Equal(EquipmentSoldierState.Transferred, loaded.State(0));
            Assert.Equal(EquipmentSoldierState.Discarded, loaded.State(1));
        }

        /// <summary>Does not reuse the previous battle's delivered slots when a surviving soldier dies later.</summary>
        [Fact]
        public void Begin_NextBattle_ClearsPreviousLootSelection() {
            EquipmentBattleLedger ledger = BeginBoth();
            Assert.True(ledger.RecordCasualty(0, true));
            int lootCount = 0;
            Assert.True(ledger.Deliver(0, () => lootCount, delta => lootCount += delta, out _));
            ledger.ResolveLootShare(new[] { 0 });
            Assert.True(ledger.Settle());

            Assert.True(ledger.Begin(new[] { 30 }, 1, 0, out _));
            Assert.False(ledger.LootResolved);
            Assert.Empty(ledger.LootShare);
            Assert.True(ledger.ReserveSpawn(1));
            Assert.True(ledger.ConfirmSpawn(1));
            Assert.True(ledger.RecordCasualty(1, true));
            ledger.ResolveLootShare(new[] { 1 });
            Assert.Equal(new[] { 1 }, ledger.LootShare);
        }

        /// <summary>Discard marks the remainder without an inventory change and survives settling.</summary>
        [Fact]
        public void Discard_KilledSword_RemovesFromPoolOnce() {
            EquipmentBattleLedger ledger = BeginBoth();
            Assert.True(ledger.RecordCasualty(0, true));
            Assert.True(ledger.Discard(0));
            Assert.True(ledger.Discard(0));
            Assert.True(ledger.Settle());
            int untouched = 0;
            Assert.True(ledger.Deliver(0, () => untouched, delta => untouched += delta, out _));
            Assert.Equal(0, untouched);
            Assert.Equal(EquipmentSoldierState.Discarded, ledger.State(0));
        }

        /// <summary>Refuses to deliver or discard a slot that did not actually die.</summary>
        [Fact]
        public void Discard_WoundedOrHealthySoldier_Rejects() {
            EquipmentBattleLedger ledger = BeginBoth();
            Assert.False(ledger.Discard(0));
            Assert.True(ledger.RecordCasualty(0, false));
            Assert.False(ledger.Discard(0));
        }

        /// <summary>Unsettled battles never carry a committed share mask.</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public void Restore_LootShareOnUnsettledBattle_Rejects(int mask) {
            var ledger = new EquipmentBattleLedger();
            Assert.False(ledger.Restore(new(3, 3, 10, 20, 1, 0, false, mask)));
        }

        /// <summary>Rejects a committed mask that names a soldier who did not die.</summary>
        [Fact]
        public void Restore_LootShareOnWoundedSoldier_Rejects() {
            var ledger = new EquipmentBattleLedger();
            // Soldier 0 wounded (state 1), soldier 1 killed (state 3), settled, mask names soldier 0.
            Assert.False(ledger.Restore(new(1, 3, 10, 20, 2, 1, true, 1)));
        }

        /// <summary>Accepts a settled battle whose committed mask names only dead soldiers.</summary>
        [Fact]
        public void Restore_CommittedMaskOnDeadSoldiers_Accepts() {
            var ledger = new EquipmentBattleLedger();
            // Both soldiers killed (state 3), settled, mask names soldier 1 only.
            Assert.True(ledger.Restore(new(3, 3, 10, 20, 3, 0, true, 2)));
            Assert.Equal(new[] { 1 }, ledger.LootShare);
        }

        /// <summary>Creates a ledger with both soldiers spawned and confirmed.</summary>
        private static EquipmentBattleLedger BeginBoth() {
            EquipmentBattleLedger ledger = new();
            Assert.True(ledger.Begin(new[] { 10, 20 }, 2, 0, out _));
            for (int slot = 0; slot < 2; slot++) {
                Assert.True(ledger.ReserveSpawn(slot));
                Assert.True(ledger.ConfirmSpawn(slot));
            }
            return ledger;
        }
    }
}
