using System;
using System.Collections.Generic;
using WarAndEconomy.Items;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Verifies planning, applying, and compensating a two-sided item transfer.</summary>
    public class ItemTransferTests {
        private static readonly ItemStackKey Iron = ItemStackKey.Create("iron", "");
        private static readonly ItemStackKey LockedIron = ItemStackKey.Create("iron", "bent");

        /// <summary>Creates a snapshot holding one optional unlocked stack.</summary>
        private static InventorySnapshot SnapshotOf(int count, bool locked = false) {
            var stacks = new List<InventoryStack>();
            if (count != 0) {
                stacks.Add(new InventoryStack(Iron, count, locked, 0));
            }
            return InventorySnapshot.FromStacks(stacks);
        }

        /// <summary>A managed two-sided inventory used by the transfer callbacks.</summary>
        private sealed class FakeInventory {
            /// <summary>Live counts keyed by side and pair.</summary>
            public readonly Dictionary<(ItemTransferSide, ItemStackKey), int> Counts = new();

            /// <summary>Reads the live amount of one side.</summary>
            public int Count(ItemTransferSide side, ItemStackKey key) {
                return Counts.TryGetValue((side, key), out int value) ? value : 0;
            }

            /// <summary>Applies a signed delta, optionally failing after the change for compensation tests.</summary>
            public void Adjust(ItemTransferSide side, ItemStackKey key, int delta) {
                Counts[(side, key)] = Count(side, key) + delta;
            }
        }

        /// <summary>A successful move subtracts the source and adds the destination once.</summary>
        [Fact]
        public void Apply_ValidPlan_MovesExactlyOneCopy() {
            FakeInventory inventory = new FakeInventory();
            inventory.Adjust(ItemTransferSide.Source, Iron, 3);
            inventory.Adjust(ItemTransferSide.Destination, Iron, 2);
            InventorySnapshot source = SnapshotOf(3);
            InventorySnapshot destination = SnapshotOf(2);

            Assert.True(ItemTransfer.TryPlan(source, destination, Iron, 2,
                out ItemTransferPlan? plan, out string planError));
            Assert.Equal("", planError);

            ItemTransferResult result = ItemTransfer.Apply(plan!, inventory.Count, inventory.Adjust, out string error);

            Assert.Equal(ItemTransferResult.Success, result);
            Assert.Equal("", error);
            Assert.Equal(1, inventory.Count(ItemTransferSide.Source, Iron));
            Assert.Equal(4, inventory.Count(ItemTransferSide.Destination, Iron));
        }

        /// <summary>A missing destination stack is created by the move.</summary>
        [Fact]
        public void Apply_MissingDestinationStack_CreatesItOnWrite() {
            FakeInventory inventory = new FakeInventory();
            inventory.Adjust(ItemTransferSide.Source, Iron, 1);
            InventorySnapshot source = SnapshotOf(1);
            InventorySnapshot destination = InventorySnapshot.FromStacks(Array.Empty<InventoryStack>());

            Assert.True(ItemTransfer.TryPlan(source, destination, Iron, 1, out ItemTransferPlan? plan, out _));
            ItemTransferResult result = ItemTransfer.Apply(plan!, inventory.Count, inventory.Adjust, out _);

            Assert.Equal(ItemTransferResult.Success, result);
            Assert.Equal(1, inventory.Count(ItemTransferSide.Destination, Iron));
        }

        /// <summary>Planning refuses when the source cannot cover the whole count.</summary>
        [Fact]
        public void TryPlan_InsufficientSource_RefusesBeforeAnyWrite() {
            bool planned = ItemTransfer.TryPlan(SnapshotOf(1), SnapshotOf(0), Iron, 2,
                out ItemTransferPlan? plan, out string error);
            Assert.False(planned);
            Assert.Null(plan);
            Assert.Equal("InsufficientSource", error);
        }

        /// <summary>A locked source or destination pair is refused by planning.</summary>
        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void TryPlan_LockedSide_Refuses(bool sourceLocked, bool destinationLocked) {
            InventorySnapshot source = sourceLocked ? SnapshotOf(2, locked: true) : SnapshotOf(2);
            InventorySnapshot destination = destinationLocked ? SnapshotOf(2, locked: true) : SnapshotOf(2);
            bool planned = ItemTransfer.TryPlan(source, destination, Iron, 1, out _, out string error);
            Assert.False(planned);
            Assert.Equal("LockedEquipment", error);
        }

        /// <summary>Missing stacks read as zero, so a stale expectation is rejected instead of created.</summary>
        [Fact]
        public void Apply_MissingStackReadsAsZero_RejectsStalePlan() {
            // A plan expecting the destination to hold 0 while it truly holds one unit must be
            // rejected by the countOf contract "missing stack reads as zero" before any write.
            FakeInventory inventory = new FakeInventory();
            inventory.Adjust(ItemTransferSide.Source, Iron, 2);
            inventory.Adjust(ItemTransferSide.Destination, Iron, 1);

            // The snapshot lied: destination is claimed empty while it already holds one unit.
            InventorySnapshot source = SnapshotOf(2);
            InventorySnapshot staleDestination = InventorySnapshot.FromStacks(Array.Empty<InventoryStack>());

            Assert.True(ItemTransfer.TryPlan(source, staleDestination, Iron, 1, out ItemTransferPlan? plan, out _));
            ItemTransferResult result = ItemTransfer.Apply(plan!, inventory.Count, inventory.Adjust, out string error);

            Assert.Equal(ItemTransferResult.Rejected, result);
            Assert.Equal("InventoryChanged", error);
            Assert.Equal(2, inventory.Count(ItemTransferSide.Source, Iron));
            Assert.Equal(1, inventory.Count(ItemTransferSide.Destination, Iron));
        }

        /// <summary>Planning refuses counts that would overflow the destination.</summary>
        [Fact]
        public void TryPlan_DestinationOverflow_Refuses() {
            InventorySnapshot source = SnapshotOf(int.MaxValue);
            InventorySnapshot destination = SnapshotOf(int.MaxValue);
            bool planned = ItemTransfer.TryPlan(source, destination, Iron, 1, out _, out string error);
            Assert.False(planned);
            Assert.Equal("OverflowRejected", error);
        }

        /// <summary>Applying a stale plan whose live destination would overflow refuses before any write.</summary>
        [Fact]
        public void Apply_StaleDestinationOverflow_RejectsWithoutWriting() {
            FakeInventory inventory = new FakeInventory();
            inventory.Adjust(ItemTransferSide.Source, Iron, 2);
            inventory.Adjust(ItemTransferSide.Destination, Iron, int.MaxValue);
            // The plan was made while the destination held 0; the live destination is now stale.
            InventorySnapshot source = SnapshotOf(2);
            InventorySnapshot staleDestination = InventorySnapshot.FromStacks(Array.Empty<InventoryStack>());

            Assert.True(ItemTransfer.TryPlan(source, staleDestination, Iron, 1, out ItemTransferPlan? plan, out _));
            ItemTransferResult result = ItemTransfer.Apply(plan!, inventory.Count, inventory.Adjust, out string error);

            Assert.Equal(ItemTransferResult.Rejected, result);
            Assert.Equal("InventoryChanged", error);
            Assert.Equal(2, inventory.Count(ItemTransferSide.Source, Iron));
            Assert.Equal(int.MaxValue, inventory.Count(ItemTransferSide.Destination, Iron));
        }

        /// <summary>Planning refuses zero and negative counts.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(-3)]
        public void TryPlan_NonPositiveCount_Refuses(int count) {
            bool planned = ItemTransfer.TryPlan(SnapshotOf(5), SnapshotOf(0), Iron, count,
                out _, out string error);
            Assert.False(planned);
            Assert.Equal("InvalidCount", error);
        }

        /// <summary>A stale source count is detected before the first write.</summary>
        [Fact]
        public void Apply_StaleSourceCount_RejectsWithoutWriting() {
            FakeInventory inventory = new FakeInventory();
            inventory.Adjust(ItemTransferSide.Source, Iron, 5);
            InventorySnapshot stale = SnapshotOf(3);

            Assert.True(ItemTransfer.TryPlan(stale, SnapshotOf(0), Iron, 2, out ItemTransferPlan? plan, out _));
            ItemTransferResult result = ItemTransfer.Apply(plan!, inventory.Count, inventory.Adjust, out string error);

            Assert.Equal(ItemTransferResult.Rejected, result);
            Assert.Equal("InventoryChanged", error);
            Assert.Equal(5, inventory.Count(ItemTransferSide.Source, Iron));
            Assert.Equal(0, inventory.Count(ItemTransferSide.Destination, Iron));
        }

        /// <summary>An exception before any write leaves both sides untouched.</summary>
        [Fact]
        public void Apply_ReadFailureBeforeWrites_RejectsWithOriginalState() {
            FakeInventory inventory = new FakeInventory();
            inventory.Adjust(ItemTransferSide.Source, Iron, 3);
            InventorySnapshot snapshot = SnapshotOf(3);
            Assert.True(ItemTransfer.TryPlan(snapshot, SnapshotOf(0), Iron, 1, out ItemTransferPlan? plan, out _));

            ItemTransferResult result = ItemTransfer.Apply(plan!,
                (_, _) => throw new InvalidOperationException("read failed"),
                inventory.Adjust, out string error);

            Assert.Equal(ItemTransferResult.Rejected, result);
            Assert.Equal(3, inventory.Count(ItemTransferSide.Source, Iron));
            Assert.Contains("no transfer was started", error);
        }

        /// <summary>An exception after the source write rolls the source back and verifies both sides.</summary>
        [Fact]
        public void Apply_ExceptionAfterSourceWrite_RollsBackBothSides() {
            FakeInventory inventory = new FakeInventory();
            inventory.Adjust(ItemTransferSide.Source, Iron, 3);
            InventorySnapshot snapshot = SnapshotOf(3);
            Assert.True(ItemTransfer.TryPlan(snapshot, SnapshotOf(0), Iron, 2, out ItemTransferPlan? plan, out _));

            // The source write succeeds; the destination write fails. Compensation must still
            // restore the source, then verification reads succeed.
            ItemTransferResult result = ItemTransfer.Apply(plan!, inventory.Count,
                (side, key, delta) => {
                    if (side == ItemTransferSide.Destination) {
                        throw new InvalidOperationException("destination write failed");
                    }
                    inventory.Adjust(side, key, delta);
                },
                out string error);

            Assert.Equal(ItemTransferResult.RolledBack, result);
            Assert.Equal(3, inventory.Count(ItemTransferSide.Source, Iron));
            Assert.Equal(0, inventory.Count(ItemTransferSide.Destination, Iron));
            Assert.Contains("restored", error);
        }

        /// <summary>An exception during the destination write restores the source and destination.</summary>
        [Fact]
        public void Apply_ExceptionDuringDestinationWrite_RestoresOriginalCounts() {
            FakeInventory inventory = new FakeInventory();
            inventory.Adjust(ItemTransferSide.Source, Iron, 3);
            InventorySnapshot snapshot = SnapshotOf(3);
            Assert.True(ItemTransfer.TryPlan(snapshot, SnapshotOf(0), Iron, 2, out ItemTransferPlan? plan, out _));

            // The destination write throws after changing nothing; rollback writes are allowed.
            bool destinationWriteAttempted = false;
            ItemTransferResult result = ItemTransfer.Apply(plan!, inventory.Count,
                (side, key, delta) => {
                    if (side == ItemTransferSide.Destination && !destinationWriteAttempted) {
                        destinationWriteAttempted = true;
                        throw new InvalidOperationException("destination write failed");
                    }
                    inventory.Adjust(side, key, delta);
                },
                out string error);

            Assert.Equal(ItemTransferResult.RolledBack, result);
            Assert.Equal(3, inventory.Count(ItemTransferSide.Source, Iron));
            Assert.Equal(0, inventory.Count(ItemTransferSide.Destination, Iron));
        }

        /// <summary>When compensation itself throws, the outcome is RecoveryRequired, not success.</summary>
        [Fact]
        public void Apply_FailingCompensation_ReportsRecoveryRequired() {
            FakeInventory inventory = new FakeInventory();
            inventory.Adjust(ItemTransferSide.Source, Iron, 3);
            InventorySnapshot snapshot = SnapshotOf(3);
            Assert.True(ItemTransfer.TryPlan(snapshot, SnapshotOf(0), Iron, 2, out ItemTransferPlan? plan, out _));

            // The source write succeeds and leaves counts changed; the destination write throws.
            // Compensation cannot read the source side, so restoration cannot be proven.
            ItemTransferResult result = ItemTransfer.Apply(plan!,
                (side, key) => {
                    if (side == ItemTransferSide.Source && inventory.Count(side, key) != 3) {
                        // Only fail once the source has already been changed by the write.
                        throw new InvalidOperationException("cannot read source for compensation");
                    }
                    return inventory.Count(side, key);
                },
                (side, key, delta) => {
                    if (side == ItemTransferSide.Destination) {
                        throw new InvalidOperationException("destination write failed");
                    }
                    inventory.Adjust(side, key, delta);
                },
                out string error);

            Assert.Equal(ItemTransferResult.RecoveryRequired, result);
            Assert.Contains("uncertain", error);
        }

        /// <summary>An exception thrown by a mid-write count check reports recovery, never silent success.</summary>
        [Fact]
        public void Apply_VerificationReadThrowsAfterWrite_ReportsRecoveryRequired() {
            FakeInventory inventory = new FakeInventory();
            inventory.Adjust(ItemTransferSide.Source, Iron, 3);
            InventorySnapshot snapshot = SnapshotOf(3);
            Assert.True(ItemTransfer.TryPlan(snapshot, SnapshotOf(0), Iron, 2, out ItemTransferPlan? plan, out _));

            int writes = 0;
            ItemTransferResult result = ItemTransfer.Apply(plan!,
                (side, key) => {
                    writes++;
                    if (writes > 2) {
                        throw new InvalidOperationException("verification read failed");
                    }
                    return inventory.Count(side, key);
                },
                inventory.Adjust, out string error);

            Assert.Equal(ItemTransferResult.RecoveryRequired, result);
            Assert.Contains("uncertain", error);
        }
    }
}
