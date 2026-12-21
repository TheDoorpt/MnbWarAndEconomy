using System;
using System.Collections.Generic;

namespace WarAndEconomy.Economy.FirstChain {
    /// <summary>The narrow stock reads and mutations the production steps need.</summary>
    /// <remarks>
    /// The interface isolates the smithy stocks so the tests drive the real service with a
    /// managed fake, mirroring the upgrade commit world pattern.
    /// </remarks>
    internal interface ISmithyStockWorld {
        /// <summary>Reads the current available count of one input item.</summary>
        /// <param name="itemId">The stable item string ID.</param>
        /// <returns>The available count; zero when absent.</returns>
        int ReadInput(string itemId);

        /// <summary>Reads the current available count of one output item.</summary>
        /// <param name="itemId">The stable item string ID.</param>
        /// <returns>The available count; zero when absent.</returns>
        int ReadOutput(string itemId);

        /// <summary>Changes one input count by the signed delta.</summary>
        /// <param name="itemId">The stable item string ID.</param>
        /// <param name="delta">The signed change; negative consumes.</param>
        void ChangeInput(string itemId, int delta);

        /// <summary>Changes one output count by the signed delta.</summary>
        /// <param name="itemId">The stable item string ID.</param>
        /// <param name="delta">The signed change; negative removes.</param>
        void ChangeOutput(string itemId, int delta);
    }

    /// <summary>The two production steps of one smithy building with single-shot semantics.</summary>
    /// <remarks>
    /// Plan §15: <see cref="TryStart"/> checks every input before consuming any, consumes once,
    /// and freezes the snapshot; <see cref="TryComplete"/> pays the frozen outputs once at the
    /// due day. There is no waiting progress, no catch-up loop, and an uncertain outcome demands
    /// recovery instead of a retry.
    /// </remarks>
    internal sealed class SmithyProductionService {
        private SmithyCycleSnapshot? _snapshot;
        private long _cycleId;
        private long _nextCycleId = 1;
        private bool _applying;
        private bool _recoveryRequired;

        /// <summary>Whether a cycle is currently running.</summary>
        internal bool IsRunning => _snapshot != null;

        /// <summary>Whether an outcome became uncertain and no further step may run.</summary>
        internal bool IsRecoveryRequired => _recoveryRequired;

        /// <summary>The frozen snapshot of the running cycle, or null when idle.</summary>
        internal SmithyCycleSnapshot? Snapshot => _snapshot;

        /// <summary>The ID of the running or last started cycle; unique per start.</summary>
        internal long CycleId => _cycleId;

        /// <summary>Restores the running state from a loaded record without side effects.</summary>
        /// <param name="snapshot">The frozen snapshot, or null for an idle smithy.</param>
        /// <param name="cycleId">The persisted cycle ID.</param>
        /// <exception cref="ArgumentException">Thrown for an inconsistent restored snapshot.</exception>
        internal void Restore(SmithyCycleSnapshot? snapshot, long cycleId) {
            if (snapshot != null && (snapshot.DurationDays <= 0 || snapshot.StartDay < 0)) {
                throw new ArgumentException("The restored cycle snapshot is inconsistent.");
            }
            _snapshot = snapshot;
            _cycleId = cycleId;
            _nextCycleId = Math.Max(1, cycleId + 1);
            _applying = false;
            _recoveryRequired = false;
        }

        /// <summary>Starts one cycle when every input is fully available (plan §15.1, §15.2).</summary>
        /// <param name="recipe">The recipe to start.</param>
        /// <param name="nowDay">The current whole campaign day.</param>
        /// <param name="world">The smithy stock world.</param>
        /// <param name="error">The structured refusal reason, empty on success.</param>
        /// <returns>True when the cycle started and the inputs were consumed once.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is missing.</exception>
        internal bool TryStart(SmithyRecipe? recipe, int nowDay, ISmithyStockWorld? world, out string error) {
            error = "";
            if (recipe == null) {
                throw new ArgumentNullException(nameof(recipe));
            }
            if (world == null) {
                throw new ArgumentNullException(nameof(world));
            }
            if (_recoveryRequired) {
                error = "RecoveryRequired: the smithy outcome is uncertain.";
                return false;
            }
            if (_applying) {
                error = "Re-entrant start refused.";
                return false;
            }
            if (_snapshot != null) {
                // Plan §15.5: a running cycle is never cancelled by supply changes; a new
                // start requires the idle smithy and a new full input set.
                error = "CycleAlreadyRunning: cycle " + _cycleId + " is still running.";
                return false;
            }
            if (nowDay < 0) {
                error = "StateError: the campaign day is negative.";
                return false;
            }

            // Check every input before consuming any (plan §15.2).
            var availability = new Dictionary<string, int>();
            var required = new List<KeyValuePair<string, int>>();
            foreach (SmithyRecipeItem input in recipe.Inputs) {
                int available = world.ReadInput(input.ItemId);
                if (available < input.Count) {
                    error = "MissingInput: need " + input.Count + " " + input.ItemId + ", have "
                        + Math.Max(available, 0) + ". Nothing was consumed.";
                    return false;
                }
                availability[input.ItemId] = available;
                required.Add(new KeyValuePair<string, int>(input.ItemId, input.Count));
            }
            if (!SmithyCycleCalculation.TryStart(recipe, nowDay, availability,
                out SmithyCycleSnapshot? snapshot, out error)) {
                return false;
            }
            if (snapshot == null) {
                error = "StateError: the start produced no snapshot.";
                return false;
            }

            _applying = true;
            var consumed = new List<KeyValuePair<string, int>>();
            try {
                foreach (KeyValuePair<string, int> entry in required) {
                    int before = world.ReadInput(entry.Key);
                    world.ChangeInput(entry.Key, -entry.Value);
                    if (world.ReadInput(entry.Key) != before - entry.Value) {
                        throw new InvalidOperationException("The input stock did not consume the planned count.");
                    }
                    consumed.Add(entry);
                }
            }
            catch (Exception exception) {
                // Roll back exactly what this call consumed; nothing else changes.
                try {
                    foreach (KeyValuePair<string, int> entry in consumed) {
                        world.ChangeInput(entry.Key, entry.Value);
                    }
                }
                catch (Exception rollbackException) {
                    _recoveryRequired = true;
                    error = "StartUncertain: " + exception.Message + "; rollback failed: " + rollbackException.Message;
                    _applying = false;
                    return false;
                }
                _applying = false;
                error = "StartFailed: " + exception.Message;
                return false;
            }
            _snapshot = snapshot;
            _cycleId = _nextCycleId;
            _nextCycleId++;
            _applying = false;
            return true;
        }

        /// <summary>Completes the running cycle once at the due day (plan §15.3, §15.4).</summary>
        /// <param name="nowDay">The current whole campaign day.</param>
        /// <param name="world">The smithy stock world.</param>
        /// <param name="error">The structured refusal reason, empty on success or a benign idle.</param>
        /// <returns>True when the frozen outputs were added exactly once.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the world is missing.</exception>
        internal bool TryComplete(int nowDay, ISmithyStockWorld? world, out string error) {
            error = "";
            if (world == null) {
                throw new ArgumentNullException(nameof(world));
            }
            if (_recoveryRequired) {
                error = "RecoveryRequired: the smithy outcome is uncertain.";
                return false;
            }
            SmithyCycleSnapshot? snapshot = _snapshot;
            if (snapshot == null) {
                error = "Idle: no running cycle.";
                return false;
            }
            if (_applying) {
                error = "Re-entrant completion refused.";
                return false;
            }
            if (nowDay < 0) {
                _recoveryRequired = true;
                error = "StateError: the campaign day went backwards; the cycle stays frozen.";
                return false;
            }
            int dueDay = snapshot.StartDay + snapshot.DurationDays;
            if (nowDay < dueDay) {
                // No waiting progress and no catch-up backlog: the tick simply does nothing.
                error = "NotDue: the cycle " + _cycleId + " is due on day " + dueDay + ".";
                return false;
            }

            _applying = true;
            var added = new List<KeyValuePair<string, int>>();
            try {
                foreach (SmithyRecipeItem output in snapshot.Outputs) {
                    int before = world.ReadOutput(output.ItemId);
                    world.ChangeOutput(output.ItemId, output.Count);
                    if (world.ReadOutput(output.ItemId) != before + output.Count) {
                        throw new InvalidOperationException("The output stock did not take the planned count.");
                    }
                    added.Add(new KeyValuePair<string, int>(output.ItemId, output.Count));
                }
            }
            catch (Exception exception) {
                try {
                    foreach (KeyValuePair<string, int> entry in added) {
                        world.ChangeOutput(entry.Key, -entry.Value);
                    }
                }
                catch (Exception rollbackException) {
                    // Plan §15.4: an unprovable output rollback demands recovery, never a retry.
                    _recoveryRequired = true;
                    error = "CompletionUncertain: " + exception.Message + "; rollback failed: "
                        + rollbackException.Message;
                    _applying = false;
                    return false;
                }
                _applying = false;
                error = "CompletionFailed: " + exception.Message;
                return false;
            }
            _snapshot = null;
            _applying = false;
            return true;
        }
    }
}