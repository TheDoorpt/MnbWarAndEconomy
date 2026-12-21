using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>The runtime casualty kind of one bound soldier.</summary>
    internal enum IndividualCasualtyKind {
        /// <summary>The soldier was wounded; the kit stays with the record.</summary>
        Wounded,

        /// <summary>The soldier died; every non-empty slot enters the pending loot once.</summary>
        Killed
    }

    /// <summary>The runtime spawn lifecycle of one bound soldier.</summary>
    internal enum IndividualSpawnState {
        /// <summary>No spawn was requested for this binding.</summary>
        Unspawned,

        /// <summary>A spawn reservation exists but the engine agent was not confirmed.</summary>
        Reserved,

        /// <summary>The engine agent was created with the exact personal kit.</summary>
        Confirmed
    }

    /// <summary>The persisted fate of one captured personal slot of a killed soldier.</summary>
    internal enum IndividualSlotFate {
        /// <summary>The slot awaits the share selection or the batch delivery.</summary>
        Pending,

        /// <summary>The slot was delivered to the winner inventory exactly once.</summary>
        Delivered,

        /// <summary>The slot left the pool permanently without another inventory change.</summary>
        Discarded
    }

    /// <summary>One captured equipment slot of a dead soldier.</summary>
    /// <param name="SoldierId">The bound record ID.</param>
    /// <param name="SlotIndex">The equipment slot index.</param>
    /// <param name="Element">The actual equipment captured from the agent.</param>
    internal sealed record IndividualCapturedSlot(int SoldierId, int SlotIndex, EquipmentElement Element);

    /// <summary>The dynamic battle casualty ledger keyed by record ID and slot, without bit masks.</summary>
    /// <remarks>
    /// Plan §12.4: bindings map descriptors to record IDs for the whole battle; each casualty
    /// applies exactly once; each captured slot of a killed soldier owns one fate
    /// (Pending, Delivered, or Discarded) and never re-enters the pool. This ledger is runtime
    /// state: a save taken mid-battle is unsupported and the load faults instead of resuming.
    /// </remarks>
    internal sealed class IndividualBattleCasualtyLedger {
        private readonly Dictionary<int, int> _seedBySoldierId = new();
        private readonly Dictionary<int, int> _soldierIdBySeed = new();
        private readonly Dictionary<int, IndividualSpawnState> _spawns = new();
        private readonly Dictionary<int, IndividualCasualtyKind> _casualties = new();
        private readonly Dictionary<(int, int), EquipmentElement> _captured = new();
        private readonly Dictionary<(int, int), IndividualSlotFate> _fates = new();
        private bool _settled;

        /// <summary>Whether the battle result was settled and no further casualty applies.</summary>
        internal bool Settled => _settled;

        /// <summary>The confirmed bindings in stable record order.</summary>
        internal IReadOnlyList<IndividualBinding> Bindings =>
            _seedBySoldierId.OrderBy(entry => entry.Key)
                .Select(entry => new IndividualBinding(entry.Key, entry.Value)).ToList();

        /// <summary>Binds one battle roster; a repeated identical bind is an idempotent success.</summary>
        /// <param name="bindings">The bindings of the finalized roster in stable order.</param>
        /// <returns>True when the bindings were accepted or already present.</returns>
        /// <exception cref="ArgumentException">Thrown when a binding conflicts or duplicates another.</exception>
        internal bool Bind(IReadOnlyList<IndividualBinding> bindings) {
            if (bindings == null) {
                throw new ArgumentNullException(nameof(bindings));
            }
            var incoming = new Dictionary<int, int>();
            foreach (IndividualBinding binding in bindings) {
                if (binding.DescriptorSeed <= 0) {
                    throw new ArgumentException("A binding seed must be positive.", nameof(bindings));
                }
                if (_seedBySoldierId.TryGetValue(binding.SoldierId, out int existing) && existing != binding.DescriptorSeed) {
                    throw new ArgumentException("The binding of soldier " + binding.SoldierId + " changed.", nameof(bindings));
                }
                incoming[binding.SoldierId] = binding.DescriptorSeed;
            }
            foreach (KeyValuePair<int, int> entry in _seedBySoldierId) {
                if (!incoming.TryGetValue(entry.Key, out int seed) || seed != entry.Value) {
                    throw new ArgumentException("The battle roster was rebuilt after the first binding.", nameof(bindings));
                }
            }
            if (_seedBySoldierId.Count > 0 && incoming.Count != _seedBySoldierId.Count) {
                throw new ArgumentException("The battle roster was rebuilt after the first binding.", nameof(bindings));
            }
            foreach (KeyValuePair<int, int> entry in incoming) {
                if (_soldierIdBySeed.TryGetValue(entry.Value, out int other) && other != entry.Key) {
                    throw new ArgumentException("A descriptor is bound to two soldiers.", nameof(bindings));
                }
            }
            foreach (KeyValuePair<int, int> entry in incoming) {
                _seedBySoldierId[entry.Key] = entry.Value;
                _soldierIdBySeed[entry.Value] = entry.Key;
                if (!_spawns.ContainsKey(entry.Key)) {
                    _spawns[entry.Key] = IndividualSpawnState.Unspawned;
                }
            }
            return true;
        }

        /// <summary>Finds the bound record ID of one battle descriptor seed, or zero when unbound.</summary>
        /// <param name="seed">The battle-local descriptor seed.</param>
        /// <returns>The record ID, or zero when the descriptor is unbound.</returns>
        internal int SoldierIdForSeed(int seed) {
            return _soldierIdBySeed.TryGetValue(seed, out int soldierId) ? soldierId : 0;
        }

        /// <summary>Finds the bound descriptor seed of one record, or zero when unbound.</summary>
        /// <param name="soldierId">The record ID.</param>
        /// <returns>The descriptor seed, or zero when unbound.</returns>
        internal int SeedForSoldierId(int soldierId) {
            return _seedBySoldierId.TryGetValue(soldierId, out int seed) ? seed : 0;
        }

        /// <summary>Reserves one spawn; a repeated reserve before confirmation is an idempotent success.</summary>
        /// <param name="soldierId">The bound record ID.</param>
        /// <returns>False when the spawn is not reservable (settled, casualty, or double reserve).</returns>
        internal bool ReserveSpawn(int soldierId) {
            if (_settled || !_seedBySoldierId.ContainsKey(soldierId) || _casualties.ContainsKey(soldierId)) {
                return false;
            }
            IndividualSpawnState state = _spawns.TryGetValue(soldierId, out IndividualSpawnState current)
                ? current : IndividualSpawnState.Unspawned;
            if (state != IndividualSpawnState.Unspawned && state != IndividualSpawnState.Reserved) {
                return false;
            }
            _spawns[soldierId] = IndividualSpawnState.Reserved;
            return true;
        }

        /// <summary>Confirms a reserved spawn after the engine agent carried the exact kit.</summary>
        /// <param name="soldierId">The bound record ID.</param>
        /// <returns>False when no reservation exists to confirm.</returns>
        internal bool ConfirmSpawn(int soldierId) {
            if (_spawns.TryGetValue(soldierId, out IndividualSpawnState state) && state == IndividualSpawnState.Reserved) {
                _spawns[soldierId] = IndividualSpawnState.Confirmed;
                return true;
            }
            return false;
        }

        /// <summary>Releases an unconfirmed reservation after a failed engine call.</summary>
        /// <param name="soldierId">The bound record ID.</param>
        internal void CancelSpawn(int soldierId) {
            if (_spawns.TryGetValue(soldierId, out IndividualSpawnState state) && state == IndividualSpawnState.Reserved) {
                _spawns[soldierId] = IndividualSpawnState.Unspawned;
            }
        }

        /// <summary>Reads the spawn state of one bound soldier.</summary>
        /// <param name="soldierId">The record ID.</param>
        /// <returns>The current spawn state; Unspawned for unknown soldiers.</returns>
        internal IndividualSpawnState SpawnState(int soldierId) {
            return _spawns.TryGetValue(soldierId, out IndividualSpawnState state)
                ? state : IndividualSpawnState.Unspawned;
        }

        /// <summary>Checks whether a casualty is new or an already applied duplicate.</summary>
        /// <param name="soldierId">The bound record ID.</param>
        /// <param name="killed">Whether the native result is a death.</param>
        /// <param name="duplicate">True when this exact casualty already applied.</param>
        /// <returns>True when the casualty may record now.</returns>
        internal bool CanRecordCasualty(int soldierId, bool killed, out bool duplicate) {
            duplicate = _casualties.TryGetValue(soldierId, out IndividualCasualtyKind kind)
                && kind == (killed ? IndividualCasualtyKind.Killed : IndividualCasualtyKind.Wounded);
            return !duplicate && !_settled && !_casualties.ContainsKey(soldierId)
                && SpawnState(soldierId) == IndividualSpawnState.Confirmed;
        }

        /// <summary>Records a native casualty exactly once for a confirmed spawn.</summary>
        /// <param name="soldierId">The bound record ID.</param>
        /// <param name="killed">Whether the native result is a death.</param>
        /// <returns>False when the casualty was a duplicate or inconsistent.</returns>
        internal bool RecordCasualty(int soldierId, bool killed) {
            if (!CanRecordCasualty(soldierId, killed, out _)) {
                return false;
            }
            _casualties[soldierId] = killed ? IndividualCasualtyKind.Killed : IndividualCasualtyKind.Wounded;
            if (killed) {
                // Every captured slot of this soldier enters the pending pool exactly once.
                foreach (KeyValuePair<(int, int), EquipmentElement> entry in _captured) {
                    if (entry.Key.Item1 == soldierId && !_fates.ContainsKey(entry.Key)) {
                        _fates[entry.Key] = IndividualSlotFate.Pending;
                    }
                }
            }
            return true;
        }

        /// <summary>Reads the casualty kind of one soldier, or null when still alive.</summary>
        /// <param name="soldierId">The record ID.</param>
        /// <returns>The casualty kind, or null.</returns>
        internal IndividualCasualtyKind? Casualty(int soldierId) {
            return _casualties.TryGetValue(soldierId, out IndividualCasualtyKind kind) ? kind : null;
        }

        /// <summary>Captures the actual equipment slots of a bound soldier's agent.</summary>
        /// <param name="soldierId">The bound record ID.</param>
        /// <param name="captured">The captured non-empty slots with their indices.</param>
        /// <exception cref="ArgumentException">Thrown for an unbound soldier or a duplicate slot.</exception>
        internal void CaptureEquipment(int soldierId, IReadOnlyList<IndividualCapturedSlot> captured) {
            if (!_seedBySoldierId.ContainsKey(soldierId)) {
                throw new ArgumentException("Soldier " + soldierId + " is not bound to this battle.", nameof(captured));
            }
            if (captured == null) {
                throw new ArgumentNullException(nameof(captured));
            }
            foreach (IndividualCapturedSlot entry in captured) {
                if (entry.Element.Item == null) {
                    continue;
                }
                if (!_captured.ContainsKey((soldierId, entry.SlotIndex))) {
                    _captured[(soldierId, entry.SlotIndex)] = entry.Element;
                }
                else {
                    throw new ArgumentException("Slot " + entry.SlotIndex + " was captured twice.", nameof(captured));
                }
            }
        }

        /// <summary>Builds the pending loot pool of all killed soldiers in stable order.</summary>
        /// <returns>The captured slots whose fate is still Pending.</returns>
        internal IReadOnlyList<IndividualCapturedSlot> PendingLoot() {
            var pool = new List<IndividualCapturedSlot>();
            foreach (KeyValuePair<(int, int), EquipmentElement> entry in _captured) {
                int soldierId = entry.Key.Item1;
                if (_casualties.TryGetValue(soldierId, out IndividualCasualtyKind kind)
                    && kind == IndividualCasualtyKind.Killed
                    && _fates.TryGetValue(entry.Key, out IndividualSlotFate fate)
                    && fate == IndividualSlotFate.Pending) {
                    pool.Add(new IndividualCapturedSlot(soldierId, entry.Key.Item2, entry.Value));
                }
            }
            return pool.OrderBy(entry => entry.SoldierId).ThenBy(entry => entry.SlotIndex).ToList();
        }

        /// <summary>Marks one captured slot as delivered exactly once.</summary>
        /// <param name="soldierId">The bound record ID.</param>
        /// <param name="slotIndex">The equipment slot index.</param>
        /// <returns>False when the slot is unknown, not pending, or the battle settled.</returns>
        internal bool MarkDelivered(int soldierId, int slotIndex) {
            if (_settled || !_captured.ContainsKey((soldierId, slotIndex))) {
                return false;
            }
            if (!_fates.TryGetValue((soldierId, slotIndex), out IndividualSlotFate fate) || fate != IndividualSlotFate.Pending) {
                return false;
            }
            _fates[(soldierId, slotIndex)] = IndividualSlotFate.Delivered;
            return true;
        }

        /// <summary>Marks one captured slot as discarded; a repeated discard is an idempotent success.</summary>
        /// <param name="soldierId">The bound record ID.</param>
        /// <param name="slotIndex">The equipment slot index.</param>
        /// <returns>False when the slot is unknown or already delivered.</returns>
        internal bool MarkDiscarded(int soldierId, int slotIndex) {
            if (!_captured.ContainsKey((soldierId, slotIndex))) {
                return false;
            }
            if (!_fates.TryGetValue((soldierId, slotIndex), out IndividualSlotFate fate)) {
                return false;
            }
            if (fate == IndividualSlotFate.Delivered) {
                return false;
            }
            if (fate == IndividualSlotFate.Discarded) {
                return true;
            }
            _fates[(soldierId, slotIndex)] = IndividualSlotFate.Discarded;
            return true;
        }

        /// <summary>Reads the fate of one captured slot, or null when nothing was captured.</summary>
        /// <param name="soldierId">The bound record ID.</param>
        /// <param name="slotIndex">The equipment slot index.</param>
        /// <returns>The current fate, or null.</returns>
        internal IndividualSlotFate? Fate(int soldierId, int slotIndex) {
            return _fates.TryGetValue((soldierId, slotIndex), out IndividualSlotFate fate) ? fate : null;
        }

        /// <summary>Checks whether one soldier has any captured slot in the given fate.</summary>
        /// <param name="soldierId">The bound record ID.</param>
        /// <param name="fate">The fate to look for.</param>
        /// <returns>True when at least one captured slot of the soldier carries this fate.</returns>
        internal bool HasFate(int soldierId, IndividualSlotFate fate) {
            foreach (KeyValuePair<(int, int), IndividualSlotFate> entry in _fates) {
                if (entry.Key.Item1 == soldierId && entry.Value == fate) {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Completes the battle only when every captured killed slot has an accounted fate.</summary>
        /// <returns>True when settlement is possible and the ledger is now settled.</returns>
        internal bool Settle() {
            if (_fates.Values.Any(fate => fate == IndividualSlotFate.Pending)) {
                return false;
            }
            _settled = true;
            return true;
        }
    }
}