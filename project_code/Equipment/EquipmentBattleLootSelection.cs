using System;
using System.Collections.Generic;
using System.Linq;

namespace WarAndEconomy.Equipment {
    /// <summary>One indivisible loot candidate valued by its base item, not by any quality modifier.</summary>
    /// <param name="Index">Position of the sword inside the shared pool.</param>
    /// <param name="Value">Base value of the underlying item; modifiers do not change it.</param>
    internal readonly record struct LootCandidate(int Index, int Value);

    /// <summary>Result of one settled loot selection: which pool indices the winner receives.</summary>
    internal sealed record LootSelection(IReadOnlyList<int> Selected, int TargetValue, int SumValue);

    /// <summary>Plans the single per-battle loot result for the player's cost-share rule.</summary>
    /// <remarks>
    /// Calculation without campaign or inventory access; randomness is supplied by the caller.
    /// Integer arithmetic keeps the target exact, and weighted order breaks equal-distance ties.
    /// </remarks>
    internal static class EquipmentBattleLootSelection {
        /// <summary>
        /// Selects the loot subset whose total value is closest to the configured share of the pool.
        /// </summary>
        /// <param name="pool">Indivisible candidates with non-negative base-item values.</param>
        /// <param name="sharePercent">Configured share in whole percent, expected within 10..100.</param>
        /// <param name="draw">
        /// Draws an integer in [0, bound); used for a weighted Fisher-Yates permutation so the
        /// random outcome stays reproducible and save-independent.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the pool is empty or too large for bitmasks, a candidate is negative,
        /// the share is out of range, or the supplied random draw is invalid.
        /// </exception>
        /// <returns>The deterministic selection closest to the target value.</returns>
        internal static LootSelection Select(IReadOnlyList<LootCandidate> pool, int sharePercent, Func<int, int> draw) {
            if (pool.Count == 0 || pool.Count >= 31) {
                throw new InvalidOperationException("The loot pool must contain between 1 and 30 candidates.");
            }
            if (sharePercent < EquipmentSettingsAccess.MinimumSharePercent || sharePercent > 100) {
                throw new InvalidOperationException("The loot share must be within 10..100 percent.");
            }
            if (pool.Any(candidate => candidate.Value < 0)) {
                throw new InvalidOperationException("Loot candidates require non-negative values.");
            }

            int totalValue = pool.Sum(candidate => candidate.Value);
            if (sharePercent == 100) {
                // A full share always delivers the whole pool without drawing random numbers.
                return new LootSelection(pool.Select(candidate => candidate.Index).ToArray(), totalValue, totalValue);
            }

            int targetValue = (int)(((long)totalValue * sharePercent + 50) / 100);
            int[] indices = WeightedRandomOrder(pool, draw);

            // Enumerate the weighted order, not the original order, so equally close subsets vary.
            // The caller supplies at most two prototype swords; this is not a campaign-wide loot solver.
            int bestSum = 0;
            List<int>? best = null;
            int bestDistance = int.MaxValue;
            for (int mask = 0; mask < (1 << pool.Count); mask++) {
                int sum = 0;
                for (int bit = 0; bit < pool.Count; bit++) {
                    if ((mask & (1 << bit)) != 0) {
                        sum += pool[indices[bit]].Value;
                    }
                }
                int distance = Math.Abs(sum - targetValue);
                bool forced = pool.Count == 1 && sum == pool[0].Value && sum > targetValue;
                if (best == null || distance < bestDistance || forced) {
                    bestDistance = distance;
                    bestSum = sum;
                    best = SelectedIds(mask, indices, pool);
                }
            }

            if (best != null) {
                return new LootSelection(best, targetValue, bestSum);
            }
            throw new InvalidOperationException("No loot subset could be selected.");
        }

        /// <summary>
        /// Permutes pool positions with probability proportional to item value, so expensive
        /// swords are likelier to enter the delivered subset without becoming an exclusive priority.
        /// </summary>
        private static int[] WeightedRandomOrder(IReadOnlyList<LootCandidate> pool, Func<int, int> draw) {
            int[] remaining = Enumerable.Range(0, pool.Count).ToArray();
            var order = new List<int>(pool.Count);
            for (int position = 0; position < remaining.Length; position++) {
                int totalWeight = 0;
                for (int cursor = position; cursor < remaining.Length; cursor++) {
                    totalWeight += pool[remaining[cursor]].Value;
                }
                if (totalWeight == 0) {
                    // Zero-value items keep their relative order instead of dividing by zero.
                    for (int cursor = position; cursor < remaining.Length; cursor++) {
                        order.Add(remaining[cursor]);
                    }
                    break;
                }
                int pick = draw(totalWeight);
                if (pick < 0 || pick >= totalWeight) {
                    throw new InvalidOperationException("The random draw must be within [0, bound).");
                }
                int chosen = position;
                int accumulated = 0;
                for (int cursor = position; cursor < remaining.Length; cursor++) {
                    accumulated += pool[remaining[cursor]].Value;
                    if (pick < accumulated) {
                        chosen = cursor;
                        break;
                    }
                }
                order.Add(remaining[chosen]);
                remaining[chosen] = remaining[position];
            }
            return order.ToArray();
        }

        /// <summary>Maps a weighted-order bitmask back to the original soldier identifiers.</summary>
        /// <param name="mask">The chosen subset in weighted order.</param>
        /// <param name="order">Positions of candidates in the weighted permutation.</param>
        /// <param name="pool">Candidates retaining their original soldier identifiers.</param>
        /// <returns>The selected original identifiers, not temporary pool positions.</returns>
        private static List<int> SelectedIds(int mask, IReadOnlyList<int> order, IReadOnlyList<LootCandidate> pool) {
            var indices = new List<int>(order.Count);
            for (int bit = 0; bit < order.Count; bit++) {
                if ((mask & (1 << bit)) != 0) {
                    indices.Add(pool[order[bit]].Index);
                }
            }
            return indices;
        }
    }
}
