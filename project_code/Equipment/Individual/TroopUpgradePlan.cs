using System;
using System.Collections.Generic;
using WarAndEconomy.Items;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>The structured refusal of one upgrade preview or commit.</summary>
    internal enum TroopUpgradeRejection {
        None = 0,

        /// <summary>The inventory lock data could not be read; selection is disabled.</summary>
        LocksUnavailable,

        /// <summary>The target troop or its upgrade target list is outside the supported profile.</summary>
        UnsupportedTarget,

        /// <summary>No usable battle variant passed the structural checks.</summary>
        NoVariant,

        /// <summary>The world changed after the preview; rebuild it instead of committing.</summary>
        StalePlan,

        /// <summary>The same operation ID was already applied; never apply it twice.</summary>
        AlreadyApplied,

        /// <summary>The game upgrade price is negative; the model must not be duplicated or faked.</summary>
        NegativePrice,

        /// <summary>The batch price overflows the supported range.</summary>
        PriceOverflow,

        /// <summary>The hero cannot pay the batch price.</summary>
        InsufficientGold,

        /// <summary>The request would delete the last source stack with unresolved positive XP.</summary>
        LastStackXpUnresolved,

        /// <summary>The inventory cannot complete every selected kit.</summary>
        InfeasibleKit,
    }

    /// <summary>The immutable expected-world snapshot a preview is bound to.</summary>
    /// <param name="VariantSignature">The selected variant signature at selection time.</param>
    /// <param name="InventoryCounts">The touched inventory stack counts in key order.</param>
    /// <param name="SourceTotal">The source troop roster total at preview time.</param>
    /// <param name="SourceWounded">The source troop wounded count at preview time.</param>
    /// <param name="TargetTotal">The target troop roster total at preview time.</param>
    /// <param name="HeroGold">The hero gold at preview time.</param>
    /// <param name="RegistryRevision">The registry revision at preview time.</param>
    internal readonly record struct TroopUpgradeSnapshot(string VariantSignature,
        IReadOnlyList<KeyValuePair<ItemStackKey, int>> InventoryCounts,
        int SourceTotal, int SourceWounded, int TargetTotal, long HeroGold, long RegistryRevision);

    /// <summary>The immutable preview of one first-upgrade operation.</summary>
    /// <remarks>
    /// The preview only reads (plan §8.1): it names the exact soldiers, the selected variant
    /// signature, the keep/take/return assignments, the game price, and the zero-XP rule of the
    /// first upgrade. Committing passes the full plan, never just a number.
    /// </remarks>
    internal sealed class TroopUpgradePreview {
        /// <summary>Creates one preview.</summary>
        /// <param name="targetTroopId">The supported upgrade target troop ID.</param>
        /// <param name="count">The number of soldiers to upgrade.</param>
        /// <param name="plans">The per-soldier allocation plans in stable SoldierId order.</param>
        /// <param name="unitPrice">The normal game upgrade price for one soldier.</param>
        /// <param name="snapshot">The expected world the preview was built from.</param>
        internal TroopUpgradePreview(string targetTroopId, int count,
            IReadOnlyList<SoldierAllocationPlan> plans, long unitPrice, TroopUpgradeSnapshot snapshot) {
            TargetTroopId = targetTroopId;
            Count = count;
            Plans = plans;
            UnitPrice = unitPrice;
            Snapshot = snapshot;
        }

        /// <summary>The supported upgrade target troop ID.</summary>
        internal string TargetTroopId { get; }

        /// <summary>The number of soldiers to upgrade.</summary>
        internal int Count { get; }

        /// <summary>The per-soldier allocation plans in stable SoldierId order.</summary>
        internal IReadOnlyList<SoldierAllocationPlan> Plans { get; }

        /// <summary>The normal game upgrade price for one soldier; zero is valid.</summary>
        internal long UnitPrice { get; }

        /// <summary>The expected world the preview was built from.</summary>
        internal TroopUpgradeSnapshot Snapshot { get; }

        /// <summary>The checked total price of the batch.</summary>
        /// <exception cref="OverflowException">Thrown when the batch price overflows; callers pre-check it.</exception>
        internal long TotalPrice => checked(UnitPrice * Count);
    }

    /// <summary>Pure price, limit, and staleness rules of the first upgrade operation.</summary>
    /// <remarks>
    /// The price always comes from the game model adapter and is never recomputed here (plan
    /// §11.2); this class only validates it, applies the accepted batch limits, and compares the
    /// committed world with the preview snapshot.
    /// </remarks>
    internal static class TroopUpgradeCalculation {
        /// <summary>Validates the game price and computes the checked batch total.</summary>
        /// <param name="unitPrice">The per-soldier price read from the game model.</param>
        /// <param name="count">The requested number of soldiers.</param>
        /// <param name="heroGold">The hero gold at preview time.</param>
        /// <param name="totalPrice">The checked batch total; valid on success.</param>
        /// <returns>The structured rejection, or <see cref="TroopUpgradeRejection.None"/>.</returns>
        /// <remarks>A zero price is valid and skips the payment call entirely; a negative price
        /// means the model was misread and must not be clamped or replaced.</remarks>
        internal static TroopUpgradeRejection CheckPrice(long unitPrice, int count, long heroGold,
            out long totalPrice) {
            totalPrice = 0;
            if (count < 1) {
                return TroopUpgradeRejection.InfeasibleKit;
            }
            if (unitPrice < 0) {
                return TroopUpgradeRejection.NegativePrice;
            }
            try {
                totalPrice = checked(unitPrice * count);
            }
            catch (OverflowException) {
                return TroopUpgradeRejection.PriceOverflow;
            }
            if (unitPrice > 0 && totalPrice > heroGold) {
                return TroopUpgradeRejection.InsufficientGold;
            }
            return TroopUpgradeRejection.None;
        }

        /// <summary>Applies the last-stack XP limit of the prototype (plan §11.2).</summary>
        /// <param name="requestedCount">The requested number of soldiers.</param>
        /// <param name="sourceStackCount">The current total count of the source roster stack.</param>
        /// <param name="sourceStackXpHasPositiveRemainder">Whether deleting the last source row would drop positive XP.</param>
        /// <param name="effectiveCount">The capped count; valid on success.</param>
        /// <returns>The structured rejection, or <see cref="TroopUpgradeRejection.None"/>.</returns>
        /// <remarks>
        /// With a positive remainder the maximum leaves one recruit in the stack; the fate of the
        /// remainder is an open prototype limitation, not a new XP requirement.
        /// </remarks>
        internal static TroopUpgradeRejection CheckLastStackXp(int requestedCount, int sourceStackCount,
            bool sourceStackXpHasPositiveRemainder, out int effectiveCount) {
            effectiveCount = requestedCount;
            if (requestedCount < 1) {
                return TroopUpgradeRejection.InfeasibleKit;
            }
            if (!sourceStackXpHasPositiveRemainder) {
                return TroopUpgradeRejection.None;
            }
            int max = sourceStackCount - 1;
            if (requestedCount > max) {
                if (max < 1) {
                    return TroopUpgradeRejection.LastStackXpUnresolved;
                }
                effectiveCount = max;
                return TroopUpgradeRejection.None;
            }
            return TroopUpgradeRejection.None;
        }

        /// <summary>Compares the committed world with the preview snapshot before the first write.</summary>
        /// <param name="expected">The snapshot captured at preview time.</param>
        /// <param name="actual">The world re-read immediately before commit.</param>
        /// <param name="reason">The first differing field, empty when identical.</param>
        /// <returns>True when the world still matches the preview.</returns>
        /// <remarks>
        /// Any difference is a stale plan: the caller must rebuild the preview instead of silently
        /// swapping items, variants, or prices (plan §8.2 step 7).
        /// </remarks>
        internal static bool MatchesSnapshot(TroopUpgradeSnapshot expected, TroopUpgradeSnapshot actual,
            out string reason) {
            reason = "";
            if (!string.Equals(expected.VariantSignature, actual.VariantSignature, StringComparison.Ordinal)) {
                reason = "VariantSignature";
                return false;
            }
            if (expected.InventoryCounts.Count != actual.InventoryCounts.Count) {
                reason = "InventoryCount";
                return false;
            }
            for (int index = 0; index < expected.InventoryCounts.Count; index++) {
                KeyValuePair<ItemStackKey, int> left = expected.InventoryCounts[index];
                KeyValuePair<ItemStackKey, int> right = actual.InventoryCounts[index];
                if (left.Key != right.Key || left.Value != right.Value) {
                    reason = "InventoryStack:" + left.Key.ToLockString();
                    return false;
                }
            }
            if (expected.SourceTotal != actual.SourceTotal || expected.SourceWounded != actual.SourceWounded) {
                reason = "SourceRoster";
                return false;
            }
            if (expected.TargetTotal != actual.TargetTotal) {
                reason = "TargetRoster";
                return false;
            }
            if (expected.HeroGold != actual.HeroGold) {
                reason = "HeroGold";
                return false;
            }
            if (expected.RegistryRevision != actual.RegistryRevision) {
                reason = "RegistryRevision";
                return false;
            }
            return true;
        }
    }
}
