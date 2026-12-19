using System;
using System.Collections.Generic;
using WarAndEconomy.Items;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Verifies snapshot construction, stable order, and lock/availability semantics.</summary>
    public class InventorySnapshotTests {
        /// <summary>Builds an unlocked stack at the given position.</summary>
        private static InventoryStack Stack(string item, int count, int order, bool locked = false) {
            return new InventoryStack(ItemStackKey.Create(item, ""), count, locked, order);
        }

        /// <summary>A valid ordered snapshot finds keys and reports availability.</summary>
        [Fact]
        public void TryGet_FindsExactPairAndReportsAvailability() {
            InventorySnapshot snapshot = InventorySnapshot.FromStacks(new[] {
                Stack("iron", 3, 0),
                Stack("simple_sabre_sword_t2", 1, 1),
            });
            Assert.Equal(2, snapshot.Count);
            Assert.True(snapshot.TryGet(ItemStackKey.Create("iron", ""), out InventoryStack iron));
            Assert.Equal(3, iron.Count);
            Assert.Equal(0, iron.OriginalOrder);
            Assert.True(snapshot.IsAvailable(ItemStackKey.Create("simple_sabre_sword_t2", "")));
            Assert.False(snapshot.TryGet(ItemStackKey.Create("wood", ""), out _));
            Assert.Equal(0, snapshot.CountOf(ItemStackKey.Create("wood", "")));
        }

        /// <summary>A locked stack exists in the snapshot but is never available.</summary>
        [Fact]
        public void IsLocked_StackIsPresentButUnavailable() {
            InventorySnapshot snapshot = InventorySnapshot.FromStacks(new[] {
                Stack("iron", 2, 0, locked: true),
            });
            Assert.True(snapshot.TryGet(ItemStackKey.Create("iron", ""), out InventoryStack stack));
            Assert.Equal(2, stack.Count);
            Assert.False(snapshot.IsAvailable(ItemStackKey.Create("iron", "")));
        }

        /// <summary>Snapshot construction rejects zero or negative counts.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void FromStacks_RejectsNonPositiveCount(int count) {
            Assert.Throws<ArgumentException>(() => InventorySnapshot.FromStacks(new[] {
                Stack("iron", count, 0),
            }));
        }

        /// <summary>Snapshot construction rejects duplicate item/modifier keys.</summary>
        [Fact]
        public void FromStacks_RejectsDuplicateKeys() {
            Assert.Throws<ArgumentException>(() => InventorySnapshot.FromStacks(new[] {
                Stack("iron", 1, 0),
                Stack("iron", 2, 1),
            }));
        }

        /// <summary>Snapshot construction rejects stacks that do not keep their original order.</summary>
        [Fact]
        public void FromStacks_RejectsOutOfOrderStacks() {
            Assert.Throws<ArgumentException>(() => InventorySnapshot.FromStacks(new[] {
                Stack("iron", 1, 1),
                Stack("wood", 1, 0),
            }));
        }
    }
}
