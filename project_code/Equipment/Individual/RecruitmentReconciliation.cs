using System;
using System.Collections.Generic;
using System.Linq;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>The fixed identifiers of the first-chain test profile.</summary>
    /// <remarks>
    /// The troop IDs match the agreed test branch (<c>imperial_recruit</c> →
    /// <c>imperial_infantryman</c>); the scenario ID distinguishes this registry from any
    /// future profile in the same campaign (plan §6.8).
    /// </remarks>
    internal static class FirstChainProfile {
        /// <summary>The persistent scenario ID written when the profile is activated.</summary>
        internal const string Id = "first_chain_t2";

        /// <summary>The recruitable source troop of the test branch.</summary>
        internal const string SourceTroopId = "imperial_recruit";

        /// <summary>The single supported upgrade target of the test branch.</summary>
        internal const string TargetTroopId = "imperial_infantryman";

        /// <summary>The agreed test sword the smithy recipe must produce.</summary>
        internal const string TestSwordItemId = "simple_sabre_sword_t2";
    }

    /// <summary>One volunteer cart entry with its troop ID and gold cost.</summary>
    /// <param name="TroopId">The stable troop string ID in the cart.</param>
    /// <param name="Cost">The gold cost of this single unit.</param>
    internal readonly record struct RecruitmentCartEntry(string TroopId, int Cost);

    /// <summary>The total and wounded counts of one troop type in the main party roster.</summary>
    /// <param name="Total">The full roster count including wounded.</param>
    /// <param name="Wounded">The wounded part of the roster count.</param>
    internal readonly record struct RecruitmentRosterCount(int Total, int Wounded);

    /// <summary>The precheck decision for one volunteer cart before the native confirm runs.</summary>
    internal enum RecruitmentPrecheckResult {
        /// <summary>The cart has no tracked recruit; the vanilla path proceeds untouched.</summary>
        Normal,

        /// <summary>The cart mixes in a ready target troop; reject the whole cart before any change.</summary>
        RejectCart,

        /// <summary>The cart contains tracked recruits; observe the call and reconcile after it.</summary>
        Track
    }

    /// <summary>Pure cart precheck and post-call reconciliation rules of the confirmed recruitment.</summary>
    /// <remarks>
    /// The accounting unit is one <c>RecruitmentVM.OnDone</c> call (plan §10.3): the precheck
    /// runs before the native mutation, the reconciliation compares roster and gold snapshots
    /// after it. Neither step touches the campaign; the behavior applies the decisions.
    /// </remarks>
    internal static class RecruitmentReconciliation {
        /// <summary>Decides how the profile treats one volunteer cart before the native confirm.</summary>
        /// <param name="cart">The cart entries in their current order.</param>
        /// <param name="sourceTroopId">The tracked recruitable troop ID.</param>
        /// <param name="targetTroopId">The tracked upgrade target troop ID.</param>
        /// <returns>The precheck decision.</returns>
        /// <remarks>
        /// A direct hire of the ready target troop would mix tracked and untracked soldiers of a
        /// supported type, so the whole cart is rejected instead of being cleaned silently;
        /// unrelated troop types stay on the vanilla path without records.
        /// </remarks>
        internal static RecruitmentPrecheckResult PrecheckCart(IReadOnlyList<RecruitmentCartEntry> cart,
            string sourceTroopId, string targetTroopId) {
            if (cart == null) {
                throw new ArgumentNullException(nameof(cart));
            }
            if (cart.Count == 0) {
                return RecruitmentPrecheckResult.Normal;
            }
            bool hasSource = false;
            foreach (RecruitmentCartEntry entry in cart) {
                if (string.Equals(entry.TroopId, targetTroopId, StringComparison.Ordinal)) {
                    return RecruitmentPrecheckResult.RejectCart;
                }
                if (string.Equals(entry.TroopId, sourceTroopId, StringComparison.Ordinal)) {
                    hasSource = true;
                }
            }
            return hasSource ? RecruitmentPrecheckResult.Track : RecruitmentPrecheckResult.Normal;
        }

        /// <summary>Reconciles the roster and gold snapshots after one confirmed recruitment call.</summary>
        /// <param name="cart">The observed cart entries from before the call.</param>
        /// <param name="sourceTroopId">The tracked recruitable troop ID.</param>
        /// <param name="targetTroopId">The tracked upgrade target troop ID.</param>
        /// <param name="before">The per-type roster counts from before the call.</param>
        /// <param name="after">The per-type roster counts from after the call.</param>
        /// <param name="goldBefore">The hero gold from before the call.</param>
        /// <param name="goldAfter">The hero gold from after the call.</param>
        /// <param name="recruitedCount">The confirmed number of new records to add; valid on success.</param>
        /// <param name="mismatch">The structured mismatch reason, empty on success.</param>
        /// <returns>True when the world matches the expected single-basket result.</returns>
        /// <remarks>
        /// Success requires: exactly the cart's recruits added, no target-troop additions, no
        /// wounded changes for either supported type, and one gold payment equal to the full
        /// basket cost. Any deviation is a mismatch and must block further operations instead
        /// of inventing records.
        /// </remarks>
        internal static bool TryReconcile(IReadOnlyList<RecruitmentCartEntry>? cart, string sourceTroopId,
            string targetTroopId, IReadOnlyDictionary<string, RecruitmentRosterCount>? before,
            IReadOnlyDictionary<string, RecruitmentRosterCount>? after,
            long goldBefore, long goldAfter, out int recruitedCount, out string mismatch) {
            recruitedCount = 0;
            mismatch = "";
            if (cart == null || before == null || after == null) {
                mismatch = "NullSnapshot";
                return false;
            }
            int expected = cart.Count(entry => string.Equals(entry.TroopId, sourceTroopId, StringComparison.Ordinal));
            long expectedCost = 0;
            foreach (RecruitmentCartEntry entry in cart) {
                expectedCost += entry.Cost;
            }
            RecruitmentRosterCount beforeSource = CountOf(before, sourceTroopId);
            RecruitmentRosterCount afterSource = CountOf(after, sourceTroopId);
            RecruitmentRosterCount beforeTarget = CountOf(before, targetTroopId);
            RecruitmentRosterCount afterTarget = CountOf(after, targetTroopId);
            if (afterSource.Total - beforeSource.Total != expected) {
                mismatch = "RecruitCountMismatch:expected=" + expected
                    + ":actual=" + (afterSource.Total - beforeSource.Total);
                return false;
            }
            if (afterSource.Wounded - beforeSource.Wounded != 0) {
                mismatch = "RecruitWoundedChanged:" + (afterSource.Wounded - beforeSource.Wounded);
                return false;
            }
            if (afterTarget.Total - beforeTarget.Total != 0 || afterTarget.Wounded - beforeTarget.Wounded != 0) {
                mismatch = "TargetTroopChanged:" + (afterTarget.Total - beforeTarget.Total) + "/"
                    + (afterTarget.Wounded - beforeTarget.Wounded);
                return false;
            }
            long goldDelta = goldAfter - goldBefore;
            if (goldDelta != -expectedCost) {
                mismatch = "GoldMismatch:expected=-" + expectedCost + ":actual=" + goldDelta;
                return false;
            }
            recruitedCount = expected;
            return true;
        }

        /// <summary>Reads one troop count with a zero default for absent types.</summary>
        private static RecruitmentRosterCount CountOf(IReadOnlyDictionary<string, RecruitmentRosterCount> counts,
            string troopId) {
            return counts.TryGetValue(troopId, out RecruitmentRosterCount value) ? value : default;
        }
    }
}
