using System;
using System.Collections.Generic;
using WarAndEconomy.Items;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>The outcome categories of one upgrade commit attempt.</summary>
    internal enum TroopUpgradeCommitResult {
        /// <summary>Every step completed and was verified.</summary>
        Success,

        /// <summary>The commit was refused before any change; the world is untouched.</summary>
        Rejected,

        /// <summary>A change was compensated and the original state was proven restored.</summary>
        RolledBack,

        /// <summary>The outcome is uncertain; retries and cleanup are forbidden until the original save is loaded.</summary>
        RecoveryRequired
    }

    /// <summary>The narrow world operations one upgrade commit needs, isolated for testing.</summary>
    /// <remarks>
    /// The game implementation reads and mutates the real campaign; unit tests supply managed
    /// fakes. Every mutation is followed by an explicit verification read inside the commit, so
    /// an adapter that lies about success cannot finalize an operation.
    /// </remarks>
    internal interface ITroopUpgradeWorld {
        /// <summary>Re-reads the expected-world snapshot for the staleness check.</summary>
        /// <param name="variantSignature">The variant signature the preview was bound to.</param>
        /// <returns>The current snapshot.</returns>
        TroopUpgradeSnapshot ReadSnapshot(string variantSignature);

        /// <summary>Checks whether the operation ID was already applied to the registry.</summary>
        /// <param name="operationId">The ID of the operation about to run.</param>
        /// <returns>True when a previous commit already finalized this operation.</returns>
        bool IsOperationApplied(long operationId);

        /// <summary>Reads the current physical count of one exact stack.</summary>
        /// <param name="key">The exact item/modifier pair.</param>
        /// <returns>The current count; never negative in a valid world.</returns>
        int CountItem(ItemStackKey key);

        /// <summary>Changes one exact stack by the signed delta.</summary>
        /// <param name="key">The exact item/modifier pair.</param>
        /// <param name="delta">The signed amount; negative removes items.</param>
        void AdjustItem(ItemStackKey key, int delta);

        /// <summary>Removes N healthy source troops from the main party roster.</summary>
        /// <param name="count">The number of healthy source soldiers to remove.</param>
        /// <remarks>The game implementation uses AddToCounts with zero wounded and zero XP change.</remarks>
        void RemoveSourceTroops(int count);

        /// <summary>Adds N source troops back; the deterministic inverse of a roster removal.</summary>
        /// <param name="count">The number of source soldiers to restore.</param>
        void AddSourceTroops(int count);

        /// <summary>Adds N target troops to the main party roster.</summary>
        /// <param name="count">The number of target soldiers to add.</param>
        /// <remarks>The game implementation uses AddToCounts with zero wounded and zero XP change.</remarks>
        void AddTargetTroops(int count);

        /// <summary>Removes N target troops back; the deterministic inverse of a target addition.</summary>
        /// <param name="count">The number of target soldiers to remove.</param>
        void RemoveTargetTroops(int count);

        /// <summary>Reads the source and target roster totals and wounded counts for verification.</summary>
        /// <returns>The tuple of (sourceTotal, sourceWounded, targetTotal, targetWounded).</returns>
        (int SourceTotal, int SourceWounded, int TargetTotal, int TargetWounded) ReadRosters();

        /// <summary>Reads the current hero gold.</summary>
        /// <returns>The current gold as a wide value.</returns>
        long ReadGold();

        /// <summary>Pays the batch once; skipped entirely for a zero amount.</summary>
        /// <param name="amount">The positive batch price; zero means no call.</param>
        /// <remarks>The game implementation calls GiveGoldAction exactly once with a positive amount.</remarks>
        void PayGold(long amount);

        /// <summary>Notifies the upgraded troop group once after the data is finalized.</summary>
        /// <param name="count">The number of upgraded soldiers.</param>
        /// <remarks>The game implementation fires CampaignEventDispatcher.OnPlayerUpgradedTroops.</remarks>
        void NotifyUpgraded(int count);

        /// <summary>Applies the slot changes, returns replaced items, and records the operation ID.</summary>
        /// <param name="plans">The per-soldier keep/take/return plans in stable order.</param>
        /// <param name="operationId">The ID that marks these plans as applied.</param>
        void ApplyRegistryChanges(IReadOnlyList<SoldierAllocationPlan> plans, long operationId);
    }

    /// <summary>Applies one first-upgrade preview in the fixed order of plan §11.3 with compensation.</summary>
    /// <remarks>
    /// The order is: duplicate and staleness checks, item takes, the roster swap, registry slot
    /// changes with returns, the single deferred payment, and the final notification. An item or
    /// roster failure is compensated when the original state can be proven; an uncertain payment,
    /// return, or notification becomes RecoveryRequired without repeating any step.
    /// </remarks>
    internal static class TroopUpgradeCommit {
        /// <summary>Applies one previewed upgrade operation.</summary>
        /// <param name="preview">The immutable preview with its snapshot binding.</param>
        /// <param name="operationId">The unique positive operation ID for this commit.</param>
        /// <param name="world">The world adapter performing the real reads and mutations.</param>
        /// <param name="error">The refusal, failure, or recovery diagnostic.</param>
        /// <returns>The commit outcome category.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the preview or world is missing.</exception>
        internal static TroopUpgradeCommitResult Apply(TroopUpgradePreview preview, long operationId,
            ITroopUpgradeWorld world, out string error) {
            error = "";
            if (preview == null) {
                throw new ArgumentNullException(nameof(preview));
            }
            if (world == null) {
                throw new ArgumentNullException(nameof(world));
            }
            if (operationId < 1) {
                error = "InvalidOperationId:" + operationId;
                return TroopUpgradeCommitResult.Rejected;
            }
            if (world.IsOperationApplied(operationId)) {
                error = "AlreadyApplied:" + operationId;
                return TroopUpgradeCommitResult.Rejected;
            }
            TroopUpgradeSnapshot actual = world.ReadSnapshot(preview.Snapshot.VariantSignature);
            if (!TroopUpgradeCalculation.MatchesSnapshot(preview.Snapshot, actual, out string staleField)) {
                error = "StalePlan:" + staleField + "; rebuild the preview instead of committing.";
                return TroopUpgradeCommitResult.Rejected;
            }
            TroopUpgradeRejection priceCheck = TroopUpgradeCalculation.CheckPrice(preview.UnitPrice,
                preview.Count, actual.HeroGold, out long totalPrice);
            if (priceCheck != TroopUpgradeRejection.None) {
                error = "PriceRefused:" + priceCheck;
                return TroopUpgradeCommitResult.Rejected;
            }

            // Step 4: take the missing items, remembering every before-count for compensation.
            var before = new Dictionary<ItemStackKey, int>();
            var taken = new List<ItemStackKey>();
            try {
                foreach (SoldierAllocationPlan plan in preview.Plans) {
                    foreach (SlotAssignment assignment in plan.Take) {
                        if (!before.TryGetValue(assignment.Key, out int beforeCount)) {
                            beforeCount = world.CountItem(assignment.Key);
                            before[assignment.Key] = beforeCount;
                        }
                        if (beforeCount - taken.FindAll(key => key == assignment.Key).Count <= 0) {
                            TroopUpgradeCommitResult restore = Compensate(before, taken, world, out string restoreError);
                            error = "TakeRejected:" + assignment.Key.ToLockString()
                                + "; the stack ran out mid-commit. " + restoreError;
                            return restore;
                        }
                        world.AdjustItem(assignment.Key, -1);
                        taken.Add(assignment.Key);
                        if (world.CountItem(assignment.Key) != beforeCount - CountTaken(taken, assignment.Key)) {
                            TroopUpgradeCommitResult restore = Compensate(before, taken, world, out string restoreError2);
                            error = "TakeUnverified:" + assignment.Key.ToLockString() + ". " + restoreError2;
                            return restore;
                        }
                    }
                }
            }
            catch (Exception exception) {
                TroopUpgradeCommitResult restore = Compensate(before, taken, world, out string restoreError3);
                error = "TakeFailed:" + exception.Message + ". " + restoreError3;
                return restore;
            }

            // Step 5: swap the roster; a failed swap is reversed and the items are returned.
            (int SourceTotal, int SourceWounded, int TargetTotal, int TargetWounded) rostersBefore = world.ReadRosters();
            try {
                world.RemoveSourceTroops(preview.Count);
                world.AddTargetTroops(preview.Count);
            }
            catch (Exception exception) {
                if (!ReverseRoster(world, rostersBefore, out string reverseError)) {
                    error = "RosterSwapFailed:" + exception.Message + "; reverse failed: " + reverseError;
                    return TroopUpgradeCommitResult.RecoveryRequired;
                }
                TroopUpgradeCommitResult restore = Compensate(before, taken, world, out string restoreError);
                error = "RosterSwapFailed:" + exception.Message + "; the roster was restored. " + restoreError;
                return restore == TroopUpgradeCommitResult.Success ? TroopUpgradeCommitResult.RolledBack : restore;
            }
            (int SourceTotal, int SourceWounded, int TargetTotal, int TargetWounded) rostersAfter = world.ReadRosters();
            if (rostersAfter.SourceTotal != rostersBefore.SourceTotal - preview.Count
                || rostersAfter.SourceWounded != rostersBefore.SourceWounded
                || rostersAfter.TargetTotal != rostersBefore.TargetTotal + preview.Count
                || rostersAfter.TargetWounded != rostersBefore.TargetWounded) {
                error = "RosterSwapUnverified; the roster does not match the planned swap.";
                return TroopUpgradeCommitResult.RecoveryRequired;
            }

            // Step 6: apply the registry slots and returns; an uncertain return blocks retries.
            try {
                world.ApplyRegistryChanges(preview.Plans, operationId);
            }
            catch (Exception exception) {
                error = "RegistryApplyFailed:" + exception.Message + "; items, roster, and slots are uncertain.";
                return TroopUpgradeCommitResult.RecoveryRequired;
            }

            // Step 7: the single deferred payment; an unknown outcome never repeats the charge.
            if (totalPrice > 0) {
                long goldBefore = world.ReadGold();
                try {
                    world.PayGold(totalPrice);
                }
                catch (Exception exception) {
                    error = "PaymentFailed:" + exception.Message + "; do not repeat the payment; load the original test save.";
                    return TroopUpgradeCommitResult.RecoveryRequired;
                }
                if (world.ReadGold() != goldBefore - totalPrice) {
                    error = "PaymentUnverified; the gold did not decrease by exactly the batch price.";
                    return TroopUpgradeCommitResult.RecoveryRequired;
                }
            }

            // Step 8: the final notification runs once after the data is fixed.
            try {
                world.NotifyUpgraded(preview.Count);
            }
            catch (Exception exception) {
                error = "NotifyFailed:" + exception.Message + "; the operation is finalized but the notification failed.";
                return TroopUpgradeCommitResult.RecoveryRequired;
            }
            return TroopUpgradeCommitResult.Success;
        }

        /// <summary>Restores every taken stack to its before-count and verifies the restoration.</summary>
        private static TroopUpgradeCommitResult Compensate(Dictionary<ItemStackKey, int> before,
            List<ItemStackKey> taken, ITroopUpgradeWorld world, out string error) {
            error = "";
            if (taken.Count == 0) {
                return TroopUpgradeCommitResult.Rejected;
            }
            try {
                foreach (KeyValuePair<ItemStackKey, int> entry in before) {
                    int difference = checked(entry.Value - world.CountItem(entry.Key));
                    if (difference != 0) {
                        world.AdjustItem(entry.Key, difference);
                    }
                }
                foreach (KeyValuePair<ItemStackKey, int> entry in before) {
                    if (world.CountItem(entry.Key) != entry.Value) {
                        error = "ItemRestoreUnverified:" + entry.Key.ToLockString();
                        return TroopUpgradeCommitResult.RecoveryRequired;
                    }
                }
            }
            catch (Exception exception) {
                error = "ItemRestoreFailed:" + exception.Message;
                return TroopUpgradeCommitResult.RecoveryRequired;
            }
            return TroopUpgradeCommitResult.RolledBack;
        }

        /// <summary>Attempts the deterministic inverse of the roster swap and verifies it.</summary>
        /// <remarks>
        /// The reverse reads the current roster first and undoes exactly the part that was
        /// applied, so a failure inside the second native call cannot over-reverse the first.
        /// </remarks>
        private static bool ReverseRoster(ITroopUpgradeWorld world,
            (int SourceTotal, int SourceWounded, int TargetTotal, int TargetWounded) expected, out string error) {
            error = "";
            try {
                (int SourceTotal, int SourceWounded, int TargetTotal, int TargetWounded) current = world.ReadRosters();
                if (current.SourceTotal < expected.SourceTotal) {
                    world.AddSourceTroops(expected.SourceTotal - current.SourceTotal);
                }
                if (current.TargetTotal > expected.TargetTotal) {
                    world.RemoveTargetTroops(current.TargetTotal - expected.TargetTotal);
                }
            }
            catch (Exception exception) {
                error = exception.Message;
                return false;
            }
            (int SourceTotal, int SourceWounded, int TargetTotal, int TargetWounded) actual = world.ReadRosters();
            if (actual != expected) {
                error = "RosterRestoreUnverified";
                return false;
            }
            return true;
        }

        /// <summary>Counts how many units of one key were taken so far in this commit.</summary>
        private static int CountTaken(List<ItemStackKey> taken, ItemStackKey key) {
            int count = 0;
            foreach (ItemStackKey entry in taken) {
                if (entry == key) {
                    count++;
                }
            }
            return count;
        }
    }
}
