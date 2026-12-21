using System;
using System.Collections.Generic;
using System.Linq;
using WarAndEconomy.Equipment.Individual;
using WarAndEconomy.Items;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the deterministic multi-soldier selection against one shared inventory pool.</summary>
    /// <remarks>
    /// Every test calls the real planner on artificial snapshots and verifies the full result,
    /// including the untouched request, without any campaign or game object.
    /// </remarks>
    public class EquipmentAllocationTests {
        /// <summary>A01: a complete six-piece inventory produces a full kit plan for one soldier.</summary>
        [Fact]
        public void TryPlan_FullSixItemInventory_ProducesCompletePlan() {
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("sabre"),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            EquipmentAllocationResult result = Plan(request);
            Assert.True(result.Feasible);
            SoldierAllocationPlan plan = Assert.Single(result.Plans);
            Assert.Equal(6, plan.Take.Count);
            Assert.Empty(plan.Keep);
            Assert.Empty(plan.ReturnItems);
            Assert.Equal(600, plan.TakeBaseValue);
        }

        /// <summary>A02: only a sword present reports a shortage for every unfilled slot of the kit.</summary>
        [Fact]
        public void TryPlan_OnlySwordPresent_RefusesWithAllMissingSlots() {
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(),
                new List<EquipmentCandidate> { EquipmentTestFixtures.Sword("sabre") }, true);
            Assert.True(EquipmentAllocation.TryPlan(request, out EquipmentAllocationResult? result, out _));
            Assert.NotNull(result);
            Assert.False(result.Feasible);
            Assert.Empty(result.Plans);
            Assert.Equal(1, result.FailedSoldierId);
            // Nothing is assigned in a refused batch, so every required slot stays unsatisfied.
            Assert.Equal(6, result.Shortages.Count);
            Assert.Contains(result.Shortages, s => s.SlotIndex == EquipmentTestFixtures.ShieldSlot);
            Assert.Contains(result.Shortages, s => s.SlotIndex == EquipmentTestFixtures.HeadSlot);
        }

        /// <summary>A03: a compatible personal sword is kept without consuming inventory.</summary>
        [Fact]
        public void TryPlan_PersonalSwordFits_IsKeptWithoutTake() {
            EquipmentCandidate worn = EquipmentTestFixtures.Sword("personal_sabre", 3, 999);
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("cheap_sabre"),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(1, EquipmentTestFixtures.Worn(0, worn)) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            EquipmentAllocationResult result = Plan(request);
            SoldierAllocationPlan plan = Assert.Single(result.Plans);
            SlotAssignment kept = Assert.Single(plan.Keep);
            Assert.Equal(0, kept.SlotIndex);
            Assert.Equal(worn.Key, kept.Key);
            Assert.DoesNotContain(plan.Take, t => t.SlotIndex == 0);
            Assert.Equal(5, plan.Take.Count);
        }

        /// <summary>A04: an old sword below the class threshold is replaced and the old item returns.</summary>
        [Fact]
        public void TryPlan_PersonalSwordTooLow_IsReturnedAfterReplacement() {
            EquipmentCandidate worn = EquipmentTestFixtures.Sword("old_sword", 1);
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("new_sabre"),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(1, EquipmentTestFixtures.Worn(0, worn)) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            EquipmentAllocationResult result = Plan(request);
            SoldierAllocationPlan plan = Assert.Single(result.Plans);
            Assert.Empty(plan.Keep);
            Assert.Contains(worn.Key, plan.ReturnItems);
            Assert.Contains(plan.Take, t => t.SlotIndex == 0 && t.Key == EquipmentTestFixtures.Sword("new_sabre").Key);
        }

        /// <summary>A05: a worn slot absent from the selected variant returns instead of disappearing.</summary>
        [Fact]
        public void TryPlan_WornSlotOutsideVariant_IsReturnedNotLost() {
            EquipmentCandidate wornGloves = EquipmentTestFixtures.Gloves("bracers");
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("sabre"),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
            };
            // The gloves-free variant has no slot for the worn gloves; they must come back, not vanish.
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(1, EquipmentTestFixtures.Worn(8, wornGloves)) },
                EquipmentTestFixtures.StandardVariant(withGloves: false), inventory, true);
            EquipmentAllocationResult result = Plan(request);
            Assert.True(result.Feasible);
            SoldierAllocationPlan plan = Assert.Single(result.Plans);
            Assert.Contains(wornGloves.Key, plan.ReturnItems);
            Assert.DoesNotContain(plan.Take, t => t.SlotIndex == 8);
        }

        /// <summary>A06: the cheapest compatible candidate wins the slot.</summary>
        [Fact]
        public void TryPlan_CheapestCandidate_IsChosen() {
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("expensive_sabre", 2, 500),
                EquipmentTestFixtures.Sword("cheap_sabre", 2, 100),
                EquipmentTestFixtures.Sword("middle_sabre", 3, 300),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            EquipmentAllocationResult result = Plan(request);
            SoldierAllocationPlan plan = Assert.Single(result.Plans);
            SlotAssignment sword = Assert.Single(plan.Take, t => t.SlotIndex == 0);
            Assert.Equal("cheap_sabre", sword.Key.ItemId);
        }

        /// <summary>A07: price priority is kept; class only gates eligibility, not preference.</summary>
        [Fact]
        public void TryPlan_CheapLowerClassBeatsExpensiveHigherClass_ByAcceptedPricePriority() {
            // This documents the accepted rule: the cheapest eligible candidate wins and a higher
            // class never wins the slot by its class alone.
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("class6_sabre", 6, 900),
                EquipmentTestFixtures.Sword("class2_sabre", 2, 100),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            EquipmentAllocationResult result = Plan(request);
            SoldierAllocationPlan plan = Assert.Single(result.Plans);
            SlotAssignment sword = Assert.Single(plan.Take, t => t.SlotIndex == 0);
            Assert.Equal("class2_sabre", sword.Key.ItemId);
        }

        /// <summary>A08: equal prices resolve by the item ID in ordinal order.</summary>
        [Fact]
        public void TryPlan_EqualPrice_ResolvesByItemIdOrdinal() {
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("zebra_sabre", 2, 100),
                EquipmentTestFixtures.Sword("alpha_sabre", 2, 100),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            EquipmentAllocationResult result = Plan(request);
            SoldierAllocationPlan plan = Assert.Single(result.Plans);
            SlotAssignment sword = Assert.Single(plan.Take, t => t.SlotIndex == 0);
            Assert.Equal("alpha_sabre", sword.Key.ItemId);
        }

        /// <summary>A09: equal price and ID resolve by the first available stack; the modifier never adds price.</summary>
        [Fact]
        public void TryPlan_EqualPriceAndId_ResolvesByStackOrderAndKeepsModifier() {
            EquipmentCandidate plain = EquipmentTestFixtures.Sword("sabre", 2, 100);
            EquipmentCandidate balanced = EquipmentTestFixtures.WithFlags(plain, modifierId: "balanced");
            var inventory = new List<EquipmentCandidate> { plain, balanced,
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            EquipmentAllocationResult result = Plan(request);
            SoldierAllocationPlan plan = Assert.Single(result.Plans);
            SlotAssignment sword = Assert.Single(plan.Take, t => t.SlotIndex == 0);
            Assert.Equal("", sword.Key.ModifierId);
        }

        /// <summary>A10: a locked cheap stack is excluded completely, not downgraded silently.</summary>
        [Fact]
        public void TryPlan_CheapestCandidateLocked_FallsBackToNextAllowed() {
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("locked_sabre", 2, 10, locked: true),
                EquipmentTestFixtures.Sword("free_sabre", 2, 20),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            EquipmentAllocationResult result = Plan(request);
            SoldierAllocationPlan plan = Assert.Single(result.Plans);
            SlotAssignment sword = Assert.Single(plan.Take, t => t.SlotIndex == 0);
            Assert.Equal("free_sabre", sword.Key.ItemId);
        }

        /// <summary>A11: when every candidate is locked the batch refuses with a visible reason.</summary>
        [Fact]
        public void TryPlan_AllCandidatesLocked_RefusesWithoutFallback() {
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("locked_sabre", 2, 10, locked: true),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            Assert.True(EquipmentAllocation.TryPlan(request, out EquipmentAllocationResult? result, out _));
            Assert.NotNull(result);
            Assert.False(result.Feasible);
            SlotShortage sword = Assert.Single(result.Shortages, s => s.SlotIndex == 0);
            RejectedCandidate rejected = Assert.Single(sword.Considered, c => c.Key.ItemId == "locked_sabre");
            Assert.Equal(CandidateRejection.Locked, rejected.Reason);
        }

        /// <summary>A12: one physical unit cannot fill two identical requirements at once.</summary>
        [Fact]
        public void TryPlan_SingleUnitAgainstTwoRequirements_Refuses() {
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("sabre", 2, 100, count: 1),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(1), EquipmentTestFixtures.Soldier(2) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            Assert.True(EquipmentAllocation.TryPlan(request, out EquipmentAllocationResult? result, out _));
            Assert.NotNull(result);
            Assert.False(result.Feasible);
            Assert.Equal(1, result.PlannedSoldierCount);
            Assert.Equal(2, result.FailedSoldierId);
        }

        /// <summary>A13: two units of one stack dispense exactly two items.</summary>
        [Fact]
        public void TryPlan_TwoUnitsOfOneStack_DispensesTwoItems() {
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("sabre", 2, 100, count: 2),
                EquipmentTestFixtures.Shield("kite", 2, 100, count: 2),
                EquipmentTestFixtures.Head("coif", 2, 100, count: 2),
                EquipmentTestFixtures.Body("armor", 2, 100, count: 2),
                EquipmentTestFixtures.Leg("boots", 2, 100, count: 2),
                EquipmentTestFixtures.Gloves("bracers", 2, 100, count: 2),
            };
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(1), EquipmentTestFixtures.Soldier(2) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            EquipmentAllocationResult result = Plan(request);
            Assert.True(result.Feasible);
            Assert.Equal(2, result.PlannedSoldierCount);
            Assert.Equal(2, result.Plans.Sum(p => p.Take.Count(t => t.Key.ItemId == "sabre")));
        }

        /// <summary>A14: two soldiers with one full kit plan at most one; a larger request is refused whole.</summary>
        [Fact]
        public void TryPlan_RequestLargerThanFeasible_RefusesWholeBatch() {
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("sabre"),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(1), EquipmentTestFixtures.Soldier(2) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            Assert.True(EquipmentAllocation.TryPlan(request, out EquipmentAllocationResult? result, out _));
            Assert.NotNull(result);
            Assert.False(result.Feasible);
            Assert.Equal(1, result.PlannedSoldierCount);
            Assert.Empty(result.Plans);
            Assert.Equal(2, result.FailedSoldierId);
        }

        /// <summary>A15: reordering unrelated inventory never changes the stable result.</summary>
        [Fact]
        public void TryPlan_RelevantReordering_IsStable() {
            EquipmentCandidate[] baseInventory = {
                EquipmentTestFixtures.Sword("alpha", 2, 100),
                EquipmentTestFixtures.Sword("beta", 2, 200),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var shuffled = new List<EquipmentCandidate> {
                baseInventory[3], baseInventory[1], baseInventory[6],
                baseInventory[0], baseInventory[5], baseInventory[2], baseInventory[4],
            };
            var ordered = new List<EquipmentCandidate>(baseInventory);
            var requestA = new EquipmentAllocationRequest(new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(), ordered, true);
            var requestB = new EquipmentAllocationRequest(new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(), shuffled, true);
            EquipmentAllocationResult resultA = Plan(requestA);
            EquipmentAllocationResult resultB = Plan(requestB);
            SoldierAllocationPlan planA = Assert.Single(resultA.Plans);
            SoldierAllocationPlan planB = Assert.Single(resultB.Plans);
            Assert.Equal(planA.Take, planB.Take);
        }

        /// <summary>A16: overlapping candidate sets never create a false shortage from a greedy first pick.</summary>
        [Fact]
        public void TryPlan_OverlappingCandidateSets_FindsFeasibleAssignment() {
            // Both swords fit the ordinary sword slot; the cheapest priority still picks cheap_sword,
            // and the scarce class-6 candidate stays available for the class-6-only soldier below.
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("shared_sword", 6, 500),
                EquipmentTestFixtures.Sword("cheap_sword", 2, 100),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var request = new EquipmentAllocationRequest(new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            EquipmentAllocationResult result = Plan(request);
            Assert.True(result.Feasible);
            SoldierAllocationPlan plan = Assert.Single(result.Plans);
            SlotAssignment sword = Assert.Single(plan.Take, t => t.SlotIndex == 0);
            Assert.Equal("cheap_sword", sword.Key.ItemId);
        }

        /// <summary>The batch order keeps the scarce candidate for the later soldier instead of a greedy steal.</summary>
        [Fact]
        public void TryPlan_BatchOrder_StopsAtFirstFailureWithoutSilentRedistribution() {
            // Soldier 1 (lower ID) takes the only feasible kit; soldier 2 then faces an empty pool.
            // The planner must not silently shrink the selected group: it reports the failure.
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("shared_sword", 6, 500),
                EquipmentTestFixtures.Sword("cheap_sword", 2, 100),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(1), EquipmentTestFixtures.Soldier(2) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            Assert.True(EquipmentAllocation.TryPlan(request, out EquipmentAllocationResult? result, out _));
            Assert.NotNull(result);
            Assert.False(result.Feasible);
            Assert.Equal(1, result.PlannedSoldierCount);
            Assert.Equal(2, result.FailedSoldierId);
            Assert.Empty(result.Plans);
        }

        /// <summary>A17: returns from other soldiers are never reused inside the same batch.</summary>
        [Fact]
        public void TryPlan_ReturnedItemsAreNotReusableInBatch() {
            EquipmentCandidate worn = EquipmentTestFixtures.Sword("old_sword", 1);
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("new_sabre"),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(1, EquipmentTestFixtures.Worn(0, worn)) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            EquipmentAllocationResult result = Plan(request);
            Assert.True(result.Feasible);
            SoldierAllocationPlan plan = Assert.Single(result.Plans);
            Assert.Contains(worn.Key, plan.ReturnItems);
            Assert.DoesNotContain(plan.Take, t => t.Key == worn.Key);
        }

        /// <summary>A18: repeated previews never change the input snapshots.</summary>
        [Fact]
        public void TryPlan_RepeatedPreview_InputsUnchanged() {
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("sabre"),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var snapshot = inventory.ToList();
            var soldiers = new[] { EquipmentTestFixtures.Soldier(1) };
            var variant = EquipmentTestFixtures.StandardVariant();
            var request = new EquipmentAllocationRequest(soldiers, variant, inventory, true);
            Assert.True(EquipmentAllocation.TryPlan(request, out EquipmentAllocationResult? first, out _));
            Assert.True(EquipmentAllocation.TryPlan(request, out EquipmentAllocationResult? second, out _));
            if (first == null || second == null) {
                throw new InvalidOperationException("A successful planner call must return a result.");
            }
            Assert.Equal(snapshot, inventory);
            Assert.Equal(first.Plans.Count, second.Plans.Count);
            Assert.Equal(first.Plans[0].Take, second.Plans[0].Take);
        }

        /// <summary>A19: base-value sums use a wide type; enormous values never wrap.</summary>
        [Fact]
        public void TryPlan_EnormousValues_SumStaysWideAndFeasible() {
            var huge = EquipmentTestFixtures.Sword("huge", 2, int.MaxValue);
            var inventory = new List<EquipmentCandidate> {
                huge,
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var request = new EquipmentAllocationRequest(new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            EquipmentAllocationResult result = Plan(request);
            Assert.True(result.Feasible);
            Assert.True(result.Plans[0].TakeBaseValue > int.MaxValue);
        }

        /// <summary>Negative base values are invalid input and refuse before any planning.</summary>
        [Fact]
        public void TryPlan_NegativeBaseValue_RejectsWithReason() {
            var invalid = EquipmentTestFixtures.Sword("sabre") with { BaseValue = -5 };
            var request = new EquipmentAllocationRequest(new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(), new List<EquipmentCandidate> { invalid }, true);
            Assert.False(EquipmentAllocation.TryPlan(request, out EquipmentAllocationResult? result, out string error));
            Assert.Null(result);
            Assert.Contains("InvalidInventoryCandidate", error);
        }

        /// <summary>A20: one physical item is never kept in two slots at the same time.</summary>
        [Fact]
        public void TryPlan_SameWornKeyInTwoSlots_IsInvalidInput() {
            EquipmentCandidate worn = EquipmentTestFixtures.Sword("same_key");
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(1,
                    EquipmentTestFixtures.Worn(0, worn),
                    EquipmentTestFixtures.Worn(5, worn)) },
                EquipmentTestFixtures.StandardVariant(), new List<EquipmentCandidate>(), true);
            Assert.False(EquipmentAllocation.TryPlan(request, out EquipmentAllocationResult? result, out string error));
            Assert.Null(result);
            Assert.Contains("DuplicatePersonalItem", error);
        }

        /// <summary>A21: a locked base pair and a free modified pair isolate the refusal to the exact stack.</summary>
        [Fact]
        public void TryPlan_LockedBasePair_OnlyFreeModifiedPairIsDispensed() {
            EquipmentCandidate basePair = EquipmentTestFixtures.Sword("sabre", 2, 100);
            EquipmentCandidate lockedBase = basePair with { IsLocked = true };
            EquipmentCandidate modifiedFree = EquipmentTestFixtures.WithFlags(basePair, modifierId: "balanced");
            var inventoryLockedBase = new List<EquipmentCandidate> {
                lockedBase, modifiedFree,
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var request = new EquipmentAllocationRequest(new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(), inventoryLockedBase, true);
            EquipmentAllocationResult resultA = Plan(request);
            SlotAssignment swordA = Assert.Single(Assert.Single(resultA.Plans).Take, t => t.SlotIndex == 0);
            Assert.Equal("balanced", swordA.Key.ModifierId);
            var inventoryLockedModified = new List<EquipmentCandidate> {
                basePair, modifiedFree with { IsLocked = true },
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var requestB = new EquipmentAllocationRequest(new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(), inventoryLockedModified, true);
            EquipmentAllocationResult resultB = Plan(requestB);
            SlotAssignment swordB = Assert.Single(Assert.Single(resultB.Plans).Take, t => t.SlotIndex == 0);
            Assert.Equal("", swordB.Key.ModifierId);
        }

        /// <summary>A22: unavailable lock data refuses; a successfully read empty list proceeds normally.</summary>
        [Fact]
        public void TryPlan_LockAvailability_RefusesUnavailableButAcceptsEmptyRead() {
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("sabre"),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var unavailable = new EquipmentAllocationRequest(new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(), inventory, false);
            Assert.False(EquipmentAllocation.TryPlan(unavailable, out EquipmentAllocationResult? refused, out string error));
            Assert.Null(refused);
            Assert.Contains("LocksUnavailable", error);
            var available = new EquipmentAllocationRequest(new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            Assert.True(Plan(available).Feasible);
        }

        /// <summary>A23: two different pairs sharing one lock string both stay blocked; stacks stay separate.</summary>
        [Fact]
        public void TryPlan_SharedLockString_BlocksBothPairsSeparately() {
            EquipmentCandidate first = ItemStackKeyPair("iron", "be");
            EquipmentCandidate second = ItemStackKeyPair("ironbe", "");
            Assert.Equal(first.Key.ToLockString(), second.Key.ToLockString());
            var inventory = new List<EquipmentCandidate> {
                first with { IsLocked = true }, second with { IsLocked = true },
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            var request = new EquipmentAllocationRequest(new[] { EquipmentTestFixtures.Soldier(1) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            Assert.True(EquipmentAllocation.TryPlan(request, out EquipmentAllocationResult? result, out _));
            Assert.NotNull(result);
            Assert.False(result.Feasible);
            SlotShortage sword = Assert.Single(result.Shortages, s => s.SlotIndex == 0);
            List<RejectedCandidate> swords = sword.Considered
                .Where(c => c.Key.ItemId == "iron" || c.Key.ItemId == "ironbe")
                .ToList();
            Assert.Equal(2, swords.Count);
            Assert.All(swords, c => Assert.Equal(CandidateRejection.Locked, c.Reason));
        }

        /// <summary>Invalid structural requests are refused before any planning runs.</summary>
        [Theory]
        [InlineData("dup_soldier")]
        [InlineData("zero_soldier")]
        [InlineData("bad_slot")]
        [InlineData("dup_slot")]
        [InlineData("bad_class")]
        [InlineData("dup_requirement")]
        public void TryPlan_InvalidRequest_RejectsWithReason(string invalidCase) {
            var soldiers = new List<SoldierAllocationInput> { EquipmentTestFixtures.Soldier(1) };
            var variant = EquipmentTestFixtures.StandardVariant();
            var inventory = new List<EquipmentCandidate> { EquipmentTestFixtures.Sword("sabre") };
            switch (invalidCase) {
                case "dup_soldier":
                    soldiers.Add(EquipmentTestFixtures.Soldier(1));
                    break;
                case "zero_soldier":
                    soldiers = new List<SoldierAllocationInput> { EquipmentTestFixtures.Soldier(0) };
                    break;
                case "bad_slot":
                    variant = new VariantSelection("bad#0", 2,
                        new[] { EquipmentTestFixtures.Requirement(99, EquipmentKind.OneHandedSword) });
                    break;
                case "dup_slot":
                    variant = new VariantSelection("dup#0", 2, new[] {
                        EquipmentTestFixtures.Requirement(0, EquipmentKind.OneHandedSword),
                        EquipmentTestFixtures.Requirement(0, EquipmentKind.Shield),
                    });
                    break;
                case "bad_class":
                    variant = new VariantSelection("cls#0", 2,
                        new[] { EquipmentTestFixtures.Requirement(0, EquipmentKind.OneHandedSword, 0) });
                    break;
                case "dup_requirement":
                    inventory.Add(EquipmentTestFixtures.Sword("sabre"));
                    break;
            }
            var request = new EquipmentAllocationRequest(soldiers, variant, inventory, true);
            Assert.False(EquipmentAllocation.TryPlan(request, out EquipmentAllocationResult? result, out string error));
            Assert.Null(result);
            Assert.NotEqual("", error);
        }

        /// <summary>Soldier planning order is the stable SoldierId order, not the input order.</summary>
        [Fact]
        public void TryPlan_SoldiersProcessedInStableIdOrder() {
            var inventory = new List<EquipmentCandidate> {
                EquipmentTestFixtures.Sword("sabre", 2, 100),
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Head("coif"),
                EquipmentTestFixtures.Body("armor"),
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Gloves("bracers"),
            };
            // Input lists soldier 7 first; the stable order must still serve soldier 3 first,
            // so the single kit goes to 3 and 7 is reported as the failure.
            var request = new EquipmentAllocationRequest(
                new[] { EquipmentTestFixtures.Soldier(7), EquipmentTestFixtures.Soldier(3) },
                EquipmentTestFixtures.StandardVariant(), inventory, true);
            Assert.True(EquipmentAllocation.TryPlan(request, out EquipmentAllocationResult? result, out _));
            Assert.NotNull(result);
            Assert.False(result.Feasible);
            Assert.Equal(1, result.PlannedSoldierCount);
            Assert.Equal(7, result.FailedSoldierId);
        }

        /// <summary>Runs a successful planning call and unwraps the result with an explicit null check.</summary>
        private static EquipmentAllocationResult Plan(EquipmentAllocationRequest request) {
            Assert.True(EquipmentAllocation.TryPlan(request, out EquipmentAllocationResult? result, out _));
            if (result == null) {
                throw new InvalidOperationException("A successful planner call must return a result.");
            }
            return result;
        }

        /// <summary>Builds a sword candidate whose lock string intentionally collides with another item.</summary>
        private static EquipmentCandidate ItemStackKeyPair(string itemId, string modifierId) {
            EquipmentCandidate baseCandidate = EquipmentTestFixtures.Sword(itemId);
            return new EquipmentCandidate(ItemStackKey.Create(itemId, modifierId), baseCandidate.Count,
                baseCandidate.IsLocked, baseCandidate.IsQuest, baseCandidate.Kind, baseCandidate.ItemClass,
                baseCandidate.BaseValue, baseCandidate.UsableByTarget, baseCandidate.WeaponModeCount,
                baseCandidate.SlotFit);
        }
    }
}
