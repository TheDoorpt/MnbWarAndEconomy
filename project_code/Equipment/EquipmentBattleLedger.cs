using System;
using System.Collections.Generic;
using System.Linq;

namespace WarAndEconomy.Equipment {
    /// <summary>Describes ownership of a tracked sword independently of scene agents.</summary>
    /// <remarks>
    /// Discarded is the terminal state of the loot remainder: it never returns to any inventory.
    /// Its position keeps the previously saved numeric values of Healthy..Uncertain unchanged.
    /// </remarks>
    internal enum EquipmentSoldierState {
        Healthy,
        Wounded,
        Killed,
        Transferred,
        Uncertain,
        Discarded
    }

    /// <summary>Contains primitive values synchronized by the battle campaign behavior.</summary>
    /// <remarks>
    /// LootShareMask contains only the two persistent personal-sword slots, never shared-pool indices.
    /// </remarks>
    internal readonly record struct EquipmentBattleSnapshot(
        int FirstState, int SecondState, int FirstSeed, int SecondSeed,
        int KilledMask, int WoundedMask, bool Settled, int LootShareMask);

    /// <summary>Tracks two persistent soldiers, battle descriptors, casualties, and one-time loot delivery.</summary>
    internal sealed class EquipmentBattleLedger {
        private readonly EquipmentSoldierState[] _states = new EquipmentSoldierState[2];
        private readonly int[] _seeds = new int[2];
        private readonly int[] _spawns = new int[2];
        private int _lootShareMask = -1;
        internal int KilledMask { get; private set; }
        internal int WoundedMask { get; private set; }
        internal bool Settled { get; private set; } = true;
        /// <summary>Whether a committed decision already exists for this settled battle.</summary>
        internal bool LootResolved => _lootShareMask >= 0;

        /// <summary>Personal-sword slots committed to delivery; unrelated shared-pool indices never enter this mask.</summary>
        internal IReadOnlyList<int> LootShare =>
            _lootShareMask >= 0 ? DecodeMask(_lootShareMask, 2) : Array.Empty<int>();
        internal int LivingCount => _states.Count(IsLiving);
        internal int WoundedCount => _states.Count(state => state == EquipmentSoldierState.Wounded);
        internal int KilledCount => CountBits(KilledMask);
        internal int WoundedInBattleCount => CountBits(WoundedMask);

        /// <summary>Returns the ownership state of a fixed soldier slot.</summary>
        internal EquipmentSoldierState State(int slot) => _states[slot];

        /// <summary>Returns the battle-local descriptor of a fixed soldier slot.</summary>
        internal int Seed(int slot) => _seeds[slot];

        /// <summary>Finds a fixed slot without using spawn order or character type as an identity.</summary>
        internal int Find(int seed) => seed > 0 ? Array.IndexOf(_seeds, seed) : -1;

        /// <summary>Checks grouped counts without assigning an ambiguous partially healed individual.</summary>
        internal bool CanReconcile(int total, int wounded, out string error) {
            error = "";
            if (total != LivingCount || wounded < 0 || wounded > WoundedCount) {
                error = "Tracked soldiers no longer match the party roster. Do not recruit, upgrade, transfer, or dismiss them.";
            }
            else if (wounded != 0 && wounded != WoundedCount) {
                error = "Individual recovery is ambiguous. Wait until both wounded prototype soldiers have healed before the next battle.";
            }
            return error.Length == 0;
        }

        /// <summary>Maps sorted healthy descriptors to persistent living slots before any soldier is spawned.</summary>
        internal bool Begin(IReadOnlyList<int> descriptors, int total, int wounded, out string error) {
            if (!CanReconcile(total, wounded, out error)) {
                return false;
            }
            int[] sorted = descriptors.OrderBy(seed => seed).ToArray();
            if (sorted.Length != total - wounded || sorted.Any(seed => seed <= 0)
                || sorted.Distinct().Count() != sorted.Length) {
                error = "The battle roster has missing, duplicated, or unexpected healthy descriptors.";
                return false;
            }
            if (!Settled) {
                if (_seeds.Where(seed => seed > 0).OrderBy(seed => seed).SequenceEqual(sorted)) {
                    return true;
                }
                if (_spawns.Any(state => state != 0) || KilledMask != 0 || WoundedMask != 0) {
                    error = "The battle roster was rebuilt after a tracked soldier had spawned.";
                    return false;
                }
            }
            if (_states.Any(state => state == EquipmentSoldierState.Killed || state == EquipmentSoldierState.Uncertain)) {
                error = "A previous loot transfer is unfinished or uncertain.";
                return false;
            }
            if (wounded == 0) {
                for (int slot = 0; slot < 2; slot++) {
                    if (_states[slot] == EquipmentSoldierState.Wounded) {
                        _states[slot] = EquipmentSoldierState.Healthy;
                    }
                }
            }
            Array.Clear(_seeds, 0, 2);
            Array.Clear(_spawns, 0, 2);
            int next = 0;
            for (int slot = 0; slot < 2; slot++) {
                if (_states[slot] == EquipmentSoldierState.Healthy) {
                    _seeds[slot] = sorted[next++];
                }
            }
            KilledMask = 0;
            WoundedMask = 0;
            _lootShareMask = -1;
            Settled = false;
            return true;
        }

        /// <summary>Reserves one spawn without changing inventories or persistent sword ownership.</summary>
        internal bool ReserveSpawn(int slot) {
            if (Settled || _states[slot] != EquipmentSoldierState.Healthy || _seeds[slot] <= 0 || _spawns[slot] != 0) {
                return false;
            }
            _spawns[slot] = 1;
            return true;
        }

        /// <summary>Commits a spawn only after actual agent equipment has been verified.</summary>
        internal bool ConfirmSpawn(int slot) {
            if (_spawns[slot] != 1) {
                return false;
            }
            _spawns[slot] = 2;
            return true;
        }

        /// <summary>Releases only an unconfirmed spawn reservation after a failed engine call.</summary>
        internal void CancelSpawn(int slot) {
            if (_spawns[slot] == 1) {
                _spawns[slot] = 0;
            }
        }

        /// <summary>Checks whether a casualty is new, duplicated, or inconsistent with a confirmed spawn.</summary>
        internal bool CanRecordCasualty(int slot, bool killed, out bool duplicate) {
            int bit = 1 << slot;
            duplicate = ((killed ? KilledMask : WoundedMask) & bit) != 0;
            return duplicate || (!Settled && _spawns[slot] == 2 && _states[slot] == EquipmentSoldierState.Healthy);
        }

        /// <summary>Records a native casualty exactly once without applying another loss to the game roster.</summary>
        internal bool RecordCasualty(int slot, bool killed) {
            if (!CanRecordCasualty(slot, killed, out bool duplicate) || duplicate) {
                return false;
            }
            _states[slot] = killed ? EquipmentSoldierState.Killed : EquipmentSoldierState.Wounded;
            if (killed) {
                KilledMask |= 1 << slot;
            }
            else {
                WoundedMask |= 1 << slot;
            }
            return true;
        }

        /// <summary>Delivers a killed soldier's exact sword once, compensating failed inventory callbacks.</summary>
        internal bool Deliver(int slot, Func<int> count, Action<int> adjust, out string error) {
            error = "";
            if (_states[slot] == EquipmentSoldierState.Transferred || _states[slot] == EquipmentSoldierState.Discarded) {
                return true;
            }
            if (_states[slot] != EquipmentSoldierState.Killed || (KilledMask & (1 << slot)) == 0) {
                error = "Only a confirmed killed soldier can supply loot.";
                return false;
            }
            int before;
            try {
                before = count();
                if (before < 0 || before == int.MaxValue) {
                    throw new InvalidOperationException("Invalid recipient inventory count.");
                }
            }
            catch (Exception exception) {
                error = "Cannot validate the loot recipient: " + exception.Message;
                return false;
            }
            _states[slot] = EquipmentSoldierState.Uncertain;
            try {
                adjust(1);
                if (count() != before + 1) {
                    throw new InvalidOperationException("Loot inventory count did not increase by one.");
                }
                _states[slot] = EquipmentSoldierState.Transferred;
                return true;
            }
            catch (Exception exception) {
                error = "Loot transfer failed: " + exception.Message;
                try {
                    int difference = checked(before - count());
                    if (difference != 0) {
                        adjust(difference);
                    }
                }
                catch (Exception) {
                    // The final count, rather than a callback exception, determines whether compensation succeeded.
                }
                try {
                    if (count() == before) {
                        _states[slot] = EquipmentSoldierState.Killed;
                        error += " Original count restored.";
                        return false;
                    }
                }
                catch (Exception) {
                    // Leave ownership uncertain and prohibit retries.
                }
                error += " Ownership is uncertain; load the original test save.";
                return false;
            }
        }

        /// <summary>
        /// Marks a killed soldier's sword as the undelivered remainder: it leaves the pool
        /// permanently without another inventory change, selection, or later recovery.
        /// A repeated call for an already discarded sword is an idempotent success.
        /// </summary>
        internal bool Discard(int slot) {
            if (_states[slot] == EquipmentSoldierState.Discarded) {
                return true;
            }
            if (_states[slot] != EquipmentSoldierState.Killed || (KilledMask & (1 << slot)) == 0) {
                return false;
            }
            _states[slot] = EquipmentSoldierState.Discarded;
            return true;
        }

        /// <summary>Completes a battle only when every killed soldier's sword has an accounted outcome
        /// (delivered, discarded, or already settled).</summary>
        internal bool Settle() {
            if (_states.Any(state => state == EquipmentSoldierState.Killed || state == EquipmentSoldierState.Uncertain)) {
                return false;
            }
            Settled = true;
            return true;
        }

        /// <summary>Checks that a whole-batch loot commitment names only distinct, confirmed dead personal slots.</summary>
        internal bool CanCompleteLoot(IReadOnlyList<int> selected, out string error) {
            error = "";
            if (Settled || _states.Any(state => state == EquipmentSoldierState.Uncertain)
                || selected.Distinct().Count() != selected.Count
                || selected.Any(slot => slot < 0 || slot > 1 || _states[slot] != EquipmentSoldierState.Killed
                    || (KilledMask & (1 << slot)) == 0)
                || (LootResolved && EncodeMask(selected) != _lootShareMask)) {
                error = "The personal loot result is invalid or already settled.";
            }
            return error.Length == 0;
        }

        /// <summary>Commits personal ownership after the entire inventory batch succeeds, without adding any items.</summary>
        internal void CompleteLoot(IReadOnlyList<int> selected) {
            if (!CanCompleteLoot(selected, out string error)) {
                throw new InvalidOperationException(error);
            }
            ResolveLootShare(selected);
            for (int slot = 0; slot < 2; slot++) {
                if (_states[slot] == EquipmentSoldierState.Killed) {
                    _states[slot] = selected.Contains(slot) ? EquipmentSoldierState.Transferred : EquipmentSoldierState.Discarded;
                }
            }
            Settled = true;
        }

        /// <summary>Commits the greedy loot decision once for a settled battle so a later load
        /// cannot re-draw the subset from a changed share. Only the two own swords form the
        /// individual pool; reworked vanilla enemy loot stays in the shared battle rewards.</summary>
        internal void ResolveLootShare(IReadOnlyList<int> selected) {
            if (_lootShareMask < 0) {
                if (selected.Any(slot => slot < 0 || slot > 1 || (KilledMask & (1 << slot)) == 0)) {
                    throw new InvalidOperationException("Only confirmed dead personal-sword slots can be committed.");
                }
                _lootShareMask = EncodeMask(selected);
            }
        }

        /// <summary>Whether a specific own sword belongs to the settled greedy share delivery.</summary>
        internal bool IsLootShare(int index) =>
            _lootShareMask >= 0 && index >= 0 && index < 2 && (_lootShareMask & (1 << index)) != 0;

        /// <summary>Captures primitive data without persisting native agent handles.</summary>
        internal EquipmentBattleSnapshot Snapshot() => new(
            (int)_states[0], (int)_states[1], _seeds[0], _seeds[1], KilledMask, WoundedMask, Settled, _lootShareMask);

        /// <summary>Restores only a coherent snapshot; spawning during an interrupted battle is not resumed.</summary>
        internal bool Restore(EquipmentBattleSnapshot value) {
            int[] states = { value.FirstState, value.SecondState };
            int[] seeds = { value.FirstSeed, value.SecondSeed };
            if (states.Any(state => state < 0 || state > (int)EquipmentSoldierState.Discarded)
                || seeds.Any(seed => seed < 0)
                || (seeds[0] > 0 && seeds[0] == seeds[1])
                || value.KilledMask < 0 || value.KilledMask > 3
                || value.WoundedMask < 0 || value.WoundedMask > 3
                || (value.KilledMask & value.WoundedMask) != 0
                || (value.LootShareMask != -1 && (value.LootShareMask < 0 || value.LootShareMask > 3 || !value.Settled))) {
                return false;
            }
            for (int slot = 0; slot < 2; slot++) {
                bool killed = (value.KilledMask & (1 << slot)) != 0;
                bool wounded = (value.WoundedMask & (1 << slot)) != 0;
                if ((killed && states[slot] != (int)EquipmentSoldierState.Killed
                        && states[slot] != (int)EquipmentSoldierState.Transferred
                        && states[slot] != (int)EquipmentSoldierState.Discarded)
                    || (wounded && states[slot] != (int)EquipmentSoldierState.Wounded)
                    || (states[slot] == (int)EquipmentSoldierState.Killed && (value.Settled || !killed))
                    || (value.LootShareMask != -1 && (value.LootShareMask & (1 << slot)) != 0 && !killed)) {
                    return false;
                }
            }
            _states[0] = (EquipmentSoldierState)value.FirstState;
            _states[1] = (EquipmentSoldierState)value.SecondState;
            _seeds[0] = value.FirstSeed;
            _seeds[1] = value.SecondSeed;
            KilledMask = value.KilledMask;
            WoundedMask = value.WoundedMask;
            Settled = value.Settled;
            _lootShareMask = value.LootShareMask;
            Array.Clear(_spawns, 0, 2);
            return true;
        }

        /// <summary>Expands a committed mask into ascending own-sword indices.</summary>
        private static IReadOnlyList<int> DecodeMask(int mask, int count) {
            var indices = new List<int>(count);
            for (int bit = 0; bit < count; bit++) {
                if ((mask & (1 << bit)) != 0) {
                    indices.Add(bit);
                }
            }
            return indices;
        }

        /// <summary>Compresses delivered own-sword indices into one persistable mask.</summary>
        private static int EncodeMask(IReadOnlyList<int> selected) {
            int mask = 0;
            foreach (int index in selected) {
                mask |= 1 << index;
            }
            return mask;
        }

        /// <summary>Checks whether a persistent record still represents a living soldier.</summary>
        private static bool IsLiving(EquipmentSoldierState state) =>
            state == EquipmentSoldierState.Healthy || state == EquipmentSoldierState.Wounded;

        /// <summary>Counts the two fixed casualty bits.</summary>
        private static int CountBits(int mask) => (mask & 1) + ((mask >> 1) & 1);
    }
}
