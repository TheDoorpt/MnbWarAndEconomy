using System;
using System.Collections.Generic;

namespace WarAndEconomy.Economy.FirstChain {
    /// <summary>The immutable snapshot of one started production cycle.</summary>
    /// <remarks>
    /// Plan §13.4: a running cycle uses its own saved inputs, outputs, and times; an XML change
    /// affects the next start only and never recreates the current cycle.
    /// </remarks>
    /// <param name="RecipeId">The recipe the cycle started from.</param>
    /// <param name="Inputs">The frozen input lines of this cycle.</param>
    /// <param name="Outputs">The frozen output lines of this cycle.</param>
    /// <param name="StartDay">The campaign day the cycle started on.</param>
    /// <param name="DurationDays">The frozen positive duration in whole days.</param>
    internal sealed record SmithyCycleSnapshot(
        string RecipeId,
        IReadOnlyList<SmithyRecipeItem> Inputs,
        IReadOnlyList<SmithyRecipeItem> Outputs,
        int StartDay,
        int DurationDays);

    /// <summary>Pure start and completion timing of the smithy production cycle.</summary>
    /// <remarks>
    /// Plan §18 P6: the minimal calculation of the start and the times; the hourly tick and the
    /// completion step belong to P8 and reuse this snapshot logic.
    /// </remarks>
    internal static class SmithyCycleCalculation {
        /// <summary>Builds the cycle snapshot when the inputs are fully available.</summary>
        /// <param name="recipe">The recipe to start.</param>
        /// <param name="currentDay">The current campaign day.</param>
        /// <param name="availableInputs">The available input counts by item ID.</param>
        /// <param name="snapshot">The frozen snapshot; default on refusal.</param>
        /// <param name="error">The structured refusal reason, empty on success.</param>
        /// <returns>True when the cycle may start now.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is missing.</exception>
        internal static bool TryStart(SmithyRecipe? recipe, int currentDay,
            IReadOnlyDictionary<string, int>? availableInputs, out SmithyCycleSnapshot? snapshot, out string error) {
            snapshot = null;
            error = "";
            if (recipe == null) {
                throw new ArgumentNullException(nameof(recipe));
            }
            if (availableInputs == null) {
                throw new ArgumentNullException(nameof(availableInputs));
            }
            if (recipe.DurationDays <= 0) {
                error = "The recipe duration is not positive.";
                return false;
            }
            if (currentDay < 0) {
                error = "The campaign day is negative.";
                return false;
            }
            foreach (SmithyRecipeItem input in recipe.Inputs) {
                if (!availableInputs.TryGetValue(input.ItemId, out int available) || available < input.Count) {
                    error = "Missing input " + input.ItemId + ": need " + input.Count + ", have "
                        + Math.Max(available, 0) + ".";
                    return false;
                }
            }
            snapshot = new SmithyCycleSnapshot(recipe.RecipeId, recipe.Inputs, recipe.Outputs,
                currentDay, recipe.DurationDays);
            return true;
        }

        /// <summary>Checks whether a started cycle is complete at the given day.</summary>
        /// <param name="snapshot">The frozen cycle snapshot.</param>
        /// <param name="currentDay">The current campaign day.</param>
        /// <returns>True when the completion day has arrived.</returns>
        internal static bool IsComplete(SmithyCycleSnapshot snapshot, int currentDay) {
            if (snapshot == null) {
                throw new ArgumentNullException(nameof(snapshot));
            }
            if (currentDay < 0) {
                throw new ArgumentOutOfRangeException(nameof(currentDay));
            }
            return currentDay >= snapshot.StartDay + snapshot.DurationDays;
        }

        /// <summary>Checks whether a frozen snapshot can still resolve every referenced item.</summary>
        /// <param name="snapshot">The frozen cycle snapshot.</param>
        /// <param name="itemExists">Resolves one item ID against the loaded catalog.</param>
        /// <returns>True when every input and output ID still resolves.</returns>
        /// <remarks>
        /// Plan §13.4: when an active-snapshot item no longer resolves, completion is forbidden
        /// with an explanation; the items are never substituted and the inputs are never returned
        /// while the output right stays open.
        /// </remarks>
        internal static bool SnapshotsResolve(SmithyCycleSnapshot snapshot, Func<string, bool> itemExists) {
            if (snapshot == null) {
                throw new ArgumentNullException(nameof(snapshot));
            }
            if (itemExists == null) {
                throw new ArgumentNullException(nameof(itemExists));
            }
            foreach (SmithyRecipeItem input in snapshot.Inputs) {
                if (!itemExists(input.ItemId)) {
                    return false;
                }
            }
            foreach (SmithyRecipeItem output in snapshot.Outputs) {
                if (!itemExists(output.ItemId)) {
                    return false;
                }
            }
            return true;
        }
    }
}