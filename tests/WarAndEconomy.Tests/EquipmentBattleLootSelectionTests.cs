using System;
using System.Collections.Generic;
using System.Linq;
using WarAndEconomy.Equipment;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the pure cost-share loot selection without a campaign, scene, or inventory.</summary>
    public class EquipmentBattleLootSelectionTests {
        /// <summary>Returns every index of a fixed-value pool with a draw that always picks the first candidate.</summary>
        [Fact]
        public void Select_FullShare_DeliversEntirePoolWithoutDrawing() {
            int draws = 0;
            LootSelection result = EquipmentBattleLootSelection.Select(
                new[] { new LootCandidate(0, 100), new LootCandidate(1, 400) }, 100, _ => { draws++; return 0; });
            Assert.Equal(0, draws);
            Assert.Equal(new[] { 0, 1 }, result.Selected.OrderBy(x => x));
            Assert.Equal(500, result.SumValue);
            Assert.Equal(500, result.TargetValue);
        }

        /// <summary>Applies the share as the nearest achievable sum with indivisible items.</summary>
        [Theory]
        [InlineData(10, 0, 0)]
        [InlineData(30, 1, 100)]
        [InlineData(50, 1, 100)]
        [InlineData(70, 1, 400)]
        [InlineData(100, 2, 500)]
        public void Select_SmallPool_DeliversNearestSum(int share, int expectedCount, int expectedSum) {
            // Values 100 and 400: nearest sums are 100 (10-50%), and 400 (70-100%); 100% takes both.
            // 10% targets 50 — the nearest subset is the cheaper sword (100), never "0 items".
            LootSelection result = EquipmentBattleLootSelection.Select(
                new[] { new LootCandidate(0, 100), new LootCandidate(1, 400) }, share, _ => 0);
            Assert.Equal(expectedCount, result.Selected.Count);
            Assert.Equal(expectedSum, result.SumValue);
            Assert.Equal((500 * share + 50) / 100, result.TargetValue);
        }

        /// <summary>Keeps the single-candidate fallback so a cheap share still delivers one sword.</summary>
        [Fact]
        public void Select_SingleCandidateBelowTarget_DeliversIt() {
            LootSelection result = EquipmentBattleLootSelection.Select(
                new[] { new LootCandidate(0, 400) }, 30, _ => 0);
            Assert.Equal(new[] { 0 }, result.Selected);
            Assert.Equal(400, result.SumValue);
        }

        /// <summary>Never exceeds the target when an affordable subset exists.</summary>
        [Fact]
        public void Select_AffordableSubset_StaysWithinTarget() {
            // 100+100+100 pool; 30% targets 90, the nearest achievable sum is 100 (one sword).
            var pool = new[] { new LootCandidate(0, 100), new LootCandidate(1, 100), new LootCandidate(2, 100) };
            LootSelection result = EquipmentBattleLootSelection.Select(pool, 30, _ => 0);
            Assert.Single(result.Selected);
            Assert.Equal(100, result.SumValue);
            Assert.Equal(90, result.TargetValue);
        }

        /// <summary>Uses the supplied draw callback, keeping the random outcome reproducible.</summary>
        [Fact]
        public void Select_WeightedOrder_UsesInjectedDraw() {
            var pool = new[] { new LootCandidate(0, 900), new LootCandidate(1, 100) };
            // Draw always returns the last candidate; 30% of 1000 targets 300, nearest is 100.
            LootSelection result = EquipmentBattleLootSelection.Select(pool, 30, bound => bound - 1);
            Assert.Single(result.Selected);
            Assert.Contains(1, result.Selected);
        }

        /// <summary>Uses the weighted order to choose between equally close non-empty subsets.</summary>
        [Fact]
        public void Select_EqualValueAlternatives_UsesDrawToBreakTie() {
            var pool = new[] { new LootCandidate(0, 100), new LootCandidate(1, 100) };
            LootSelection first = EquipmentBattleLootSelection.Select(pool, 50, _ => 0);
            LootSelection second = EquipmentBattleLootSelection.Select(pool, 50, bound => bound - 1);
            Assert.Equal(new[] { 0 }, first.Selected);
            Assert.Equal(new[] { 1 }, second.Selected);
        }

        /// <summary>Returns the original soldier slot instead of the temporary position in the dead pool.</summary>
        [Fact]
        public void Select_OnlySecondSoldierDied_ReturnsSecondSlot() {
            LootSelection result = EquipmentBattleLootSelection.Select(new[] { new LootCandidate(1, 400) }, 30, _ => 0);
            Assert.Equal(new[] { 1 }, result.Selected);
        }

        /// <summary>Preserves candidate identifiers that need not equal their positions.</summary>
        [Fact]
        public void Select_NonContiguousIdentifiers_ReturnsIdentifiers() {
            var pool = new[] { new LootCandidate(42, 100), new LootCandidate(99, 100) };
            LootSelection result = EquipmentBattleLootSelection.Select(pool, 50, bound => bound - 1);
            Assert.Equal(new[] { 99 }, result.Selected);
        }

        /// <summary>Computes the target without overflowing the intermediate percent multiplication.</summary>
        [Fact]
        public void Select_LargeValues_ComputesExactTarget() {
            var pool = new[] { new LootCandidate(0, 1000000000), new LootCandidate(1, 1000000000) };
            LootSelection result = EquipmentBattleLootSelection.Select(pool, 90, _ => 0);
            Assert.Equal(1800000000, result.TargetValue);
            Assert.Equal(2000000000, result.SumValue);
            Assert.Equal(new[] { 0, 1 }, result.Selected.OrderBy(index => index));
        }

        /// <summary>Rejects random draws outside the callback's advertised bounds.</summary>
        [Theory]
        [InlineData(-1)]
        [InlineData(100)]
        public void Select_InvalidDraw_Throws(int draw) {
            Assert.Throws<InvalidOperationException>(() =>
                EquipmentBattleLootSelection.Select(new[] { new LootCandidate(0, 100) }, 30, _ => draw));
        }

        /// <summary>Clamps old settings to the current user-approved 10..100 percent range.</summary>
        [Theory]
        [InlineData(int.MinValue, 10)]
        [InlineData(0, 10)]
        [InlineData(9, 10)]
        [InlineData(10, 10)]
        [InlineData(30, 30)]
        [InlineData(100, 100)]
        [InlineData(101, 100)]
        public void NormalizeSharePercent_StoredValue_UsesSupportedRange(int stored, int expected) {
            Assert.Equal(expected, EquipmentSettingsAccess.NormalizeSharePercent(stored));
        }

        /// <summary>Handles an all-zero-value pool without dividing by zero.</summary>
        [Fact]
        public void Select_ZeroValuePool_ReturnsDeterministically() {
            var pool = new[] { new LootCandidate(0, 0), new LootCandidate(1, 0) };
            LootSelection result = EquipmentBattleLootSelection.Select(pool, 50, _ => 0);
            Assert.Equal(0, result.TargetValue);
            Assert.Equal(0, result.SumValue);
            Assert.True(result.Selected.Count <= 2);
        }

        /// <summary>Rejects empty pools and out-of-range shares before selecting.</summary>
        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        [InlineData(9)]
        [InlineData(101)]
        public void Select_InvalidShare_Throws(int share) {
            Assert.Throws<InvalidOperationException>(() =>
                EquipmentBattleLootSelection.Select(new[] { new LootCandidate(0, 100) }, share, _ => 0));
        }

        /// <summary>Rejects negative candidate values that would break the sum arithmetic.</summary>
        [Fact]
        public void Select_NegativeValue_Throws() {
            Assert.Throws<InvalidOperationException>(() =>
                EquipmentBattleLootSelection.Select(new[] { new LootCandidate(0, -5) }, 50, _ => 0));
        }

        /// <summary>Empty pool is an explicit error rather than a silent empty selection.</summary>
        [Fact]
        public void Select_EmptyPool_Throws() {
            Assert.Throws<InvalidOperationException>(() =>
                EquipmentBattleLootSelection.Select(Array.Empty<LootCandidate>(), 50, _ => 0));
        }
    }

    /// <summary>Verifies the ledger's once-per-battle loot commitment and discard accounting.</summary>
    public class EquipmentBattleLootLedgerTests {
        /// <summary>Commits a player share once and never re-draws after a save round-trip.</summary>
        [Fact]
        public void ResolvePlayerLoot_CommittedOnce_NotRedrawn() {
            EquipmentBattleLedger ledger = BeginBoth();
            Assert.True(ledger.RecordCasualty(0, true));
            Assert.True(ledger.RecordCasualty(1, true));
            ledger.ResolvePlayerLoot(new[] { 0 });
            Assert.True(ledger.PlayerLootResolved);
            Assert.Equal(new[] { 0 }, ledger.PlayerLoot);
            ledger.ResolvePlayerLoot(new[] { 0, 1 });
            Assert.Equal(new[] { 0 }, ledger.PlayerLoot);
            Assert.True(ledger.Discard(1));
            int lootCount = 0;
            Assert.True(ledger.Deliver(0, () => lootCount, delta => lootCount += delta, out _));
            Assert.Equal(1, lootCount);
            Assert.True(ledger.Settle());

            var loaded = new EquipmentBattleLedger();
            Assert.True(loaded.Restore(ledger.Snapshot()));
            Assert.Equal(new[] { 0 }, loaded.PlayerLoot);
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
            ledger.ResolvePlayerLoot(new[] { 0 });
            Assert.True(ledger.Settle());

            Assert.True(ledger.Begin(new[] { 30 }, 1, 0, out _));
            Assert.False(ledger.PlayerLootResolved);
            Assert.Empty(ledger.PlayerLoot);
            Assert.True(ledger.ReserveSpawn(1));
            Assert.True(ledger.ConfirmSpawn(1));
            Assert.True(ledger.RecordCasualty(1, true));
            ledger.ResolvePlayerLoot(new[] { 1 });
            Assert.Equal(new[] { 1 }, ledger.PlayerLoot);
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

        /// <summary>Unsettled battles never carry a committed player-loot mask.</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public void Restore_PlayerLootOnUnsettledBattle_Rejects(int mask) {
            var ledger = new EquipmentBattleLedger();
            Assert.False(ledger.Restore(new(3, 3, 10, 20, 1, 0, false, mask)));
        }

        /// <summary>Rejects a committed mask that names a soldier who did not die.</summary>
        [Fact]
        public void Restore_PlayerLootOnWoundedSoldier_Rejects() {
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
            Assert.Equal(new[] { 1 }, ledger.PlayerLoot);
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
