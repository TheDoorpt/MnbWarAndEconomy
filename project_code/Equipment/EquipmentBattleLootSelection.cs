using System;
using System.Collections.Generic;
using System.Linq;

namespace WarAndEconomy.Equipment {
    /// <summary>One indivisible loot candidate valued by its base item, not by any quality modifier.</summary>
    /// <param name="Index">Position of the item inside the shared dead pool.</param>
    /// <param name="Value">Base value of the underlying item; modifiers do not change it.</param>
    internal readonly record struct LootCandidate(int Index, int Value);

    /// <summary>Result of one settled greedy loot selection for the winning player party.</summary>
    /// <param name="Selected">Candidate identifiers delivered in descending value order.</param>
    /// <param name="TargetValue">Share of the pool value the algorithm aimed for.</param>
    /// <param name="SumValue">Actual delivered value; the last item may exceed the target.</param>
    internal sealed record LootSelection(IReadOnlyList<int> Selected, decimal TargetValue, long SumValue);

    /// <summary>Plans the single per-battle loot result using the agreed greedy share rule.</summary>
    /// <remarks>
    /// Sorts the whole pool from the most to the least expensive item and takes items one by
    /// one until the running sum exceeds the target share. If even the most expensive item
    /// exceeds the target, that single item is taken so the winner never ends with nothing.
    /// The target may be fractional and is not rounded; the algorithm stops on the first
    /// item that passes it. Calculation is deterministic and needs no randomness or campaign.
    /// </remarks>
    internal static class EquipmentBattleLootSelection {
        /// <summary>
        /// Selects the loot subset by the greedy expensive-to-cheap share rule.
        /// </summary>
        /// <param name="pool">Indivisible candidates with non-negative base-item values.</param>
        /// <param name="sharePercent">Configured share in whole percent, expected within 1..100.</param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when candidate values or identifiers are invalid, or the share is out of range.
        /// </exception>
        /// <returns>The selected candidate indices and their value, stopping on the first item past the target.</returns>
        internal static LootSelection Select(IReadOnlyList<LootCandidate> pool, int sharePercent) {
            if (sharePercent < 1 || sharePercent > 100) {
                throw new InvalidOperationException("The loot share must be within 1..100 percent.");
            }
            if (pool.Any(candidate => candidate.Value < 0 || candidate.Index < 0)
                || pool.Select(candidate => candidate.Index).Distinct().Count() != pool.Count) {
                throw new InvalidOperationException("Loot candidates require non-negative values and unique non-negative identifiers.");
            }

            // Target is share/100 of the total pool value; it may be fractional but is compared
            // against integer running sums without rounding, as agreed for this rule.
            long totalValue = pool.Sum(candidate => (long)candidate.Value);
            decimal targetValue = totalValue * (decimal)sharePercent / 100;
            if (sharePercent == 100) {
                return new LootSelection(pool.Select(candidate => candidate.Index).ToArray(), targetValue, totalValue);
            }

            // Take the most expensive items first, in descending value; ties keep stable pool order.
            LootCandidate[] ordered = pool
                .OrderByDescending(candidate => candidate.Value)
                .ThenBy(candidate => candidate.Index)
                .ToArray();

            var selected = new List<int>();
            long sum = 0;
            foreach (LootCandidate candidate in ordered) {
                selected.Add(candidate.Index);
                sum += candidate.Value;
                // Stop on the first item that meets or exceeds the target. A single-item target
                // is always satisfied, so a lone cheap sword is still delivered (no-zero-loot rule).
                if (sum >= targetValue) {
                    break;
                }
            }
            return new LootSelection(selected, targetValue, sum);
        }

        /// <summary>Returns the reciprocal survivor share in whole percent, clamped to 1..100.</summary>
        /// <param name="living">All living fighters of the winning side, including wounded fighters and heroes.</param>
        /// <returns>The existing whole-percent representation of 1/N.</returns>
        internal static int SurvivorSharePercent(long living) {
            if (living <= 0) {
                throw new InvalidOperationException("A winning side must have at least one surviving fighter.");
            }
            int percent = (int)Math.Round(100.0 / living);
            return percent < 1 ? 1 : percent;
        }
    }
}
