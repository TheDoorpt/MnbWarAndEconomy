using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;

namespace WarAndEconomy.Equipment {
    /// <summary>Applies the shared loot result once, compensating the entire inventory batch on failure.</summary>
    internal static class EquipmentBattleLootDelivery {
        /// <summary>Validates ownership, transfers selected instances, and only then commits personal outcomes.</summary>
        /// <param name="ledger">Persistent ownership of the two personal swords.</param>
        /// <param name="pool">Actual equipment instances; only a personal sword carries a soldier slot.</param>
        /// <param name="selected">Selected pool positions, not persistent soldier slots.</param>
        /// <param name="count">Reads the recipient's count of the exact item/modifier pair.</param>
        /// <param name="adjust">Adjusts the recipient's count of that exact pair.</param>
        /// <param name="error">Diagnostic information when validation, transfer, or compensation fails.</param>
        /// <returns>The transaction outcome; an already settled ledger never delivers again.</returns>
        internal static EquipmentTransferResult Apply(EquipmentBattleLedger ledger,
            IReadOnlyList<LootPoolItem> pool, IReadOnlyList<int> selected,
            Func<EquipmentElement, int> count, Action<EquipmentElement, int> adjust, out string error) {
            error = "";
            if (ledger.Settled) {
                return EquipmentTransferResult.Success;
            }
            var selection = new HashSet<int>(selected);
            if (selection.Count != selected.Count || selection.Any(index => index < 0 || index >= pool.Count)
                || pool.Any(item => item.Element.Item == null || item.SoldierSlot < -1 || item.SoldierSlot > 1)) {
                error = "Invalid shared loot selection.";
                return EquipmentTransferResult.Rejected;
            }
            for (int slot = 0; slot < 2; slot++) {
                int expected = ledger.State(slot) == EquipmentSoldierState.Killed ? 1 : 0;
                if (pool.Count(item => item.SoldierSlot == slot) != expected) {
                    error = "Personal sword identities do not match the confirmed deaths.";
                    return EquipmentTransferResult.Rejected;
                }
            }
            int[] ownSlots = selected.Select(index => pool[index].SoldierSlot).Where(slot => slot >= 0).ToArray();
            if (!ledger.CanCompleteLoot(ownSlots, out error)) {
                return EquipmentTransferResult.Rejected;
            }

            var stacks = new List<EquipmentElement>();
            var amounts = new List<int>();
            foreach (int index in selected) {
                EquipmentElement element = pool[index].Element;
                int stack = stacks.FindIndex(existing => existing.IsEqualTo(element));
                if (stack < 0) {
                    stacks.Add(element);
                    amounts.Add(1);
                }
                else {
                    amounts[stack]++;
                }
            }
            var before = new int[stacks.Count];
            try {
                for (int index = 0; index < stacks.Count; index++) {
                    before[index] = count(stacks[index]);
                    if (before[index] < 0 || (long)before[index] + amounts[index] > int.MaxValue) {
                        throw new InvalidOperationException("Invalid loot recipient count.");
                    }
                }
            }
            catch (Exception exception) {
                error = "Cannot validate the loot recipient: " + exception.Message;
                return EquipmentTransferResult.Rejected;
            }
            try {
                for (int index = 0; index < stacks.Count; index++) {
                    adjust(stacks[index], amounts[index]);
                }
                for (int index = 0; index < stacks.Count; index++) {
                    if (count(stacks[index]) != before[index] + amounts[index]) {
                        throw new InvalidOperationException("The shared loot batch did not produce the expected counts.");
                    }
                }
            }
            catch (Exception exception) {
                error = "Shared loot transfer failed: " + exception.Message;
                for (int index = stacks.Count - 1; index >= 0; index--) {
                    Restore(stacks[index], before[index], count, adjust);
                }
                try {
                    if (stacks.Where((element, index) => count(element) != before[index]).Any()) {
                        error += " Compensation is uncertain; load the original test save.";
                        return EquipmentTransferResult.RecoveryRequired;
                    }
                }
                catch (Exception recoveryException) {
                    error += " Cannot verify compensation: " + recoveryException.Message;
                    return EquipmentTransferResult.RecoveryRequired;
                }
                error += " Original counts restored.";
                return EquipmentTransferResult.RolledBack;
            }
            ledger.CompleteLoot(ownSlots);
            return EquipmentTransferResult.Success;
        }

        /// <summary>Attempts to restore an exact stack even if its update callback threw after changing it.</summary>
        private static void Restore(EquipmentElement element, int expected, Func<EquipmentElement, int> count,
            Action<EquipmentElement, int> adjust) {
            try {
                int delta = checked(expected - count(element));
                if (delta != 0) {
                    adjust(element, delta);
                }
            }
            catch (Exception) {
                // All original counts are verified after every compensation attempt.
            }
        }
    }
}
