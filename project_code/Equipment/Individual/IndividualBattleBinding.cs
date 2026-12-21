using System;
using System.Collections.Generic;
using System.Linq;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>One runtime binding between a persistent record and a battle descriptor.</summary>
    /// <param name="SoldierId">The persistent record ID.</param>
    /// <param name="DescriptorSeed">The unique battle-local troop descriptor.</param>
    internal sealed record IndividualBinding(int SoldierId, int DescriptorSeed);

    /// <summary>Pure pre-spawn binding of healthy records to unique battle descriptors.</summary>
    /// <remarks>
    /// Plan §12.2: healthy records bind in their stable order to the sorted unique descriptors
    /// before any agent spawns; a repeated preparation of the same roster keeps the confirmed
    /// bindings, and a rebuilt roster after the first binding is a diagnostic refusal instead
    /// of an automatic redistribution. Wounded records keep their kits and stay unbound;
    /// ambiguous partial recoveries refuse the entry (the caller checks the roster counts).
    /// </remarks>
    internal static class IndividualBattleBinding {
        /// <summary>Builds or re-checks the bindings of one battle roster.</summary>
        /// <param name="healthySoldierIds">The healthy record IDs in the stable plan order.</param>
        /// <param name="healthyDescriptors">The healthy battle descriptors from the finalized roster.</param>
        /// <param name="woundedCount">The number of wounded tracked soldiers in the roster.</param>
        /// <param name="hasExistingBindings">Whether this battle already has confirmed bindings.</param>
        /// <param name="existing">The existing bindings; empty when none exist yet.</param>
        /// <param name="bindings">The resulting bindings in stable order; empty on refusal.</param>
        /// <param name="error">The structured refusal reason, empty on success.</param>
        /// <returns>True when the roster can be bound or the existing bindings still hold.</returns>
        internal static bool TryBind(IReadOnlyList<int> healthySoldierIds, IReadOnlyList<int> healthyDescriptors,
            int woundedCount, bool hasExistingBindings, IReadOnlyList<IndividualBinding> existing,
            out IReadOnlyList<IndividualBinding> bindings, out string error) {
            bindings = Array.Empty<IndividualBinding>();
            error = "";
            if (healthySoldierIds == null) {
                throw new ArgumentNullException(nameof(healthySoldierIds));
            }
            if (healthyDescriptors == null) {
                throw new ArgumentNullException(nameof(healthyDescriptors));
            }
            if (woundedCount < 0) {
                error = "The wounded count is negative.";
                return false;
            }
            if (healthySoldierIds.Count == 0) {
                error = "No healthy tracked soldiers to bind.";
                return false;
            }
            if (healthySoldierIds.Distinct().Count() != healthySoldierIds.Count) {
                error = "A tracked soldier appears twice in the binding list.";
                return false;
            }
            int[] sortedSeeds = healthyDescriptors.OrderBy(seed => seed).ToArray();
            if (sortedSeeds.Any(seed => seed <= 0) || sortedSeeds.Distinct().Count() != sortedSeeds.Length
                || sortedSeeds.Length != healthySoldierIds.Count) {
                error = "The battle roster has missing, duplicated, or unexpected healthy descriptors.";
                return false;
            }

            // A repeated preparation of the same roster must not change confirmed bindings.
            if (hasExistingBindings) {
                if (existing == null || existing.Count != healthySoldierIds.Count) {
                    error = "The battle roster was rebuilt after the first binding.";
                    return false;
                }
                var existingById = new Dictionary<int, int>();
                foreach (IndividualBinding entry in existing) {
                    existingById[entry.SoldierId] = entry.DescriptorSeed;
                }
                var rechecked = new List<IndividualBinding>(existing.Count);
                foreach (int soldierId in healthySoldierIds.OrderBy(id => id)) {
                    if (!existingById.TryGetValue(soldierId, out int seed)) {
                        error = "The battle roster was rebuilt after the first binding.";
                        return false;
                    }
                    rechecked.Add(new IndividualBinding(soldierId, seed));
                }
                if (!rechecked.Select(entry => entry.DescriptorSeed).OrderBy(seed => seed)
                    .SequenceEqual(sortedSeeds)) {
                    error = "The battle roster was rebuilt after the first binding.";
                    return false;
                }
                bindings = rechecked;
                return true;
            }

            var result = new List<IndividualBinding>(healthySoldierIds.Count);
            int next = 0;
            foreach (int soldierId in healthySoldierIds.OrderBy(id => id)) {
                result.Add(new IndividualBinding(soldierId, sortedSeeds[next++]));
            }
            bindings = result;
            return true;
        }
    }
}