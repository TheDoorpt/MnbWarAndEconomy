using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using WarAndEconomy.Equipment.Individual;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the dynamic casualty ledger keyed by record ID and slot.</summary>
    public class IndividualBattleCasualtyLedgerTests {
        /// <summary>Identical rebinding is idempotent; any change is a refusal.</summary>
        [Fact]
        public void Bind_RepeatedSameBindings_Idempotent() {
            var ledger = new IndividualBattleCasualtyLedger();
            var bindings = new[] { new IndividualBinding(3, 10), new IndividualBinding(7, 90) };
            Assert.True(ledger.Bind(bindings));
            Assert.True(ledger.Bind(bindings));
            Assert.Equal(3, ledger.SoldierIdForSeed(10));
            Assert.Equal(90, ledger.SeedForSoldierId(7));
            Assert.Equal(0, ledger.SoldierIdForSeed(11));
        }

        /// <summary>A changed seed or a rebuilt roster refuses the rebind.</summary>
        [Theory]
        [MemberData(nameof(ConflictingRebinds))]
        public void Bind_Conflicting_Rejects(int[] before, int[] after) {
            var ledger = new IndividualBattleCasualtyLedger();
            Assert.True(ledger.Bind(ToBindings(before)));
            Assert.ThrowsAny<ArgumentException>(() => ledger.Bind(ToBindings(after)));
        }

        /// <summary>The conflicting rebind variations.</summary>
        public static IEnumerable<object[]> ConflictingRebinds() {
            yield return new object[] { new[] { 3, 7 }, new[] { 3, 8 } };
            yield return new object[] { new[] { 3, 7 }, new[] { 4, 7 } };
            yield return new object[] { new[] { 3, 7 }, new[] { 3, 7, 8 } };
        }

        /// <summary>A descriptor cannot serve two soldiers.</summary>
        [Fact]
        public void Bind_SharedDescriptor_Rejects() {
            var ledger = new IndividualBattleCasualtyLedger();
            Assert.True(ledger.Bind(new[] { new IndividualBinding(3, 10) }));
            Assert.ThrowsAny<ArgumentException>(() => ledger.Bind(new[] {
                new IndividualBinding(3, 10), new IndividualBinding(7, 10) }));
        }

        /// <summary>The spawn lifecycle allows reserve, confirm, and cancel exactly once each.</summary>
        [Fact]
        public void Spawn_Lifecycle() {
            var ledger = Bound();
            Assert.True(ledger.ReserveSpawn(3));
            Assert.Equal(IndividualSpawnState.Reserved, ledger.SpawnState(3));
            Assert.True(ledger.ConfirmSpawn(3));
            Assert.Equal(IndividualSpawnState.Confirmed, ledger.SpawnState(3));
            Assert.False(ledger.ConfirmSpawn(3));
            ledger.CancelSpawn(3);
            Assert.Equal(IndividualSpawnState.Confirmed, ledger.SpawnState(3));
        }

        /// <summary>A cancel only releases an unconfirmed reservation.</summary>
        [Fact]
        public void Spawn_CancelOnlyReleasesReservation() {
            var ledger = Bound();
            ledger.CancelSpawn(3);
            Assert.Equal(IndividualSpawnState.Unspawned, ledger.SpawnState(3));
            ledger.ReserveSpawn(3);
            ledger.CancelSpawn(3);
            Assert.Equal(IndividualSpawnState.Unspawned, ledger.SpawnState(3));
        }

        /// <summary>An unbound soldier can never spawn or record a casualty.</summary>
        [Fact]
        public void Spawn_UnboundSoldier_Rejects() {
            var ledger = new IndividualBattleCasualtyLedger();
            Assert.False(ledger.ReserveSpawn(99));
            Assert.False(ledger.CanRecordCasualty(99, true, out _));
        }

        /// <summary>Only a confirmed spawn records a casualty; duplicates are detected, not applied.</summary>
        [Fact]
        public void Casualty_OnceOnly_DuplicateDetected() {
            var ledger = Bound();
            Assert.False(ledger.CanRecordCasualty(3, true, out bool duplicate));
            Assert.False(duplicate);
            ledger.ReserveSpawn(3);
            Assert.False(ledger.CanRecordCasualty(3, true, out duplicate));
            Assert.False(duplicate);
            ledger.ConfirmSpawn(3);
            Assert.True(ledger.CanRecordCasualty(3, true, out duplicate));
            Assert.False(duplicate);
            Assert.True(ledger.RecordCasualty(3, true));
            Assert.False(ledger.RecordCasualty(3, true));
            Assert.False(ledger.CanRecordCasualty(3, true, out duplicate));
            Assert.True(duplicate);
            Assert.Equal(IndividualCasualtyKind.Killed, ledger.Casualty(3));
        }

        /// <summary>A casualty of any kind blocks further recording for the same soldier.</summary>
        [Fact]
        public void Casualty_WoundThenDeath_Rejects() {
            var ledger = Bound();
            ledger.ReserveSpawn(3);
            ledger.ConfirmSpawn(3);
            Assert.True(ledger.RecordCasualty(3, false));
            Assert.Equal(IndividualCasualtyKind.Wounded, ledger.Casualty(3));
            Assert.False(ledger.RecordCasualty(3, true));
            Assert.False(ledger.CanRecordCasualty(3, true, out _));
        }

        /// <summary>A death puts every captured slot into the pending pool exactly once.</summary>
        [Fact]
        public void KilledSlots_EnterPendingPoolOnce() {
            var ledger = Bound();
            ledger.CaptureEquipment(3, new[] { Captured(3, 0), Captured(3, 5) });
            ledger.ReserveSpawn(3);
            ledger.ConfirmSpawn(3);
            Assert.Empty(ledger.PendingLoot());
            Assert.True(ledger.RecordCasualty(3, true));
            IReadOnlyList<IndividualCapturedSlot> pool = ledger.PendingLoot();
            Assert.Equal(2, pool.Count);
            Assert.True(ledger.MarkDelivered(3, 0));
            Assert.False(ledger.MarkDelivered(3, 0));
            Assert.Single(ledger.PendingLoot());
            Assert.True(ledger.MarkDiscarded(3, 5));
            Assert.True(ledger.MarkDiscarded(3, 5));
            Assert.Empty(ledger.PendingLoot());
        }

        /// <summary>A wound keeps the captured slots out of the loot pool.</summary>
        [Fact]
        public void WoundedSlots_NeverEnterLootPool() {
            var ledger = Bound();
            ledger.CaptureEquipment(3, new[] { Captured(3, 0) });
            ledger.ReserveSpawn(3);
            ledger.ConfirmSpawn(3);
            Assert.True(ledger.RecordCasualty(3, false));
            Assert.Empty(ledger.PendingLoot());
            Assert.Null(ledger.Fate(3, 0));
        }

        /// <summary>A delivered slot can never be discarded afterwards.</summary>
        [Fact]
        public void Fate_DeliveredCannotBeDiscarded() {
            var ledger = Bound();
            ledger.CaptureEquipment(3, new[] { Captured(3, 0) });
            ledger.ReserveSpawn(3);
            ledger.ConfirmSpawn(3);
            ledger.RecordCasualty(3, true);
            Assert.True(ledger.MarkDelivered(3, 0));
            Assert.False(ledger.MarkDiscarded(3, 0));
        }

        /// <summary>Settlement needs every pending fate accounted for.</summary>
        [Fact]
        public void Settle_RequiresAllFatesAccounted() {
            var ledger = Bound();
            ledger.CaptureEquipment(3, new[] { Captured(3, 0), Captured(3, 1) });
            ledger.ReserveSpawn(3);
            ledger.ConfirmSpawn(3);
            ledger.RecordCasualty(3, true);
            Assert.False(ledger.Settle());
            Assert.True(ledger.MarkDelivered(3, 0));
            Assert.False(ledger.Settle());
            Assert.True(ledger.MarkDiscarded(3, 1));
            Assert.True(ledger.Settle());
            Assert.True(ledger.Settled);
            Assert.False(ledger.RecordCasualty(3, true));
        }

        /// <summary>Capturing equipment of an unbound soldier is a refusal, not a silent skip.</summary>
        [Fact]
        public void CaptureEquipment_Unbound_Throws() {
            var ledger = new IndividualBattleCasualtyLedger();
            Assert.ThrowsAny<ArgumentException>(() => ledger.CaptureEquipment(99, new[] { Captured(99, 0) }));
        }

        /// <summary>A duplicate captured slot is refused.</summary>
        [Fact]
        public void CaptureEquipment_DuplicateSlot_Throws() {
            var ledger = Bound();
            ledger.CaptureEquipment(3, new[] { Captured(3, 0) });
            Assert.ThrowsAny<ArgumentException>(() => ledger.CaptureEquipment(3, new[] { Captured(3, 0) }));
        }

        /// <summary>The pending pool is stable: soldier order first, then slot order.</summary>
        [Fact]
        public void PendingLoot_StableOrder() {
            var ledger = Bound();
            ledger.CaptureEquipment(7, new[] { Captured(7, 5), Captured(7, 0) });
            ledger.CaptureEquipment(3, new[] { Captured(3, 9) });
            foreach (int soldierId in new[] { 3, 7 }) {
                ledger.ReserveSpawn(soldierId);
                ledger.ConfirmSpawn(soldierId);
                ledger.RecordCasualty(soldierId, true);
            }
            IReadOnlyList<IndividualCapturedSlot> pool = ledger.PendingLoot();
            Assert.Equal(new[] { (3, 9), (7, 0), (7, 5) }, new[] {
                (pool[0].SoldierId, pool[0].SlotIndex),
                (pool[1].SoldierId, pool[1].SlotIndex),
                (pool[2].SoldierId, pool[2].SlotIndex),
            });
        }

        /// <summary>Builds a ledger with soldier 3 and 7 bound to unique descriptors.</summary>
        private static IndividualBattleCasualtyLedger Bound() {
            var ledger = new IndividualBattleCasualtyLedger();
            ledger.Bind(new[] { new IndividualBinding(3, 10), new IndividualBinding(7, 90) });
            return ledger;
        }

        /// <summary>Builds one captured slot with a live item element.</summary>
        private static IndividualCapturedSlot Captured(int soldierId, int slotIndex) {
            return new IndividualCapturedSlot(soldierId, slotIndex,
                new EquipmentElement(new ItemObject("item_" + slotIndex)));
        }

        /// <summary>Maps seed pairs to bindings with soldier IDs 10 and above.</summary>
        private static List<IndividualBinding> ToBindings(int[] seeds) {
            var bindings = new List<IndividualBinding>();
            for (int index = 0; index < seeds.Length; index++) {
                bindings.Add(new IndividualBinding(3 + index, seeds[index]));
            }
            return bindings;
        }
    }
}