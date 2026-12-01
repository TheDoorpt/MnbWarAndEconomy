using System;
using System.Collections.Generic;
using System.Linq;

namespace WarAndEconomy.Equipment {
    /// <summary>Identifies an inventory stack without losing its quality modifier.</summary>
    internal readonly record struct SwordKey(string ItemId, string ModifierId);

    /// <summary>Describes an inventory stack for engine-independent preparation checks.</summary>
    internal readonly record struct InventorySword(SwordKey Key, int Count, bool IsEligible, bool IsLocked);

    /// <summary>Contains the two distinct stacks and their counts before reservation.</summary>
    internal sealed record EquipmentPreparationPlan(SwordKey First, SwordKey Second, int FirstCount, int SecondCount);

    /// <summary>Validates the limited two-soldier preparation without changing campaign data.</summary>
    internal static class EquipmentPreparation {
        /// <summary>Plans reservation of one sword per soldier from two different base items.</summary>
        /// <remarks>Exactly two healthy ordinary foot soldiers are required by this test scenario.</remarks>
        internal static bool TryPlan(
            bool hasScenario, bool supportedTroop, int healthyCount, int woundedCount,
            IReadOnlyList<InventorySword> inventory, SwordKey first, SwordKey second,
            out EquipmentPreparationPlan? plan, out string error) {
            plan = null;
            error = "";
            if (hasScenario) {
                error = "This campaign already has a prototype scenario. Load the original test save to prepare another.";
                return false;
            }
            if (!supportedTroop || healthyCount != 2 || woundedCount != 0) {
                error = "Preparation requires exactly two healthy ordinary foot soldiers of the selected type.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(first.ItemId) || string.IsNullOrWhiteSpace(second.ItemId)
                || first.ModifierId == null || second.ModifierId == null) {
                error = "Both swords must have valid item IDs and explicit modifier IDs (none for no modifier).";
                return false;
            }
            if (string.Equals(first.ItemId, second.ItemId, StringComparison.Ordinal)) {
                error = "Select two different base swords, not two quality variants of the same item.";
                return false;
            }
            InventorySword[] firstMatches = inventory.Where(entry => entry.Key == first).ToArray();
            InventorySword[] secondMatches = inventory.Where(entry => entry.Key == second).ToArray();
            if (firstMatches.Length != 1 || secondMatches.Length != 1) {
                error = "A requested item/modifier pair is absent or ambiguous in the inventory.";
                return false;
            }
            InventorySword firstEntry = firstMatches[0];
            InventorySword secondEntry = secondMatches[0];
            if (!firstEntry.IsEligible || !secondEntry.IsEligible) {
                error = "Both items must be usable one-handed swords without CannotBePickedUp.";
                return false;
            }
            if (firstEntry.IsLocked || secondEntry.IsLocked) {
                error = "Locked inventory items cannot be reserved. Unlock the selected stacks explicitly first.";
                return false;
            }
            if (firstEntry.Count < 1 || secondEntry.Count < 1) {
                error = "Both requested swords must be available before any item is reserved.";
                return false;
            }
            plan = new EquipmentPreparationPlan(first, second, firstEntry.Count, secondEntry.Count);
            return true;
        }
    }

    /// <summary>Distinguishes successful transfers, unchanged refusals, and uncertain recovery.</summary>
    internal enum EquipmentTransferResult {
        Success,
        Rejected,
        RolledBack,
        RecoveryRequired
    }

    /// <summary>Applies and compensates a two-stack inventory transfer using the actual inventory adapter.</summary>
    internal static class EquipmentTransfer {
        /// <summary>Moves one item in each stack, restoring starting counts if either update fails.</summary>
        /// <param name="plan">The expected inventory counts immediately before this operation.</param>
        /// <param name="delta">Minus one reserves items; plus one releases them.</param>
        /// <param name="count">Reads the live amount of the exact item/modifier pair.</param>
        /// <param name="adjust">Changes the live amount by the requested delta.</param>
        /// <param name="error">The refusal, failure, or recovery diagnostic.</param>
        /// <returns>Whether both transfers completed, were refused, or require recovery.</returns>
        internal static EquipmentTransferResult Apply(
            EquipmentPreparationPlan plan, int delta, Func<SwordKey, int> count,
            Action<SwordKey, int> adjust, out string error) {
            error = "";
            if ((delta != -1 && delta != 1) || plan.First.ItemId == plan.Second.ItemId
                || plan.FirstCount < 0 || plan.SecondCount < 0
                || (delta < 0 && (plan.FirstCount == 0 || plan.SecondCount == 0))
                || (delta > 0 && (plan.FirstCount == int.MaxValue || plan.SecondCount == int.MaxValue))) {
                error = "Invalid inventory transfer.";
                return EquipmentTransferResult.Rejected;
            }
            try {
                if (count(plan.First) != plan.FirstCount || count(plan.Second) != plan.SecondCount) {
                    error = "Inventory changed after validation; no transfer was started.";
                    return EquipmentTransferResult.Rejected;
                }
            }
            catch (Exception exception) {
                error = "Cannot read inventory; no transfer was started: " + exception.Message;
                return EquipmentTransferResult.Rejected;
            }
            try {
                adjust(plan.First, delta);
                if (count(plan.First) != plan.FirstCount + delta || count(plan.Second) != plan.SecondCount) {
                    throw new InvalidOperationException("The first update did not produce the expected counts.");
                }
                adjust(plan.Second, delta);
                if (count(plan.First) != plan.FirstCount + delta || count(plan.Second) != plan.SecondCount + delta) {
                    throw new InvalidOperationException("The second update did not produce the expected counts.");
                }
                return EquipmentTransferResult.Success;
            }
            catch (Exception exception) {
                error = "Inventory transfer failed: " + exception.Message;
                Restore(plan.First, plan.FirstCount, count, adjust);
                Restore(plan.Second, plan.SecondCount, count, adjust);
                try {
                    if (count(plan.First) == plan.FirstCount && count(plan.Second) == plan.SecondCount) {
                        error += " Original counts were restored.";
                        return EquipmentTransferResult.RolledBack;
                    }
                }
                catch (Exception recoveryException) {
                    error += " Recovery verification failed: " + recoveryException.Message;
                }
                error += " Recovery is uncertain. Do not retry; load the original test save.";
                return EquipmentTransferResult.RecoveryRequired;
            }
        }

        /// <summary>Attempts compensation even when an inventory callback throws after changing the count.</summary>
        private static void Restore(SwordKey key, int expected, Func<SwordKey, int> count, Action<SwordKey, int> adjust) {
            try {
                int difference = checked(expected - count(key));
                if (difference != 0) {
                    adjust(key, difference);
                }
            }
            catch (Exception) {
                // Both stacks are still verified by the caller; an exception alone does not prove failed recovery.
            }
        }
    }
}
