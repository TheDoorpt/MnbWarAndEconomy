using System;
using System.Collections.Generic;
using TaleWorlds.Core;

namespace WarAndEconomy.Economy.FirstChain {
    /// <summary>Pure output filtering of the local production guard (plan §16.2).</summary>
    /// <remarks>
    /// The protected sword in the selected town is produced by the new smithy only; every other
    /// item, town, and transport stays untouched. The filter removes all matches, keeps the
    /// order, counts, and modifiers of the rest, and replaces the income with the sum of the
    /// local prices of the remaining units — never the base value of the selection.
    /// </remarks>
    internal static class WorkshopOutputFilter {
        /// <summary>Checks whether one production list must be filtered.</summary>
        /// <param name="items">The workshop production result; null never filters.</param>
        /// <param name="protectedItemId">The protected output string ID.</param>
        /// <returns>True when the list holds at least one protected pair.</returns>
        internal static bool HasProtected(List<EquipmentElement>? items, string protectedItemId) {
            if (items == null) {
                return false;
            }
            foreach (EquipmentElement element in items) {
                ItemObject? item = element.Item;
                if (item != null && string.Equals(item.StringId, protectedItemId, StringComparison.Ordinal)) {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Removes every protected pair and recomputes the income from the rest.</summary>
        /// <param name="items">The production list to filter in place.</param>
        /// <param name="income">The income replaced by the sum of the remaining unit prices.</param>
        /// <param name="protectedItemId">The protected output string ID.</param>
        /// <param name="priceOf">The local price of one remaining element per unit.</param>
        /// <returns>The number of removed units.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is missing.</exception>
        /// <exception cref="OverflowException">Thrown when the remaining sum overflows; the caller keeps both results.</exception>
        internal static int Apply(List<EquipmentElement>? items, ref int income, string protectedItemId,
            Func<EquipmentElement, int> priceOf) {
            if (items == null) {
                throw new ArgumentNullException(nameof(items));
            }
            if (priceOf == null) {
                throw new ArgumentNullException(nameof(priceOf));
            }
            int removed = 0;
            for (int index = items.Count - 1; index >= 0; index--) {
                ItemObject? item = items[index].Item;
                if (item != null && string.Equals(item.StringId, protectedItemId, StringComparison.Ordinal)) {
                    items.RemoveAt(index);
                    removed++;
                }
            }
            long total = 0;
            foreach (EquipmentElement element in items) {
                total += priceOf(element);
            }
            if (total > int.MaxValue || total < int.MinValue) {
                throw new OverflowException("The filtered income overflows the game integer range.");
            }
            income = (int)total;
            return removed;
        }
    }
}