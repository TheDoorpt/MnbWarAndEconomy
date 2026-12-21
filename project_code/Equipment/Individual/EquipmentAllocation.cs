using System;
using System.Collections.Generic;
using System.Linq;
using WarAndEconomy.Items;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>One currently worn personal item of a soldier record.</summary>
    /// <param name="SlotIndex">The zero-based equipment index the item currently occupies.</param>
    /// <param name="Item">The extracted facts of the worn stack; its count is one physical item.</param>
    internal readonly record struct PersonalSlot(int SlotIndex, EquipmentCandidate Item);

    /// <summary>One soldier requested for a batch allocation.</summary>
    internal sealed class SoldierAllocationInput {
        /// <summary>Creates one soldier allocation input.</summary>
        /// <param name="soldierId">The persistent positive record ID.</param>
        /// <param name="slots">The currently worn personal items.</param>
        /// <exception cref="ArgumentException">Thrown when the slot list is null.</exception>
        internal SoldierAllocationInput(int soldierId, IReadOnlyList<PersonalSlot> slots) {
            if (slots == null) {
                throw new ArgumentNullException(nameof(slots));
            }
            SoldierId = soldierId;
            Slots = slots;
        }

        /// <summary>The persistent positive record ID.</summary>
        internal int SoldierId { get; }

        /// <summary>The currently worn personal items.</summary>
        internal IReadOnlyList<PersonalSlot> Slots { get; }
    }

    /// <summary>The selected battle variant requirements shared by the whole batch.</summary>
    internal sealed class VariantSelection {
        /// <summary>Creates one variant selection.</summary>
        /// <param name="signature">The variant signature captured at selection time.</param>
        /// <param name="minClass">The minimum item class derived from the target troop tier.</param>
        /// <param name="requirements">The non-empty slot requirements of the variant.</param>
        /// <exception cref="ArgumentException">Thrown when the signature or requirements are missing.</exception>
        internal VariantSelection(string signature, int minClass, IReadOnlyList<SlotRequirement> requirements) {
            if (string.IsNullOrWhiteSpace(signature)) {
                throw new ArgumentException("The variant signature must not be empty.", nameof(signature));
            }
            if (requirements == null) {
                throw new ArgumentNullException(nameof(requirements));
            }
            Signature = signature;
            MinClass = minClass;
            Requirements = requirements;
        }

        /// <summary>The variant signature captured at selection time.</summary>
        internal string Signature { get; }

        /// <summary>The minimum item class derived from the target troop tier.</summary>
        internal int MinClass { get; }

        /// <summary>The slot requirements of the selected variant.</summary>
        internal IReadOnlyList<SlotRequirement> Requirements { get; }
    }

    /// <summary>The complete read-only input of one allocation preview.</summary>
    internal sealed class EquipmentAllocationRequest {
        /// <summary>Creates one allocation request.</summary>
        /// <param name="soldiers">The selected soldier records in any order; the planner sorts them by ID.</param>
        /// <param name="variant">The selected variant requirements.</param>
        /// <param name="inventory">The inventory stacks in their original roster order.</param>
        /// <param name="locksAvailable">Whether the inventory lock data source was reachable during the read.</param>
        /// <exception cref="ArgumentException">Thrown when any part is null.</exception>
        internal EquipmentAllocationRequest(IReadOnlyList<SoldierAllocationInput> soldiers,
            VariantSelection variant, IReadOnlyList<EquipmentCandidate> inventory, bool locksAvailable) {
            Soldiers = soldiers ?? throw new ArgumentNullException(nameof(soldiers));
            Variant = variant ?? throw new ArgumentNullException(nameof(variant));
            Inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
            LocksAvailable = locksAvailable;
        }

        /// <summary>The selected soldier records in any order.</summary>
        internal IReadOnlyList<SoldierAllocationInput> Soldiers { get; }

        /// <summary>The selected variant requirements.</summary>
        internal VariantSelection Variant { get; }

        /// <summary>The inventory stacks in their original roster order.</summary>
        internal IReadOnlyList<EquipmentCandidate> Inventory { get; }

        /// <summary>Whether the inventory lock data source was reachable during the read.</summary>
        internal bool LocksAvailable { get; }
    }

    /// <summary>One concrete slot assignment of a planned soldier.</summary>
    /// <param name="SlotIndex">The equipment index the item fills.</param>
    /// <param name="Key">The exact item/modifier pair assigned to the slot.</param>
    internal readonly record struct SlotAssignment(int SlotIndex, ItemStackKey Key);

    /// <summary>The planned outcome for one soldier without applying anything.</summary>
    internal sealed class SoldierAllocationPlan {
        /// <summary>Creates one soldier allocation plan.</summary>
        /// <param name="soldierId">The persistent record ID.</param>
        /// <param name="keep">The worn items retained in their compatible slots.</param>
        /// <param name="take">The inventory assignments filling the remaining slots.</param>
        /// <param name="returnItems">The worn items leaving the kit; they become available only after commit.</param>
        /// <param name="takeBaseValue">The checked base-value sum of the taken items.</param>
        internal SoldierAllocationPlan(int soldierId, IReadOnlyList<SlotAssignment> keep,
            IReadOnlyList<SlotAssignment> take, IReadOnlyList<ItemStackKey> returnItems, long takeBaseValue) {
            SoldierId = soldierId;
            Keep = keep;
            Take = take;
            ReturnItems = returnItems;
            TakeBaseValue = takeBaseValue;
        }

        /// <summary>The persistent record ID.</summary>
        internal int SoldierId { get; }

        /// <summary>The worn items retained in their compatible slots.</summary>
        internal IReadOnlyList<SlotAssignment> Keep { get; }

        /// <summary>The inventory assignments filling the remaining slots.</summary>
        internal IReadOnlyList<SlotAssignment> Take { get; }

        /// <summary>The worn items leaving the kit; they are not reusable within the same batch.</summary>
        internal IReadOnlyList<ItemStackKey> ReturnItems { get; }

        /// <summary>The checked base-value sum of the taken items, in a wide type.</summary>
        internal long TakeBaseValue { get; }
    }

    /// <summary>One candidate considered for a missing slot and the rule that excluded it.</summary>
    internal readonly record struct RejectedCandidate(ItemStackKey Key, CandidateRejection Reason);

    /// <summary>The structured shortage of one unfilled slot.</summary>
    internal sealed class SlotShortage {
        /// <summary>Creates one slot shortage report.</summary>
        /// <param name="slotIndex">The unfilled equipment index.</param>
        /// <param name="kind">The item kind the slot requires.</param>
        /// <param name="minClass">The minimum item class the slot requires.</param>
        /// <param name="considered">Every inventory stack examined for the slot, with its exclusion reason.</param>
        internal SlotShortage(int slotIndex, EquipmentKind kind, int minClass, IReadOnlyList<RejectedCandidate> considered) {
            SlotIndex = slotIndex;
            Kind = kind;
            MinClass = minClass;
            Considered = considered;
        }

        /// <summary>The unfilled equipment index.</summary>
        internal int SlotIndex { get; }

        /// <summary>The item kind the slot requires.</summary>
        internal EquipmentKind Kind { get; }

        /// <summary>The minimum item class the slot requires.</summary>
        internal int MinClass { get; }

        /// <summary>Every inventory stack examined for the slot, with its exclusion reason.</summary>
        internal IReadOnlyList<RejectedCandidate> Considered { get; }
    }

    /// <summary>The immutable outcome of one allocation preview.</summary>
    /// <remarks>
    /// When the full request is infeasible the result refuses the whole batch and reports the largest
    /// feasible prefix plus the first failure; no partial plan is offered for confirmation.
    /// </remarks>
    internal sealed class EquipmentAllocationResult {
        /// <summary>Creates one allocation result.</summary>
        /// <param name="feasible">Whether every requested soldier received a complete plan.</param>
        /// <param name="plannedSoldierCount">The number of soldiers planned from the start of the stable order.</param>
        /// <param name="plans">The per-soldier plans; empty when the batch is infeasible.</param>
        /// <param name="failedSoldierId">The first soldier that could not be planned, or -1.</param>
        /// <param name="shortages">The per-slot shortage details of the first failed soldier.</param>
        internal EquipmentAllocationResult(bool feasible, int plannedSoldierCount,
            IReadOnlyList<SoldierAllocationPlan> plans, int failedSoldierId, IReadOnlyList<SlotShortage> shortages) {
            Feasible = feasible;
            PlannedSoldierCount = plannedSoldierCount;
            Plans = plans;
            FailedSoldierId = failedSoldierId;
            Shortages = shortages;
        }

        /// <summary>Whether every requested soldier received a complete plan.</summary>
        internal bool Feasible { get; }

        /// <summary>The number of soldiers planned from the start of the stable order; the maximum feasible count.</summary>
        internal int PlannedSoldierCount { get; }

        /// <summary>The per-soldier plans; empty when the batch is infeasible.</summary>
        internal IReadOnlyList<SoldierAllocationPlan> Plans { get; }

        /// <summary>The first soldier that could not be planned, or -1 when none failed.</summary>
        internal int FailedSoldierId { get; }

        /// <summary>The per-slot shortage details of the first failed soldier.</summary>
        internal IReadOnlyList<SlotShortage> Shortages { get; }
    }

    /// <summary>Pure deterministic selection of exact item stacks for one batch of soldier records.</summary>
    /// <remarks>
    /// The planner reads the supplied snapshots only: it never mutates the request, the campaign, or any
    /// inventory, and repeated calls with the same input produce the same result. Returns never re-enter
    /// the shared pool inside one batch, so queue order cannot create hidden dependencies.
    /// </remarks>
    internal static class EquipmentAllocation {
        /// <summary>Plans the full kit for every requested soldier against one shared inventory pool.</summary>
        /// <param name="request">The read-only preview input.</param>
        /// <param name="result">The immutable outcome; null when the request itself was refused.</param>
        /// <param name="error">The input-level refusal, empty on success.</param>
        /// <returns>False when the request was refused before planning; true when planning ran and <paramref name="result"/> reports feasibility.</returns>
        /// <remarks>
        /// Soldiers are processed in stable <c>SoldierId</c> order against one temporary pool. The first
        /// infeasible soldier stops the batch without silently changing the selected group; the result then
        /// reports the largest feasible prefix and the structured shortage of the failed soldier.
        /// </remarks>
        internal static bool TryPlan(EquipmentAllocationRequest request,
            out EquipmentAllocationResult? result, out string error) {
            result = null;
            error = "";
            string validationError;
            if (!ValidateRequest(request, out validationError)) {
                error = validationError;
                return false;
            }
            SoldierAllocationInput[] ordered = request.Soldiers
                .OrderBy(soldier => soldier.SoldierId)
                .ToArray();
            var remaining = new Dictionary<ItemStackKey, int>();
            foreach (EquipmentCandidate candidate in request.Inventory) {
                remaining[candidate.Key] = candidate.Count;
            }
            var plans = new List<SoldierAllocationPlan>();
            foreach (SoldierAllocationInput soldier in ordered) {
                if (!PlanSoldier(soldier, request.Variant, request.Inventory, remaining, out SoldierAllocationPlan? plan,
                    out IReadOnlyList<SlotShortage>? shortages)) {
                    result = new EquipmentAllocationResult(false, plans.Count, Array.Empty<SoldierAllocationPlan>(),
                        soldier.SoldierId, shortages ?? (IReadOnlyList<SlotShortage>)Array.Empty<SlotShortage>());
                    return true;
                }
                if (plan != null) {
                    plans.Add(plan);
                }
            }
            result = new EquipmentAllocationResult(true, plans.Count, plans, -1,
                Array.Empty<SlotShortage>());
            return true;
        }

        /// <summary>Validates the whole request before any planning starts.</summary>
        private static bool ValidateRequest(EquipmentAllocationRequest request, out string error) {
            error = "";
            if (request == null) {
                error = "The allocation request must not be null.";
                return false;
            }
            if (!request.LocksAvailable) {
                error = "LocksUnavailable: inventory lock data could not be read; selection is disabled instead of assuming no locks.";
                return false;
            }
            VariantSelection variant = request.Variant;
            var variantSlots = new HashSet<int>();
            foreach (SlotRequirement requirement in variant.Requirements) {
                if (requirement.SlotIndex < 0 || requirement.SlotIndex >= (int)TaleWorlds.Core.EquipmentIndex.NumEquipmentSetSlots) {
                    error = "InvalidRequirementSlot:" + requirement.SlotIndex;
                    return false;
                }
                if (!variantSlots.Add(requirement.SlotIndex)) {
                    error = "DuplicateRequirementSlot:" + requirement.SlotIndex;
                    return false;
                }
                if (requirement.Kind == EquipmentKind.Unknown) {
                    error = "UnknownRequirementKind:" + requirement.SlotIndex;
                    return false;
                }
                if (requirement.MinClass < 1 || requirement.MinClass > EquipmentRequirementRules.MaxItemClass) {
                    error = "InvalidRequirementClass:" + requirement.MinClass;
                    return false;
                }
                if (string.IsNullOrWhiteSpace(requirement.TemplateItemId)) {
                    error = "MissingRequirementTemplateId:" + requirement.SlotIndex;
                    return false;
                }
            }
            var soldierIds = new HashSet<int>();
            foreach (SoldierAllocationInput soldier in request.Soldiers) {
                if (soldier.SoldierId <= 0 || !soldierIds.Add(soldier.SoldierId)) {
                    error = "InvalidOrDuplicateSoldierId:" + soldier.SoldierId;
                    return false;
                }
                var slots = new HashSet<int>();
                var keys = new HashSet<ItemStackKey>();
                foreach (PersonalSlot slot in soldier.Slots) {
                    if (slot.SlotIndex < 0 || slot.SlotIndex >= (int)TaleWorlds.Core.EquipmentIndex.NumEquipmentSetSlots) {
                        error = "InvalidPersonalSlotIndex:" + slot.SlotIndex + ":soldier=" + soldier.SoldierId;
                        return false;
                    }
                    if (!slots.Add(slot.SlotIndex)) {
                        error = "DuplicatePersonalSlot:" + slot.SlotIndex + ":soldier=" + soldier.SoldierId;
                        return false;
                    }
                    if (!keys.Add(slot.Item.Key)) {
                        error = "DuplicatePersonalItem:" + slot.Item.Key.ToLockString() + ":soldier=" + soldier.SoldierId;
                        return false;
                    }
                    if (slot.Item.Key.ItemId == null || slot.Item.Count != 1) {
                        error = "InvalidPersonalItem:" + slot.Item.Key.ToLockString() + ":soldier=" + soldier.SoldierId;
                        return false;
                    }
                }
            }
            var inventoryKeys = new HashSet<ItemStackKey>();
            foreach (EquipmentCandidate candidate in request.Inventory) {
                if (candidate.Key.ItemId == null || candidate.Count <= 0 || candidate.BaseValue < 0
                    || candidate.SlotFit == null || !inventoryKeys.Add(candidate.Key)) {
                    error = "InvalidInventoryCandidate:" + candidate.Key.ToLockString();
                    return false;
                }
            }
            return true;
        }

        /// <summary>Plans one soldier against the shared remaining pool without mutating it on failure.</summary>
        private static bool PlanSoldier(SoldierAllocationInput soldier, VariantSelection variant,
            IReadOnlyList<EquipmentCandidate> inventory, Dictionary<ItemStackKey, int> remaining,
            out SoldierAllocationPlan? plan, out IReadOnlyList<SlotShortage>? shortages) {
            plan = null;
            shortages = null;
            var requirementBySlot = new Dictionary<int, SlotRequirement>();
            foreach (SlotRequirement requirement in variant.Requirements) {
                requirementBySlot[requirement.SlotIndex] = requirement;
            }
            var keep = new List<SlotAssignment>();
            var returnItems = new List<ItemStackKey>();
            var covered = new HashSet<int>();
            foreach (PersonalSlot slot in soldier.Slots) {
                if (requirementBySlot.TryGetValue(slot.SlotIndex, out SlotRequirement requirement)
                    && EquipmentRequirementRules.CheckCandidate(slot.Item, requirement, 1)
                        == CandidateRejection.None) {
                    keep.Add(new SlotAssignment(slot.SlotIndex, slot.Item.Key));
                    covered.Add(slot.SlotIndex);
                }
                else {
                    returnItems.Add(slot.Item.Key);
                }
            }
            var missing = requirementBySlot.Values
                .Where(requirement => !covered.Contains(requirement.SlotIndex))
                .OrderBy(requirement => requirement.SlotIndex)
                .ToList();
            var taken = new List<SlotAssignment>();
            if (!AssignMissing(missing, inventory, remaining, taken)) {
                shortages = BuildShortages(missing, inventory, remaining);
                return false;
            }
            // Taken assignments are stable output; the search order above is an internal detail.
            taken.Sort((left, right) => left.SlotIndex.CompareTo(right.SlotIndex));
            // Base values are validated non-negative ints, so the checked long sum cannot overflow;
            // checked guards the invariant instead of silently wrapping.
            long takeBaseValue = 0;
            foreach (SlotAssignment assignment in taken) {
                EquipmentCandidate candidate = inventory.Single(entry => entry.Key == assignment.Key);
                takeBaseValue = checked(takeBaseValue + candidate.BaseValue);
            }
            keep.Sort((left, right) => left.SlotIndex.CompareTo(right.SlotIndex));
            plan = new SoldierAllocationPlan(soldier.SoldierId, keep, taken, returnItems, takeBaseValue);
            return true;
        }

        /// <summary>Assigns exact stacks to every missing requirement with a bounded feasibility-first search.</summary>
        /// <remarks>
        /// The requirement with the fewest currently available candidates is filled first, and each
        /// candidate choice is pruned when any remaining requirement would lose its last option. This
        /// keeps the cheapest-priority selection deterministic without the false shortages of a plain
        /// greedy first-fit over overlapping candidate sets.
        /// </remarks>
        private static bool AssignMissing(List<SlotRequirement> missing, IReadOnlyList<EquipmentCandidate> inventory,
            Dictionary<ItemStackKey, int> remaining, List<SlotAssignment> taken) {
            if (missing.Count == 0) {
                return true;
            }
            int best = -1;
            int bestCount = int.MaxValue;
            for (int index = 0; index < missing.Count; index++) {
                int available = CountAvailable(missing[index], inventory, remaining);
                if (available < bestCount) {
                    bestCount = available;
                    best = index;
                }
            }
            if (best < 0 || bestCount == 0) {
                return false;
            }
            (missing[best], missing[0]) = (missing[0], missing[best]);
            SlotRequirement requirement = missing[0];
            // The filled requirement leaves the work list for the whole recursion; it returns only
            // when this frame fails, so the shortage report sees every unsatisfied slot.
            missing.RemoveAt(0);
            foreach (EquipmentCandidate candidate in OrderCandidates(requirement, inventory)) {
                int available = remaining.TryGetValue(candidate.Key, out int current) ? current : 0;
                if (available <= 0
                    || EquipmentRequirementRules.CheckCandidate(candidate, requirement, available)
                        != CandidateRejection.None) {
                    continue;
                }
                remaining[candidate.Key] = available - 1;
                taken.Add(new SlotAssignment(requirement.SlotIndex, candidate.Key));
                if (AssignMissing(missing, inventory, remaining, taken)) {
                    return true;
                }
                taken.RemoveAt(taken.Count - 1);
                remaining[candidate.Key] = available;
            }
            missing.Insert(0, requirement);
            return false;
        }

        /// <summary>Counts the inventory candidates that could still fill one requirement right now.</summary>
        private static int CountAvailable(SlotRequirement requirement, IReadOnlyList<EquipmentCandidate> inventory,
            Dictionary<ItemStackKey, int> remaining) {
            int count = 0;
            foreach (EquipmentCandidate candidate in inventory) {
                int available = remaining.TryGetValue(candidate.Key, out int current) ? current : 0;
                if (EquipmentRequirementRules.CheckCandidate(candidate, requirement, available)
                    == CandidateRejection.None) {
                    count++;
                }
            }
            return count;
        }

        /// <summary>Orders the eligible candidates by base value, item ID ordinal, then original stack order.</summary>
        private static IEnumerable<EquipmentCandidate> OrderCandidates(SlotRequirement requirement,
            IReadOnlyList<EquipmentCandidate> inventory) {
            return inventory
                .Select((candidate, order) => (Candidate: candidate, Order: order))
                .Where(entry => EquipmentRequirementRules.CheckCandidate(entry.Candidate, requirement, 1)
                    == CandidateRejection.None)
                .OrderBy(entry => entry.Candidate.BaseValue)
                .ThenBy(entry => entry.Candidate.Key.ItemId, StringComparer.Ordinal)
                .ThenBy(entry => entry.Order)
                .Select(entry => entry.Candidate)
                .ToList();
        }

        /// <summary>Builds the per-slot shortage report of the failed soldier from the current remaining pool.</summary>
        private static IReadOnlyList<SlotShortage> BuildShortages(List<SlotRequirement> missing,
            IReadOnlyList<EquipmentCandidate> inventory, Dictionary<ItemStackKey, int> remaining) {
            var shortages = new List<SlotShortage>();
            foreach (SlotRequirement requirement in missing.OrderBy(requirement => requirement.SlotIndex)) {
                var considered = new List<RejectedCandidate>();
                foreach (EquipmentCandidate candidate in inventory) {
                    int available = remaining.TryGetValue(candidate.Key, out int current) ? current : 0;
                    CandidateRejection rejection = EquipmentRequirementRules.CheckCandidate(candidate, requirement, available);
                    if (rejection != CandidateRejection.None) {
                        considered.Add(new RejectedCandidate(candidate.Key, rejection));
                    }
                }
                shortages.Add(new SlotShortage(requirement.SlotIndex, requirement.Kind, requirement.MinClass, considered));
            }
            return shortages;
        }
    }
}
