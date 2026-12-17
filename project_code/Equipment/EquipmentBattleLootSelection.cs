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
    /// Pure calculation without randomness or inventory access so the same code serves
    /// settlement, diagnostics, and tests. All arithmetic uses integers to avoid float drift.
    /// </remarks>
    internal static class EquipmentBattleLootSelection {
        /// <summary>
        /// Selects the loot subset whose total value is closest to the configured share of the pool.
        /// </summary>
        /// <param name="pool">Indivisible candidates with non-negative base-item values.</param>
        /// <param name="sharePercent">Configured share in whole percent, expected within 0..100.</param>
        /// <param name="draw">
        /// Draws an integer in [0, bound); used for a weighted Fisher-Yates permutation so the
        /// random outcome stays reproducible and save-independent.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the pool is empty, a candidate is negative, or the share is out of range.
        /// </exception>
        /// <returns>The deterministic selection closest to the target value.</returns>
        internal static LootSelection Select(IReadOnlyList<LootCandidate> pool, int sharePercent, Func<int, int> draw) {
            if (pool.Count == 0) {
                throw new InvalidOperationException("The loot pool is empty.");
            }
            if (sharePercent < 0 || sharePercent > 100) {
                throw new InvalidOperationException("The loot share must be within 0..100 percent.");
            }
            if (pool.Any(candidate => candidate.Value < 0)) {
                throw new InvalidOperationException("Loot candidates require non-negative values.");
            }

            int totalValue = pool.Sum(candidate => candidate.Value);
            if (sharePercent == 100) {
                // A full share always delivers the whole pool without drawing random numbers.
                return new LootSelection(pool.Select(candidate => candidate.Index).ToArray(), totalValue, totalValue);
            }

            int targetValue = (totalValue * sharePercent + 50) / 100;
            int[] indices = WeightedRandomOrder(pool, draw);

            // Greedy accumulation in random order approximates a random subset near the target.
            var greedy = new List<int>();
            int greedySum = 0;
            foreach (int index in indices) {
                greedy.Add(index);
                greedySum += pool[index].Value;
                if (greedySum >= targetValue) {
                    break;
                }
            }

            // Exact nearest-sum subset search keeps the agreed "closest amount" rule.
            // With one candidate a below-target share still delivers it, so the winner is not left empty-handed.
            int bestSum = 0;
            List<int>? best = null;
            int bestDistance = int.MaxValue;
            for (int mask = 0; mask < (1 << pool.Count); mask++) {
                int sum = 0;
                for (int bit = 0; bit < pool.Count; bit++) {
                    if ((mask & (1 << bit)) != 0) {
                        sum += pool[bit].Value;
                    }
                }
                int distance = Math.Abs(sum - targetValue);
                bool forced = pool.Count == 1 && sum == pool[0].Value && sum > targetValue;
                if (best == null || distance < bestDistance || forced) {
                    bestDistance = distance;
                    bestSum = sum;
                    best = BitIndices(mask, pool.Count);
                }
            }

            if (best != null) {
                return new LootSelection(best, targetValue, bestSum);
            }
            return new LootSelection(greedy, targetValue, greedySum);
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

        /// <summary>Expands a bitmask into ascending pool indices.</summary>
        private static List<int> BitIndices(int mask, int count) {
            var indices = new List<int>(count);
            for (int bit = 0; bit < count; bit++) {
                if ((mask & (1 << bit)) != 0) {
                    indices.Add(bit);
                }
            }
            return indices;
        }
    }
}
