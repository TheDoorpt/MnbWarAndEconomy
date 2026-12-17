using System;
using System.Collections.Generic;
using WarAndEconomy.Equipment;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Exercises the actual two-soldier lifecycle without creating a campaign or native agents.</summary>
    public class EquipmentBattleLedgerTests {
        /// <summary>Sorts descriptors before spawning, so reinforcement order cannot swap sword owners.</summary>
        [Fact]
        public void Begin_ReverseSpawnOrder_KeepsFixedOwners() {
            var ledger = Begin();
            Assert.Equal(0, ledger.Find(10));
            Assert.Equal(1, ledger.Find(20));
            Assert.True(ledger.ReserveSpawn(1));
            Assert.True(ledger.ConfirmSpawn(1));
            Assert.True(ledger.ReserveSpawn(0));
            Assert.True(ledger.ConfirmSpawn(0));
            Assert.False(ledger.ReserveSpawn(0));
            Assert.False(ledger.ReserveSpawn(1));
        }

        /// <summary>Rejects invalid roster descriptors before changing any persistent state.</summary>
        [Theory]
        [InlineData(0, 20)]
        [InlineData(-1, 20)]
        [InlineData(10, 10)]
        public void Begin_InvalidDescriptors_LeavesSnapshotUnchanged(int first, int second) {
            var ledger = new EquipmentBattleLedger();
            EquipmentBattleSnapshot before = ledger.Snapshot();
            Assert.False(ledger.Begin(new[] { first, second }, 2, 0, out _));
            Assert.Equal(before, ledger.Snapshot());
        }

        /// <summary>Rejects recruitment, dismissal, or unexpected wounds without inventing soldiers.</summary>
        [Theory]
        [InlineData(1, 0)]
        [InlineData(3, 0)]
        [InlineData(2, 1)]
        [InlineData(2, -1)]
        public void Begin_ChangedRoster_Rejects(int total, int wounded) {
            var ledger = new EquipmentBattleLedger();
            Assert.False(ledger.Begin(new[] { 10, 20 }, total, wounded, out _));
            Assert.True(ledger.Settled);
        }

        /// <summary>Allows descriptor rebuilds before spawning, but never silently remaps an existing agent.</summary>
        [Fact]
        public void Begin_RebuildAfterSpawn_RejectsWithoutSwappingOwners() {
            var ledger = Begin();
            Assert.True(ledger.Begin(new[] { 30, 40 }, 2, 0, out _));
            Assert.True(ledger.ReserveSpawn(0));
            Assert.True(ledger.ConfirmSpawn(0));
            EquipmentBattleSnapshot before = ledger.Snapshot();
            Assert.False(ledger.Begin(new[] { 50, 60 }, 2, 0, out _));
            Assert.Equal(before, ledger.Snapshot());
        }

        /// <summary>Allows repeated preparation of the same battle without resetting spawn reservations.</summary>
        [Fact]
        public void Begin_SameDescriptors_DoesNotReleaseSpawn() {
            var ledger = Begin();
            Assert.True(ledger.ReserveSpawn(0));
            Assert.True(ledger.Begin(new[] { 20, 10 }, 2, 0, out _));
            Assert.False(ledger.ReserveSpawn(0));
            ledger.CancelSpawn(0);
            Assert.True(ledger.ReserveSpawn(0));
        }

        /// <summary>Never applies an unspawned casualty as though it came from a live scene agent.</summary>
        [Fact]
        public void RecordCasualty_UnspawnedSoldier_Rejects() {
            var ledger = Begin();
            Assert.False(ledger.RecordCasualty(0, true));
            Assert.False(ledger.RecordCasualty(1, false));
            Assert.Equal(2, ledger.LivingCount);
        }

        /// <summary>Retains the wounded soldier's sword and binds the same fixed owner after recovery.</summary>
        [Fact]
        public void Wound_RecoveryAndNextBattle_PreservesOwner() {
            var ledger = SpawnBoth();
            Assert.True(ledger.RecordCasualty(1, false));
            Assert.False(ledger.RecordCasualty(1, false));
            Assert.True(ledger.CanRecordCasualty(1, false, out bool duplicate));
            Assert.True(duplicate);
            Assert.False(ledger.CanRecordCasualty(1, true, out _));
            Assert.False(ledger.Deliver(1, () => 0, _ => throw new InvalidOperationException(), out _));
            Assert.True(ledger.Settle());
            Assert.True(ledger.Begin(new[] { 70 }, 2, 1, out _));
            Assert.Equal(0, ledger.Find(70));
            Assert.Equal(EquipmentSoldierState.Wounded, ledger.State(1));
            Assert.True(ledger.Settle());
            Assert.True(ledger.Begin(new[] { 90, 80 }, 2, 0, out _));
            Assert.Equal(EquipmentSoldierState.Healthy, ledger.State(1));
            Assert.Equal(1, ledger.Find(90));
        }

        /// <summary>Refuses to guess which of two wounded individuals recovered first.</summary>
        [Fact]
        public void Recovery_TwoWoundedThenOne_RequiresFullRecovery() {
            var ledger = SpawnBoth();
            Assert.True(ledger.RecordCasualty(0, false));
            Assert.True(ledger.RecordCasualty(1, false));
            Assert.True(ledger.Settle());
            Assert.False(ledger.Begin(new[] { 30 }, 2, 1, out string error));
            Assert.Contains("ambiguous", error);
            Assert.True(ledger.Begin(new[] { 30, 40 }, 2, 0, out _));
        }

        /// <summary>Transfers exactly one instance to whichever inventory the adapter selects as winner.</summary>
        [Theory]
        [InlineData("player")]
        [InlineData("enemy")]
        public void Death_WinnerInventory_ReceivesSwordOnce(string winner) {
            var ledger = SpawnBoth();
            var inventories = new Dictionary<string, int> { ["player"] = 0, ["enemy"] = 0 };
            Assert.True(ledger.RecordCasualty(0, true));
            Assert.False(ledger.RecordCasualty(0, true));
            Assert.False(ledger.Settle());
            Assert.True(ledger.Deliver(0, () => inventories[winner], delta => inventories[winner] += delta, out _));
            Assert.True(ledger.Deliver(0, () => inventories[winner], delta => inventories[winner] += delta, out _));
            Assert.Equal(1, inventories[winner]);
            Assert.Equal(0, inventories[winner == "player" ? "enemy" : "player"]);
            Assert.Equal(EquipmentSoldierState.Transferred, ledger.State(0));
            Assert.Equal(EquipmentSoldierState.Healthy, ledger.State(1));
            Assert.True(ledger.Settle());
            Assert.True(ledger.Begin(new[] { 30 }, 1, 0, out _));
            Assert.Equal(1, ledger.Find(30));
            Assert.False(ledger.ReserveSpawn(0));
        }

        /// <summary>Compensates exceptions raised before or after changing the recipient stack.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Deliver_CallbackFailure_RestoresOriginalCount(bool throwAfterChange) {
            var ledger = SpawnBoth();
            Assert.True(ledger.RecordCasualty(0, true));
            int count = 4;
            bool failed = false;
            bool result = ledger.Deliver(0, () => count, delta => {
                if (!failed) {
                    failed = true;
                    if (throwAfterChange) {
                        count += delta;
                    }
                    throw new InvalidOperationException("test failure");
                }
                count += delta;
            }, out _);
            Assert.False(result);
            Assert.Equal(4, count);
            Assert.Equal(EquipmentSoldierState.Killed, ledger.State(0));
            Assert.False(ledger.Settle());
        }

        /// <summary>Freezes uncertain ownership when the inventory cannot be restored.</summary>
        [Fact]
        public void Deliver_CompensationFailure_ProhibitsRetry() {
            var ledger = SpawnBoth();
            Assert.True(ledger.RecordCasualty(0, true));
            int count = 0;
            Assert.False(ledger.Deliver(0, () => count, delta => {
                if (delta > 0) {
                    count += delta;
                }
                throw new InvalidOperationException("broken inventory");
            }, out _));
            Assert.Equal(EquipmentSoldierState.Uncertain, ledger.State(0));
            Assert.False(ledger.Deliver(0, () => count, delta => count += delta, out _));
            Assert.Equal(1, count);
            Assert.False(ledger.Settle());
        }

        /// <summary>Refuses overflow or unreadable inventories before changing sword ownership.</summary>
        [Theory]
        [InlineData(-1)]
        [InlineData(int.MaxValue)]
        public void Deliver_InvalidRecipientCount_DoesNotAdjustInventory(int count) {
            var ledger = SpawnBoth();
            Assert.True(ledger.RecordCasualty(0, true));
            Assert.False(ledger.Deliver(0, () => count, _ => throw new InvalidOperationException("must not adjust"), out _));
            Assert.Equal(EquipmentSoldierState.Killed, ledger.State(0));
        }

        /// <summary>Keeps two independent sword transfers distinct when both soldiers die.</summary>
        [Fact]
        public void Deliver_BothKilled_TransfersEachSlotOnce() {
            var ledger = SpawnBoth();
            int[] counts = { 0, 0 };
            for (int slot = 0; slot < 2; slot++) {
                Assert.True(ledger.RecordCasualty(slot, true));
                Assert.True(ledger.Deliver(slot, () => counts[slot], delta => counts[slot] += delta, out _));
            }
            Assert.Equal(new[] { 1, 1 }, counts);
            Assert.Equal(2, ledger.KilledCount);
            Assert.Equal(0, ledger.LivingCount);
            Assert.True(ledger.Settle());
        }

        /// <summary>Retains delivery idempotency after restoring a completed battle snapshot.</summary>
        [Fact]
        public void Restore_CompletedDeath_DoesNotDeliverAgain() {
            var ledger = SpawnBoth();
            int count = 0;
            Assert.True(ledger.RecordCasualty(0, true));
            Assert.True(ledger.RecordCasualty(1, false));
            Assert.True(ledger.Deliver(0, () => count, delta => count += delta, out _));
            Assert.True(ledger.Settle());
            var loaded = new EquipmentBattleLedger();
            Assert.True(loaded.Restore(ledger.Snapshot()));
            Assert.True(loaded.Deliver(0, () => count, delta => count += delta, out _));
            Assert.Equal(1, count);
            Assert.Equal(1, loaded.LivingCount);
            Assert.Equal(1, loaded.WoundedCount);
        }

        /// <summary>Rejects interrupted ownership and incompatible primitive save values.</summary>
        [Theory]
        [InlineData(2, 0, 1, 0, true)]
        [InlineData(0, 0, 1, 0, false)]
        [InlineData(1, 0, 1, 1, false)]
        [InlineData(0, -1, 0, 0, true)]
        [InlineData(0, 0, 4, 0, false)]
        public void Restore_InvalidState_Rejects(int first, int second, int killed, int wounded, bool settled) {
            var ledger = new EquipmentBattleLedger();
            Assert.False(ledger.Restore(new(first, second, 10, 20, killed, wounded, settled, -1)));
        }

        /// <summary>Rejects an out-of-range state value even when the rest of the record is coherent.</summary>
        [Fact]
        public void Restore_OutOfRangeState_Rejects() {
            var ledger = new EquipmentBattleLedger();
            Assert.False(ledger.Restore(new(6, 0, 10, 20, 0, 0, true, -1)));
        }

        /// <summary>Creates a real ledger with deliberately reversed input descriptors.</summary>
        private static EquipmentBattleLedger Begin() {
            var ledger = new EquipmentBattleLedger();
            Assert.True(ledger.Begin(new[] { 20, 10 }, 2, 0, out _));
            return ledger;
        }

        /// <summary>Confirms both managed spawn states without pretending to create native agents.</summary>
        private static EquipmentBattleLedger SpawnBoth() {
            EquipmentBattleLedger ledger = Begin();
            for (int slot = 0; slot < 2; slot++) {
                Assert.True(ledger.ReserveSpawn(slot));
                Assert.True(ledger.ConfirmSpawn(slot));
            }
            return ledger;
        }
    }
}
