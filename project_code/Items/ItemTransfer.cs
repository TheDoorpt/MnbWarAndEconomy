using System;
using System.Collections.Generic;

namespace WarAndEconomy.Items {
    /// <summary>Distinguishes completed transfers, refused operations, compensated rollbacks, and uncertain recovery.</summary>
    internal enum ItemTransferResult {
        Success,
        Rejected,
        RolledBack,
        RecoveryRequired
    }

    /// <summary>One delta applied to one side of a two-sided transfer, keyed by the exact item/modifier pair.</summary>
    /// <param name="Side">Which inventory the delta belongs to.</param>
    /// <param name="Key">The exact item/modifier pair being moved.</param>
    /// <param name="Delta">Signed amount: negative removes, positive adds.</param>
    internal readonly record struct ItemTransferDelta(ItemTransferSide Side, ItemStackKey Key, int Delta);

    /// <summary>Selects which end of the transfer a delta belongs to.</summary>
    internal enum ItemTransferSide {
        Source,
        Destination
    }

    /// <summary>One expected stack state used to detect external changes before or during an operation.</summary>
    /// <param name="Side">Which inventory holds the stack.</param>
    /// <param name="Key">The exact item/modifier pair.</param>
    /// <param name="ExpectedCount">The count that must hold at validation time.</param>
    internal readonly record struct ItemTransferExpectation(ItemTransferSide Side, ItemStackKey Key, int ExpectedCount);

    /// <summary>
    /// Plans and applies a compensated two-sided item transfer between exact inventory adapters.
    /// </summary>
    /// <remarks>
    /// The whole package is validated against snapshots before the first write. When an update throws
    /// mid-operation, the caller compensates only the touched sides, verifies every expected count, and
    /// reports <see cref="ItemTransferResult.RecoveryRequired"/> when full restoration cannot be proven.
    /// </remarks>
    internal static class ItemTransfer {
        /// <summary>
        /// Plans a transfer of one exact pair from the source stack to the destination stack.
        /// </summary>
        /// <param name="source">Read-only snapshot of the source inventory.</param>
        /// <param name="destination">Read-only snapshot of the destination inventory.</param>
        /// <param name="key">The exact item/modifier pair to move.</param>
        /// <param name="count">How many units to move; must be positive.</param>
        /// <param name="plan">The validated plan, or null when refused.</param>
        /// <param name="error">The refusal reason with stable diagnostic wording.</param>
        /// <returns>True when the whole package passed pre-write validation.</returns>
        /// <remarks>
        /// A missing source stack is <c>InsufficientSource</c>; a missing destination is allowed and adds a
        /// new stack at write time. Overflow of either resulting count is <c>OverflowRejected</c>.
        /// </remarks>
        public static bool TryPlan(InventorySnapshot source, InventorySnapshot destination,
            ItemStackKey key, int count, out ItemTransferPlan? plan, out string error) {
            plan = null;
            error = "";
            if (source == null || destination == null) {
                error = "SnapshotMissing";
                return false;
            }
            if (count <= 0) {
                error = "InvalidCount";
                return false;
            }
            if (!source.TryGet(key, out InventoryStack sourceStack) || sourceStack.Count < count) {
                error = "InsufficientSource";
                return false;
            }
            if (sourceStack.IsLocked) {
                error = "LockedEquipment";
                return false;
            }
            bool destinationExists = destination.TryGet(key, out InventoryStack destinationStack);
            if (destinationExists && destinationStack.IsLocked) {
                error = "LockedEquipment";
                return false;
            }
            int destinationCount = destinationExists ? destinationStack.Count : 0;
            try {
                checked {
                    int newSource = sourceStack.Count - count;
                    int newDestination = destinationCount + count;
                }
            }
            catch (OverflowException) {
                error = "OverflowRejected";
                return false;
            }
            plan = new ItemTransferPlan(key, count,
                new[] {
                    new ItemTransferExpectation(ItemTransferSide.Source, key, sourceStack.Count),
                    new ItemTransferExpectation(ItemTransferSide.Destination, key, destinationCount),
                },
                sourceStack.Count, destinationCount);
            return true;
        }

        /// <summary>
        /// Applies a planned transfer through live count/adjust callbacks, validating before and after each write.
        /// </summary>
        /// <param name="plan">The plan validated against the pre-write snapshots.</param>
        /// <param name="countOf">Reads the current live amount of the exact pair on one side; a missing stack must return 0.</param>
        /// <param name="adjust">Changes the live amount by the signed delta on one side.</param>
        /// <param name="error">The refusal, failure, or recovery diagnostic.</param>
        /// <returns>The terminal outcome of the whole package.</returns>
        /// <remarks>
        /// A missing destination stack is expected to report count 0 through <c>countOf</c>, so
        /// creating a new stack at write time works.
        ///
        /// Lock re-validation is the caller's responsibility: this method only sees counts, not
        /// <c>IViewDataTracker</c> lock data. Callers must rebuild the inventory snapshot and reject a
        /// plan whose source or destination stack became locked after the preview was shown.
        ///
        /// This method has no re-entrancy protection. It assumes the game thread calls it once per
        /// committed operation; concurrent or repeated application of the same plan is the caller's
        /// bug to prevent (the operation guard in the upgrade and supply services must block re-entry).
        /// </remarks>
        public static ItemTransferResult Apply(ItemTransferPlan plan,
            Func<ItemTransferSide, ItemStackKey, int> countOf,
            Action<ItemTransferSide, ItemStackKey, int> adjust,
            out string error) {
            error = "";
            if (plan.Count <= 0) {
                error = "InvalidCount";
                return ItemTransferResult.Rejected;
            }
            // Re-read both sides live; the caller's snapshot may already be stale.
            if (!MatchesExpectations(plan, countOf, out error)) {
                return ItemTransferResult.Rejected;
            }
            // Recompute the expected totals in checked context. A stale plan whose live destination
            // would overflow is still an inventory mismatch, reported before any write.
            int expectedSourceAfter, expectedDestinationAfter;
            try {
                expectedSourceAfter = checked(plan.SourceBefore - plan.Count);
                expectedDestinationAfter = checked(plan.DestinationBefore + plan.Count);
            }
            catch (OverflowException) {
                error = "OverflowRejected";
                return ItemTransferResult.Rejected;
            }
            try {
                adjust(ItemTransferSide.Source, plan.Key, -plan.Count);
                if (countOf(ItemTransferSide.Source, plan.Key) != expectedSourceAfter
                    || countOf(ItemTransferSide.Destination, plan.Key) != plan.DestinationBefore) {
                    throw new InvalidOperationException("The source update did not produce the expected counts.");
                }
                adjust(ItemTransferSide.Destination, plan.Key, plan.Count);
                if (countOf(ItemTransferSide.Source, plan.Key) != expectedSourceAfter
                    || countOf(ItemTransferSide.Destination, plan.Key) != expectedDestinationAfter) {
                    throw new InvalidOperationException("The destination update did not produce the expected counts.");
                }
                return ItemTransferResult.Success;
            }
            catch (Exception exception) {
                error = "Item transfer failed: " + exception.Message;
                return Compensate(plan, countOf, adjust, ref error);
            }
        }

        /// <summary>Verifies that every side still matches its pre-write expectation.</summary>
        private static bool MatchesExpectations(ItemTransferPlan plan,
            Func<ItemTransferSide, ItemStackKey, int> countOf, out string error) {
            error = "";
            try {
                foreach (ItemTransferExpectation expectation in plan.Expectations) {
                    int actual = countOf(expectation.Side, expectation.Key);
                    if (actual != expectation.ExpectedCount) {
                        error = "InventoryChanged";
                        return false;
                    }
                }
                return true;
            }
            catch (Exception exception) {
                error = "Cannot read inventory; no transfer was started: " + exception.Message;
                return false;
            }
        }

        /// <summary>Restores only the sides this operation touched, then verifies all original expectations.</summary>
        /// <remarks>
        /// The destination is restored before the source so an exception during destination rollback cannot
        /// strand units that the source rollback would later re-add to a still-changed destination.
        /// A failing restore on one side must not skip the other: both are attempted, then verified.
        /// </remarks>
        private static ItemTransferResult Compensate(ItemTransferPlan plan,
            Func<ItemTransferSide, ItemStackKey, int> countOf,
            Action<ItemTransferSide, ItemStackKey, int> adjust,
            ref string error) {
            bool destinationRestoreFailed = !RestoreSide(ItemTransferSide.Destination, plan, countOf, adjust);
            bool sourceRestoreFailed = !RestoreSide(ItemTransferSide.Source, plan, countOf, adjust);
            try {
                if (MatchesExpectations(plan, countOf, out _) && !destinationRestoreFailed && !sourceRestoreFailed) {
                    error += " Original counts were restored.";
                    return ItemTransferResult.RolledBack;
                }
            }
            catch (Exception recoveryException) {
                error += " Recovery verification failed: " + recoveryException.Message;
            }
            error += " Recovery is uncertain. Do not retry; load the original test save.";
            return ItemTransferResult.RecoveryRequired;
        }

        /// <summary>Attempts compensation even when the inventory callback throws after changing the count.</summary>
        /// <returns>Whether the restore completed without an exception.</returns>
        private static bool RestoreSide(ItemTransferSide side, ItemTransferPlan plan,
            Func<ItemTransferSide, ItemStackKey, int> countOf,
            Action<ItemTransferSide, ItemStackKey, int> adjust) {
            int expected = side == ItemTransferSide.Source ? plan.SourceBefore : plan.DestinationBefore;
            try {
                int difference = checked(expected - countOf(side, plan.Key));
                if (difference != 0) {
                    adjust(side, plan.Key, difference);
                }
                return true;
            }
            catch (Exception) {
                // Both sides are still verified by the caller; an exception alone does not prove failed recovery.
                return false;
            }
        }
    }

    /// <summary>An immutable, fully validated transfer package prepared before the first write.</summary>
    /// <param name="Key">The exact item/modifier pair moved as one package.</param>
    /// <param name="Count">The positive amount moved from source to destination.</param>
    /// <param name="Expectations">The pre-write expected count of each touched side, used to detect staleness.</param>
    /// <param name="SourceBefore">The source count before this operation started writing.</param>
    /// <param name="DestinationBefore">The destination count before this operation started writing; 0 when new.</param>
    internal sealed record ItemTransferPlan(
        ItemStackKey Key,
        int Count,
        IReadOnlyList<ItemTransferExpectation> Expectations,
        int SourceBefore,
        int DestinationBefore);
}
