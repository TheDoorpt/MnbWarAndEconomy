using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using WarAndEconomy.Equipment;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Exercises the actual shared-loot transaction and personal ownership commitment.</summary>
    public class EquipmentBattleLootDeliveryTests {
        /// <summary>A selected personal sword is added once even when another body has the identical item.</summary>
        [Fact]
        public void Apply_IdenticalEnemyAndPersonalSwords_DeliversOnceAndMapsOnlyPersonalIdentity() {
            EquipmentBattleLedger ledger = Begin();
            Assert.True(ledger.RecordCasualty(1, true));
            var sword = new EquipmentElement(new ItemObject("sword"), new ItemModifier());
            var pool = new[] { new LootPoolItem(sword), new LootPoolItem(sword, 1) };
            var inventory = new Inventory();
            Assert.Equal(EquipmentTransferResult.Success, Apply(ledger, pool, new[] { 1 }, inventory));
            Assert.Equal(1, inventory.Count(sword));
            Assert.Equal(new[] { 1 }, ledger.LootShare);
            Assert.Equal(EquipmentSoldierState.Transferred, ledger.State(1));
            Assert.True(ledger.Settled);
            Assert.Equal(EquipmentTransferResult.Success, Apply(ledger, pool, new[] { 1 }, inventory));
            Assert.Equal(1, inventory.Count(sword));
            var loaded = new EquipmentBattleLedger();
            Assert.True(loaded.Restore(ledger.Snapshot()));
            Assert.Equal(EquipmentTransferResult.Success, Apply(loaded, pool, new[] { 1 }, inventory));
            Assert.Equal(1, inventory.Count(sword));
        }

        /// <summary>Selection of the identical enemy instance does not transfer the unselected personal sword.</summary>
        [Fact]
        public void Apply_OnlyIdenticalEnemySwordSelected_DiscardsPersonalSword() {
            EquipmentBattleLedger ledger = Begin();
            ledger.RecordCasualty(0, true);
            var sword = new EquipmentElement(new ItemObject("sword"));
            var pool = new[] { new LootPoolItem(sword), new LootPoolItem(sword, 0) };
            var inventory = new Inventory();
            Assert.Equal(EquipmentTransferResult.Success, Apply(ledger, pool, new[] { 0 }, inventory));
            Assert.Equal(1, inventory.Count(sword));
            Assert.Equal(EquipmentSoldierState.Discarded, ledger.State(0));
            Assert.Empty(ledger.LootShare);
            Assert.True(new EquipmentBattleLedger().Restore(ledger.Snapshot()));
        }

        /// <summary>Enemy pool positions never become bits claiming that healthy personal soldiers died.</summary>
        [Fact]
        public void Apply_NoPersonalDeaths_EnemyIndexZeroRoundTrips() {
            EquipmentBattleLedger ledger = Begin();
            var enemy = new EquipmentElement(new ItemObject("enemy_sword"));
            var inventory = new Inventory();
            Assert.Equal(EquipmentTransferResult.Success, Apply(ledger, new[] { new LootPoolItem(enemy) }, new[] { 0 }, inventory));
            Assert.Equal(0, ledger.Snapshot().LootShareMask);
            Assert.True(new EquipmentBattleLedger().Restore(ledger.Snapshot()));
        }

        /// <summary>Personal identity remains the soldier slot even at a large shared-pool position.</summary>
        [Fact]
        public void Apply_PersonalSwordAtIndexThreeHundred_RoundTripsSlotOne() {
            EquipmentBattleLedger ledger = Begin();
            ledger.RecordCasualty(1, true);
            var enemy = new EquipmentElement(new ItemObject("enemy_item"));
            var personal = new EquipmentElement(new ItemObject("personal"));
            var pool = Enumerable.Repeat(new LootPoolItem(enemy), 300).Append(new LootPoolItem(personal, 1)).ToArray();
            var inventory = new Inventory();
            Assert.Equal(EquipmentTransferResult.Success, Apply(ledger, pool, new[] { 300 }, inventory));
            Assert.Equal(new[] { 1 }, ledger.LootShare);
            Assert.Equal(1, inventory.Count(personal));
            Assert.True(new EquipmentBattleLedger().Restore(ledger.Snapshot()));
        }

        /// <summary>Several equal instances are accumulated rather than mistaken for a single transferred item.</summary>
        [Fact]
        public void Apply_RepeatedStack_AddsEveryInstanceAndRetainsModifier() {
            EquipmentBattleLedger ledger = Begin();
            var item = new EquipmentElement(new ItemObject("same_item"), new ItemModifier());
            var pool = Enumerable.Repeat(new LootPoolItem(item), 500).ToArray();
            var inventory = new Inventory();
            Assert.Equal(EquipmentTransferResult.Success, Apply(ledger, pool, Enumerable.Range(0, 500).ToArray(), inventory));
            Assert.Equal(500, inventory.Count(item));
            Assert.Equal(0, inventory.Count(new EquipmentElement(item.Item)));
        }

        /// <summary>An exception after a later update restores the full batch and leaves personal ownership uncommitted.</summary>
        [Fact]
        public void Apply_LaterUpdateThrowsAfterChangingCount_CompensatesEntireBatch() {
            EquipmentBattleLedger ledger = Begin();
            ledger.RecordCasualty(0, true);
            var first = new EquipmentElement(new ItemObject("first"));
            var second = new EquipmentElement(new ItemObject("second"));
            var pool = new[] { new LootPoolItem(first), new LootPoolItem(second, 0) };
            var inventory = new Inventory();
            inventory.Adjust(first, 7);
            inventory.Adjust(second, 4);
            int calls = 0;
            EquipmentTransferResult result = EquipmentBattleLootDelivery.Apply(ledger, pool, new[] { 0, 1 },
                inventory.Count, (element, delta) => {
                    inventory.Adjust(element, delta);
                    if (++calls == 2) {
                        throw new InvalidOperationException("Failure after writing.");
                    }
                }, out string error);
            Assert.Equal(EquipmentTransferResult.RolledBack, result);
            Assert.Contains("restored", error);
            Assert.Equal(7, inventory.Count(first));
            Assert.Equal(4, inventory.Count(second));
            Assert.Equal(EquipmentSoldierState.Killed, ledger.State(0));
            Assert.False(ledger.Settled);
            Assert.False(ledger.LootResolved);
        }

        /// <summary>Failed compensation is reported as uncertain, never as a successful completed battle.</summary>
        [Fact]
        public void Apply_CompensationCannotRestore_RequiresRecovery() {
            EquipmentBattleLedger ledger = Begin();
            var item = new EquipmentElement(new ItemObject("item"));
            var inventory = new Inventory();
            EquipmentTransferResult result = EquipmentBattleLootDelivery.Apply(ledger,
                new[] { new LootPoolItem(item) }, new[] { 0 }, inventory.Count, (element, delta) => {
                    if (delta > 0) {
                        inventory.Adjust(element, delta);
                    }
                    throw new InvalidOperationException("Inventory unavailable.");
                }, out _);
            Assert.Equal(EquipmentTransferResult.RecoveryRequired, result);
            Assert.False(ledger.Settled);
            Assert.False(ledger.LootResolved);
        }

        /// <summary>Overflows and unreadable inventory counts are refused before any item changes.</summary>
        [Fact]
        public void Apply_RecipientCountWouldOverflow_RejectsWithoutWriting() {
            EquipmentBattleLedger ledger = Begin();
            var item = new EquipmentElement(new ItemObject("item"));
            int writes = 0;
            Assert.Equal(EquipmentTransferResult.Rejected, EquipmentBattleLootDelivery.Apply(ledger,
                new[] { new LootPoolItem(item) }, new[] { 0 }, _ => int.MaxValue, (_, _) => writes++, out _));
            Assert.Equal(0, writes);
            Assert.False(ledger.Settled);
        }

        /// <summary>Missing, duplicated, or invented personal identities cannot mutate the recipient.</summary>
        [Theory]
        [InlineData(-1)]
        [InlineData(1)]
        public void Apply_PersonalSwordIdentityDoesNotMatchDeath_Rejects(int slot) {
            EquipmentBattleLedger ledger = Begin();
            ledger.RecordCasualty(0, true);
            var pool = new[] { new LootPoolItem(new(new ItemObject("sword")), slot) };
            var inventory = new Inventory();
            Assert.Equal(EquipmentTransferResult.Rejected, Apply(ledger, pool, new[] { 0 }, inventory));
            Assert.Empty(inventory.Items);
        }

        /// <summary>An empty battle result is committed once without inventing items or soldier deaths.</summary>
        [Fact]
        public void Apply_EmptyPool_SettlesAndRoundTrips() {
            EquipmentBattleLedger ledger = Begin();
            var inventory = new Inventory();
            Assert.Equal(EquipmentTransferResult.Success, Apply(ledger, Array.Empty<LootPoolItem>(), Array.Empty<int>(), inventory));
            Assert.True(ledger.Settled);
            Assert.True(ledger.LootResolved);
            Assert.Empty(inventory.Items);
            Assert.True(new EquipmentBattleLedger().Restore(ledger.Snapshot()));
        }

        /// <summary>An empty selected share accounts for all dead personal swords without adding inventory items.</summary>
        [Fact]
        public void Apply_UnselectedPersonalDeaths_DiscardsBothWithoutWriting() {
            EquipmentBattleLedger ledger = Begin();
            ledger.RecordCasualty(0, true);
            ledger.RecordCasualty(1, true);
            var sword = new EquipmentElement(new ItemObject("sword"));
            var inventory = new Inventory();
            Assert.Equal(EquipmentTransferResult.Success, Apply(ledger,
                new[] { new LootPoolItem(sword, 0), new LootPoolItem(sword, 1) }, Array.Empty<int>(), inventory));
            Assert.Empty(inventory.Items);
            Assert.Equal(EquipmentSoldierState.Discarded, ledger.State(0));
            Assert.Equal(EquipmentSoldierState.Discarded, ledger.State(1));
            Assert.True(new EquipmentBattleLedger().Restore(ledger.Snapshot()));
        }

        /// <summary>Repeated pool positions are rejected before inventory or ledger changes.</summary>
        [Fact]
        public void Apply_DuplicateSelectedIndex_Rejects() {
            EquipmentBattleLedger ledger = Begin();
            var inventory = new Inventory();
            var pool = new[] { new LootPoolItem(new(new ItemObject("item"))) };
            Assert.Equal(EquipmentTransferResult.Rejected, Apply(ledger, pool, new[] { 0, 0 }, inventory));
            Assert.Empty(inventory.Items);
            Assert.False(ledger.Settled);
        }

        /// <summary>Different quality modifiers of the same base item stay in distinct recipient stacks.</summary>
        [Fact]
        public void Apply_SameBaseDifferentModifiers_DoesNotMergeStacks() {
            EquipmentBattleLedger ledger = Begin();
            var item = new ItemObject("item");
            var plain = new EquipmentElement(item);
            var modified = new EquipmentElement(item, new ItemModifier());
            var inventory = new Inventory();
            Assert.Equal(EquipmentTransferResult.Success, Apply(ledger,
                new[] { new LootPoolItem(plain), new LootPoolItem(modified) }, new[] { 0, 1 }, inventory));
            Assert.Equal(1, inventory.Count(plain));
            Assert.Equal(1, inventory.Count(modified));
        }

        /// <summary>Runs the production transfer using a minimal exact-element inventory adapter.</summary>
        private static EquipmentTransferResult Apply(EquipmentBattleLedger ledger, IReadOnlyList<LootPoolItem> pool,
            IReadOnlyList<int> selected, Inventory inventory) =>
            EquipmentBattleLootDelivery.Apply(ledger, pool, selected, inventory.Count, inventory.Adjust, out _);

        /// <summary>Creates and confirms the two ordinary tracked participants without a campaign.</summary>
        private static EquipmentBattleLedger Begin() {
            var ledger = new EquipmentBattleLedger();
            Assert.True(ledger.Begin(new[] { 10, 20 }, 2, 0, out _));
            for (int slot = 0; slot < 2; slot++) {
                Assert.True(ledger.ReserveSpawn(slot));
                Assert.True(ledger.ConfirmSpawn(slot));
            }
            return ledger;
        }

        /// <summary>Stores exact equipment elements without simulating a native campaign.</summary>
        private sealed class Inventory {
            internal List<KeyValuePair<EquipmentElement, int>> Items { get; } = new();

            /// <summary>Reads the current exact item and modifier count.</summary>
            internal int Count(EquipmentElement element) =>
                Items.Where(entry => entry.Key.IsEqualTo(element)).Sum(entry => entry.Value);

            /// <summary>Adjusts an exact stack for transaction and compensation checks.</summary>
            internal void Adjust(EquipmentElement element, int delta) {
                int index = Items.FindIndex(entry => entry.Key.IsEqualTo(element));
                var entry = new KeyValuePair<EquipmentElement, int>(element, Count(element) + delta);
                if (index < 0) {
                    Items.Add(entry);
                }
                else {
                    Items[index] = entry;
                }
            }
        }
    }
}
