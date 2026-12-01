using System;
using System.Collections.Generic;
using WarAndEconomy.Equipment;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Tests the actual preparation planner and inventory compensation without creating a campaign.</summary>
    public class EquipmentPreparationTests {
        private static readonly SwordKey First = new("sword_a", "fine");
        private static readonly SwordKey Second = new("sword_b", "");

        /// <summary>Preserves the requested quality keys and original counts in the successful plan.</summary>
        [Fact]
        public void TryPlan_ValidPair_PreservesQualityAndCounts() {
            bool result = EquipmentPreparation.TryPlan(false, true, 2, 0, Inventory(), First, Second, out var plan, out var error);
            Assert.True(result, error);
            Assert.NotNull(plan);
            Assert.Equal(First, plan.First);
            Assert.Equal(Second, plan.Second);
            Assert.Equal(3, plan.FirstCount);
            Assert.Equal(2, plan.SecondCount);
        }

        /// <summary>Rejects unsupported troop counts and wounds before touching inventory.</summary>
        [Theory]
        [InlineData(0, 0)]
        [InlineData(1, 0)]
        [InlineData(3, 0)]
        [InlineData(2, 1)]
        [InlineData(1, 1)]
        public void TryPlan_UnsupportedComposition_Refuses(int healthy, int wounded) {
            Assert.False(EquipmentPreparation.TryPlan(false, true, healthy, wounded, Inventory(), First, Second, out var plan, out _));
            Assert.Null(plan);
        }

        /// <summary>Requires an ordinary foot troop rather than a hero or mounted unit.</summary>
        [Fact]
        public void TryPlan_UnsupportedTroop_Refuses() {
            Assert.False(EquipmentPreparation.TryPlan(false, false, 2, 0, Inventory(), First, Second, out _, out _));
        }

        /// <summary>Refuses repeated setup rather than spending another pair of items.</summary>
        [Fact]
        public void TryPlan_ExistingScenario_Refuses() {
            Assert.False(EquipmentPreparation.TryPlan(true, true, 2, 0, Inventory(), First, Second, out _, out _));
        }

        /// <summary>Does not substitute an unmodified item for a requested modified sword.</summary>
        [Fact]
        public void TryPlan_MissingModifier_Refuses() {
            var inventory = new[] { new InventorySword(new SwordKey("sword_a", ""), 3, true, false), Inventory()[1] };
            Assert.False(EquipmentPreparation.TryPlan(false, true, 2, 0, inventory, First, Second, out _, out _));
        }

        /// <summary>Requires different base items even if the quality modifiers differ.</summary>
        [Fact]
        public void TryPlan_SameBaseItem_Refuses() {
            Assert.False(EquipmentPreparation.TryPlan(false, true, 2, 0, Inventory(), First, new SwordKey("sword_a", ""), out _, out _));
        }

        /// <summary>Rejects insufficient amounts, locked stacks, and non-sword items.</summary>
        [Theory]
        [InlineData(0, true, false)]
        [InlineData(-1, true, false)]
        [InlineData(1, false, false)]
        [InlineData(1, true, true)]
        public void TryPlan_UnavailableStack_Refuses(int count, bool eligible, bool locked) {
            var inventory = new[] { new InventorySword(First, count, eligible, locked), Inventory()[1] };
            Assert.False(EquipmentPreparation.TryPlan(false, true, 2, 0, inventory, First, Second, out _, out _));
        }

        /// <summary>Does not guess between ambiguous identity matches.</summary>
        [Fact]
        public void TryPlan_DuplicateIdentity_Refuses() {
            var inventory = new[] { Inventory()[0], Inventory()[0], Inventory()[1] };
            Assert.False(EquipmentPreparation.TryPlan(false, true, 2, 0, inventory, First, Second, out _, out _));
        }

        /// <summary>Refuses missing IDs, including a default identity value.</summary>
        [Fact]
        public void TryPlan_DefaultIdentity_Refuses() {
            Assert.False(EquipmentPreparation.TryPlan(false, true, 2, 0, Inventory(), default, Second, out _, out _));
        }

        /// <summary>Reserves one of each sword and returns exactly the same counts on release.</summary>
        [Fact]
        public void Transfer_ReserveAndRelease_PreservesBalance() {
            var counts = Counts();
            Assert.Equal(EquipmentTransferResult.Success, Apply(counts, Plan(), -1));
            Assert.Equal(2, counts[First]);
            Assert.Equal(1, counts[Second]);
            Assert.Equal(EquipmentTransferResult.Success, Apply(counts, new(First, Second, 2, 1), 1));
            Assert.Equal(3, counts[First]);
            Assert.Equal(2, counts[Second]);
        }

        /// <summary>Rejects a stale plan and a repeated application without further changes.</summary>
        [Fact]
        public void Transfer_RepeatedPlan_DoesNotSpendAgain() {
            var counts = Counts();
            Assert.Equal(EquipmentTransferResult.Success, Apply(counts, Plan(), -1));
            Assert.Equal(EquipmentTransferResult.Rejected, Apply(counts, Plan(), -1));
            Assert.Equal(2, counts[First]);
            Assert.Equal(1, counts[Second]);
        }

        /// <summary>Validates both live amounts before removing the first item.</summary>
        [Fact]
        public void Transfer_SecondStackChanged_LeavesFirstUntouched() {
            var counts = Counts();
            counts[Second] = 0;
            Assert.Equal(EquipmentTransferResult.Rejected, Apply(counts, Plan(), -1));
            Assert.Equal(3, counts[First]);
            Assert.Equal(0, counts[Second]);
        }

        /// <summary>Compensates failures before and after either update, for reservation and release alike.</summary>
        [Theory]
        [InlineData(-1, false, false)]
        [InlineData(-1, false, true)]
        [InlineData(-1, true, false)]
        [InlineData(-1, true, true)]
        [InlineData(1, false, false)]
        [InlineData(1, false, true)]
        [InlineData(1, true, false)]
        [InlineData(1, true, true)]
        public void Transfer_UpdateThrows_RestoresBothStacks(int delta, bool failFirst, bool throwAfterChange) {
            var counts = Counts();
            bool hasThrown = false;
            SwordKey failureKey = failFirst ? First : Second;
            var result = EquipmentTransfer.Apply(Plan(), delta, key => counts[key], (key, amount) => {
                if (key == failureKey && !hasThrown) {
                    hasThrown = true;
                    if (throwAfterChange) {
                        counts[key] += amount;
                    }
                    throw new InvalidOperationException("Simulated inventory callback failure.");
                }
                counts[key] += amount;
            }, out _);
            Assert.Equal(EquipmentTransferResult.RolledBack, result);
            Assert.Equal(3, counts[First]);
            Assert.Equal(2, counts[Second]);
        }

        /// <summary>Does not add another pair when the same release plan is accidentally repeated.</summary>
        [Fact]
        public void Transfer_RepeatedReturnPlan_DoesNotDuplicateItems() {
            var counts = Counts();
            Assert.Equal(EquipmentTransferResult.Success, Apply(counts, Plan(), 1));
            Assert.Equal(EquipmentTransferResult.Rejected, Apply(counts, Plan(), 1));
            Assert.Equal(4, counts[First]);
            Assert.Equal(3, counts[Second]);
        }

        /// <summary>Refuses to start when the inventory cannot be read.</summary>
        [Fact]
        public void Transfer_InitialReadThrows_NeverWrites() {
            bool wrote = false;
            var result = EquipmentTransfer.Apply(Plan(), -1,
                _ => throw new InvalidOperationException("Cannot read."),
                (_, _) => wrote = true, out _);
            Assert.Equal(EquipmentTransferResult.Rejected, result);
            Assert.False(wrote);
        }

        /// <summary>Detects an inventory adapter that silently ignores the requested change.</summary>
        [Fact]
        public void Transfer_IgnoredUpdate_DoesNotReportSuccess() {
            var counts = Counts();
            var result = EquipmentTransfer.Apply(Plan(), -1, key => counts[key], (_, _) => { }, out _);
            Assert.Equal(EquipmentTransferResult.RolledBack, result);
        }

        /// <summary>Reports uncertainty rather than authorizing another issue after failed compensation.</summary>
        [Fact]
        public void Transfer_RollbackCannotRestore_RequiresRecovery() {
            var counts = Counts();
            var result = EquipmentTransfer.Apply(Plan(), -1, key => counts[key], (key, amount) => {
                if (key == Second || amount > 0) {
                    throw new InvalidOperationException("Cannot update.");
                }
                counts[key] += amount;
            }, out var error);
            Assert.Equal(EquipmentTransferResult.RecoveryRequired, result);
            Assert.Contains("Do not retry", error);
            Assert.Equal(2, counts[First]);
        }

        /// <summary>Refuses negative counts, underflow, overflow, and unsupported transfer amounts.</summary>
        [Theory]
        [InlineData(0, 2, -1)]
        [InlineData(-1, 2, 1)]
        [InlineData(int.MaxValue, 2, 1)]
        [InlineData(3, 2, 0)]
        public void Transfer_InvalidRequest_RejectsWithoutCallbacks(int firstCount, int secondCount, int delta) {
            var plan = new EquipmentPreparationPlan(First, Second, firstCount, secondCount);
            var result = EquipmentTransfer.Apply(plan, delta,
                _ => throw new InvalidOperationException("Must not read."),
                (_, _) => throw new InvalidOperationException("Must not write."), out _);
            Assert.Equal(EquipmentTransferResult.Rejected, result);
        }

        /// <summary>Builds a small inventory snapshot with different quality keys.</summary>
        private static InventorySword[] Inventory() {
            return new[] { new InventorySword(First, 3, true, false), new InventorySword(Second, 2, true, false) };
        }

        /// <summary>Creates mutable inventory counts used by the real transfer implementation.</summary>
        private static Dictionary<SwordKey, int> Counts() {
            return new Dictionary<SwordKey, int> { [First] = 3, [Second] = 2 };
        }

        /// <summary>Creates the expected starting counts for the test inventory.</summary>
        private static EquipmentPreparationPlan Plan() {
            return new(First, Second, 3, 2);
        }

        /// <summary>Runs the production transfer against an in-memory inventory adapter.</summary>
        private static EquipmentTransferResult Apply(Dictionary<SwordKey, int> counts, EquipmentPreparationPlan plan, int delta) {
            return EquipmentTransfer.Apply(plan, delta, key => counts[key], (key, amount) => counts[key] += amount, out _);
        }
    }
}
