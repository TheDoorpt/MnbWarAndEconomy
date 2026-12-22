using System;
using System.Collections.Generic;
using System.Linq;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>One runtime binding between a persistent record and a battle descriptor.</summary>
    /// <param name="SoldierId">The persistent record ID.</param>
    /// <param name="DescriptorSeed">The unique battle-local troop descriptor.</param>
    internal sealed record IndividualBinding(int SoldierId, int DescriptorSeed);

    /// <summary>One healthy record candidate for the per-troop battle binding.</summary>
    /// <param name="SoldierId">The persistent record ID.</param>
    /// <param name="TroopId">The troop type the record tracks.</param>
    internal readonly record struct BindingSoldierCandidate(int SoldierId, string TroopId);

    /// <summary>One healthy battle descriptor candidate for the per-troop battle binding.</summary>
    /// <param name="Seed">The unique battle-local troop descriptor seed.</param>
    /// <param name="TroopId">The troop type the descriptor belongs to.</param>
    internal readonly record struct BindingDescriptorCandidate(int Seed, string TroopId);

    /// <summary>Per-troop binding of healthy records to healthy battle descriptors.</summary>
    /// <remarks>
    /// Plan §12.2 requires an exact match between records and battle descriptors, but the registry
    /// legitimately holds phantom records after departures that carry no per-record event
    /// (desertion and dismissal are outside the first scope). This glue therefore binds within each
    /// tracked troop type and caps the candidate records by the live descriptor count in the stable
    /// SoldierId order, mirroring the live-roster cap of the upgrade pool. Binding per type also
    /// keeps an equipped target record from receiving an unequipped source agent's descriptor and
    /// vice versa. The pure <see cref="TryBind"/> core stays strict; the prepared per-type input is
    /// validated there.
    /// </remarks>
    internal static class IndividualBattleBindingRouter {
        /// <summary>Builds or re-checks the per-troop bindings of one battle roster.</summary>
        /// <param name="healthySoldiers">The healthy tracked records with their troop types.</param>
        /// <param name="healthyDescriptors">The healthy battle descriptors with their troop types.</param>
        /// <param name="woundedCount">The number of wounded tracked soldiers in the roster.</param>
        /// <param name="hasExistingBindings">Whether this battle already has confirmed bindings.</param>
        /// <param name="existing">The existing bindings; empty when none exist yet.</param>
        /// <param name="bindings">The resulting bindings in stable order; empty on refusal.</param>
        /// <param name="error">The structured refusal reason, empty on success.</param>
        /// <returns>True when every tracked type can be bound or its existing bindings still hold.</returns>
        /// <summary>The per-troop candidate lists and the per-type seed validation.</summary>
        /// <param name="healthySoldiers">The healthy tracked records with their troop types.</param>
        /// <param name="healthyDescriptors">The healthy battle descriptors with their troop types.</param>
        /// <param name="woundedCount">The number of wounded tracked soldiers in the roster.</param>
        /// <param name="hasExistingBindings">Whether this battle already has confirmed bindings.</param>
        /// <param name="existing">The existing bindings; empty when none exist yet.</param>
        /// <param name="bindings">The resulting bindings in stable order; empty on refusal.</param>
        /// <param name="error">The structured refusal reason, empty on success.</param>
        /// <returns>True when every tracked type can be bound or its existing bindings still hold.</returns>
        internal static bool TryBind(IReadOnlyList<BindingSoldierCandidate> healthySoldiers,
            IReadOnlyList<BindingDescriptorCandidate> healthyDescriptors,
            int woundedCount, bool hasExistingBindings, IReadOnlyList<IndividualBinding> existing,
            out IReadOnlyList<IndividualBinding> bindings, out string error) {
            bindings = Array.Empty<IndividualBinding>();
            error = "";
            if (healthySoldiers == null) {
                throw new ArgumentNullException(nameof(healthySoldiers));
            }
            if (healthyDescriptors == null) {
                throw new ArgumentNullException(nameof(healthyDescriptors));
            }
            if (woundedCount < 0) {
                error = "The wounded count is negative.";
                return false;
            }
            if (healthyDescriptors.Count == 0) {
                error = "No healthy tracked soldiers to bind.";
                return false;
            }

            // Collect the per-troop candidate lists and the record-to-troop map.
            var soldiersByTroop = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            var troopById = new Dictionary<int, string>();
            foreach (BindingSoldierCandidate candidate in healthySoldiers) {
                if (!soldiersByTroop.TryGetValue(candidate.TroopId, out List<int>? ids)) {
                    ids = new List<int>();
                    soldiersByTroop.Add(candidate.TroopId, ids);
                }
                if (ids.Contains(candidate.SoldierId) || troopById.ContainsKey(candidate.SoldierId)) {
                    error = "A tracked soldier appears twice in the binding list.";
                    return false;
                }
                ids.Add(candidate.SoldierId);
                troopById.Add(candidate.SoldierId, candidate.TroopId);
            }

            var seedsByTroop = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (BindingDescriptorCandidate descriptor in healthyDescriptors) {
                if (!seedsByTroop.TryGetValue(descriptor.TroopId, out List<int>? seeds)) {
                    seeds = new List<int>();
                    seedsByTroop.Add(descriptor.TroopId, seeds);
                }
                seeds.Add(descriptor.Seed);
            }

            // Bind within each tracked type, capping the candidates by the live descriptor count.
            // The registry may hold phantom records after departures (no per-record event exists),
            // so a record surplus is the known limitation, not a refusal. Binding per type also
            // prevents an equipped target record from receiving an unequipped source agent's
            // descriptor and vice versa.
            var result = new List<IndividualBinding>();
            foreach (KeyValuePair<string, List<int>> group in seedsByTroop) {
                int[] sortedSeeds = group.Value.OrderBy(seed => seed).ToArray();
                if (sortedSeeds.Any(seed => seed <= 0) || sortedSeeds.Distinct().Count() != sortedSeeds.Length) {
                    error = "The battle roster has duplicated or invalid healthy descriptors for " + group.Key + ".";
                    return false;
                }
                if (!soldiersByTroop.TryGetValue(group.Key, out List<int>? typeSoldiers)
                    || typeSoldiers.Count == 0) {
                    error = "The battle roster holds " + group.Key + " without matching records.";
                    return false;
                }
                // Cap the candidates by the live descriptor count in the stable order.
                List<int> capped = typeSoldiers.OrderBy(id => id).Take(sortedSeeds.Length).ToList();

                // Filter the existing bindings to the current type subset.
                var existingSubset = new List<IndividualBinding>();
                if (hasExistingBindings && existing != null) {
                    foreach (IndividualBinding entry in existing) {
                        if (troopById.TryGetValue(entry.SoldierId, out string? boundTroop)
                            && string.Equals(boundTroop, group.Key, StringComparison.Ordinal)) {
                            existingSubset.Add(entry);
                        }
                    }
                }
                if (!IndividualBattleBinding.TryBind(capped, sortedSeeds, woundedCount, hasExistingBindings,
                    existingSubset, out IReadOnlyList<IndividualBinding> typeBindings, out string typeError)) {
                    error = typeError;
                    return false;
                }
                result.AddRange(typeBindings);
            }
            result.Sort((left, right) => left.SoldierId.CompareTo(right.SoldierId));
            bindings = result;
            return true;
        }
    }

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