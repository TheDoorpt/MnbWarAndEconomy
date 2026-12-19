using System;

namespace WarAndEconomy.Items {
    /// <summary>
    /// Identifies one exact inventory stack by item and modifier IDs without quantity or price.
    /// </summary>
    /// <remarks>
    /// An empty modifier ID means "no modifier"; a custom <c>none</c> value is normalized on input.
    /// This key coexists with the legacy <c>SwordKey</c>; conversion is explicit at their boundary.
    /// </remarks>
    internal readonly record struct ItemStackKey(string ItemId, string ModifierId) {
        /// <summary>Creates a key and normalizes a null or <c>none</c> modifier to the empty string.</summary>
        /// <param name="itemId">The stable string ID of the base item; must not be null.</param>
        /// <param name="modifierId">The modifier string ID, <c>"none"</c>, or null for no modifier.</param>
        /// <returns>A normalized key ready for ordinal comparison and dictionary lookup.</returns>
        public static ItemStackKey Create(string itemId, string? modifierId) {
            string modifier = modifierId == null || string.Equals(modifierId, "none", StringComparison.Ordinal)
                ? ""
                : modifierId;
            return new ItemStackKey(itemId, modifier);
        }

        /// <summary>Returns the game lock string used by inventory lock data: item plus raw modifier suffix.</summary>
        /// <returns>The concatenated lock string for ordinal comparison against <c>GetInventoryLocks</c> entries.</returns>
        /// <remarks>
        /// The concatenation has no separator, so it can be ambiguous in theory (for example item
        /// <c>ironbe</c> with no modifier equals item <c>iron</c> with modifier <c>be</c>). Real game
        /// StringIds never collide this way, and the separator-free form is intentional because
        /// <c>GetInventoryLocks</c> itself stores <c>ItemId + ModifierId</c>; changing the format here
        /// would break the lock comparison.
        /// </remarks>
        public string ToLockString() {
            return ItemId + ModifierId;
        }
    }
}
