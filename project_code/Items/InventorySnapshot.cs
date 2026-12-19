using System;
using System.Collections.Generic;
using System.Linq;

namespace WarAndEconomy.Items {
    /// <summary>Describes one readable inventory stack of the snapshot adapter.</summary>
    /// <param name="Key">The exact item/modifier pair identifying the stack.</param>
    /// <param name="Count">The positive physical amount currently held.</param>
    /// <param name="IsLocked">Whether the game lock data forbids automatic dispensing of this stack.</param>
    /// <param name="OriginalOrder">The zero-based position of the stack in the source roster snapshot.</param>
    /// <remarks>
    /// The original order is preserved so the selection algorithm can use it as a stable tie-breaker;
    /// aggregating counts elsewhere must not reorder these entries.
    /// </remarks>
    internal readonly record struct InventoryStack(ItemStackKey Key, int Count, bool IsLocked, int OriginalOrder);

    /// <summary>
    /// A read-only snapshot of inventory stacks with lock state, stable order, and availability.
    /// </summary>
    /// <remarks>
    /// A snapshot never mutates the campaign. Callers rebuild it before preview and before commit.
    /// </remarks>
    internal sealed class InventorySnapshot {
        private readonly InventoryStack[] _stacks;
        private readonly Dictionary<ItemStackKey, int> _indexOfKey;

        private InventorySnapshot(InventoryStack[] stacks, Dictionary<ItemStackKey, int> indexOfKey) {
            _stacks = stacks;
            _indexOfKey = indexOfKey;
        }

        /// <summary>Builds a snapshot from raw stacks, validating order and rejecting duplicates or bad counts.</summary>
        /// <param name="stacks">Stacks in their original source order; each must have a positive count.</param>
        /// <returns>The validated snapshot.</returns>
        /// <exception cref="ArgumentException">Thrown when a count is not positive, IDs are null, or a key repeats.</exception>
        public static InventorySnapshot FromStacks(IReadOnlyList<InventoryStack> stacks) {
            if (stacks == null) {
                throw new ArgumentException("Stack list must not be null.", nameof(stacks));
            }
            var index = new Dictionary<ItemStackKey, int>(stacks.Count);
            for (int i = 0; i < stacks.Count; i++) {
                InventoryStack stack = stacks[i];
                if (stack.Count <= 0) {
                    throw new ArgumentException("Snapshot stacks must have positive counts.", nameof(stacks));
                }
                if (stack.OriginalOrder != i) {
                    throw new ArgumentException("Snapshot stacks must keep their original order.", nameof(stacks));
                }
                if (stack.Key.ItemId == null || stack.Key.ModifierId == null) {
                    throw new ArgumentException("Snapshot keys must not contain null IDs.", nameof(stacks));
                }
                if (index.ContainsKey(stack.Key)) {
                    throw new ArgumentException("Snapshot contains a duplicate item/modifier key.", nameof(stacks));
                }
                index.Add(stack.Key, i);
            }
            return new InventorySnapshot(stacks.ToArray(), index);
        }

        /// <summary>Returns the number of stacks in the snapshot.</summary>
        public int Count => _stacks.Length;

        /// <summary>Returns the stack at the given snapshot position.</summary>
        /// <param name="position">A zero-based position within <see cref="Count"/>.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown for positions outside the snapshot.</exception>
        public InventoryStack this[int position] {
            get {
                if (position < 0 || position >= _stacks.Length) {
                    throw new ArgumentOutOfRangeException(nameof(position));
                }
                return _stacks[position];
            }
        }

        /// <summary>Looks up a stack by its exact item/modifier key.</summary>
        /// <param name="key">The key to find.</param>
        /// <param name="stack">The matching stack, if present.</param>
        /// <returns>True when the snapshot contains the key.</returns>
        public bool TryGet(ItemStackKey key, out InventoryStack stack) {
            if (_indexOfKey.TryGetValue(key, out int position)) {
                stack = _stacks[position];
                return true;
            }
            stack = default;
            return false;
        }

        /// <summary>Returns the physical count available for the key, or zero when the key is absent.</summary>
        /// <param name="key">The key to count.</param>
        /// <returns>The stack amount, or 0.</returns>
        public int CountOf(ItemStackKey key) {
            return TryGet(key, out InventoryStack stack) ? stack.Count : 0;
        }

        /// <summary>Returns whether the exact pair is present and not locked.</summary>
        /// <param name="key">The key to check.</param>
        /// <returns>True when usable; a missing or locked stack returns false.</returns>
        public bool IsAvailable(ItemStackKey key) {
            return TryGet(key, out InventoryStack stack) && !stack.IsLocked && stack.Count > 0;
        }
    }
}
