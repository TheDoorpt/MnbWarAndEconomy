using System;
using System.Collections.Generic;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using WarAndEconomy.Items;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>Owns the persisted individual-equipment registry and its save contract.</summary>
    /// <remarks>
    /// This behavior stores and validates records, activates the first-chain profile, and
    /// observes one confirmed volunteer recruitment call; upgrades and battles are implemented
    /// in later portions. A new campaign starts disabled; a loaded record is applied through the
    /// pure validator and never repaired silently. The registry is owned exclusively by this
    /// behavior and the first-chain behavior must not write these keys (plan §6.7).
    /// </remarks>
    public sealed class IndividualEquipmentCampaignBehavior : CampaignBehaviorBase {
        private int _schema = IndividualStateValidation.CurrentSchema;
        private string _scenarioId = "";
        private int _nextSoldierId = 1;
        private long _revision;
        private bool _battlePending;
        private string _fault = "";
        private readonly List<IndividualSoldierRecord> _records = new();
        private IndividualStatePhase _loadPhase = IndividualStatePhase.Disabled;
        private RecruitmentObservation? _observation;
        private (CharacterObject From, CharacterObject To, int Count)? _expectedUpgrade;

        /// <summary>True when the loaded registry blocks new operations until the original save is loaded.</summary>
        internal bool IsRecoveryRequired => _loadPhase == IndividualStatePhase.RecoveryRequired;

        /// <summary>True when the loaded registry is complete and usable.</summary>
        internal bool IsReady => _loadPhase == IndividualStatePhase.Valid;

        /// <summary>True when the first-chain profile is activated in this campaign.</summary>
        internal bool IsProfileActive => _loadPhase == IndividualStatePhase.Valid
            && string.Equals(_scenarioId, FirstChainProfile.Id, StringComparison.Ordinal);

        /// <summary>The current registry revision for preview bindings.</summary>
        internal long Revision => _revision;

        /// <summary>The candidate operation ID for the next commit; the revision plus one.</summary>
        internal long NextOperationId => _revision + 1;

        /// <summary>The persisted records for read-only service assembly.</summary>
        internal IReadOnlyList<IndividualSoldierRecord> Records => _records;

        /// <summary>Reads the live worn elements of one record by their exact stack keys.</summary>
        /// <param name="soldierId">The persistent record ID.</param>
        /// <returns>The worn element map; empty for an unequipped or missing record.</returns>
        internal IReadOnlyDictionary<ItemStackKey, EquipmentElement> GetWornElements(int soldierId) {
            var elements = new Dictionary<ItemStackKey, EquipmentElement>();
            foreach (IndividualSoldierRecord record in _records) {
                if (record.SoldierId != soldierId || record.Slots == null) {
                    continue;
                }
                foreach (PersonalEquipmentSlot slot in record.Slots) {
                    if (slot.Element.Item != null) {
                        elements[ItemStackKey.Create(slot.ItemId, slot.ModifierId)] = slot.Element;
                    }
                }
            }
            return elements;
        }

        /// <summary>True when the registry holds records, a fault, or a pending battle marker.</summary>
        internal bool HasCommitment => _loadPhase != IndividualStatePhase.Disabled || _records.Count > 0
            || _battlePending || !string.IsNullOrEmpty(_fault);

        /// <summary>True when the registry recorded a blocking fault.</summary>
        internal bool HasFault => !string.IsNullOrEmpty(_fault);

        /// <summary>Whether an unfinished battle marker was persisted or is active.</summary>
        internal bool BattlePending => _battlePending;

        /// <summary>Sets or clears the unfinished-battle marker around a mission.</summary>
        /// <param name="value">True while a personal-kit battle is being prepared or fought.</param>
        internal void SetBattlePending(bool value) {
            _battlePending = value;
        }

        /// <summary>Records a battle diagnostic without dispensing or returning any item.</summary>
        /// <param name="error">The structured battle failure reason.</param>
        internal void NoteBattleFault(string error) {
            Fault(error);
        }

        /// <summary>Applies one finalized battle outcome to a single record.</summary>
        /// <param name="soldierId">The persistent record ID.</param>
        /// <param name="state">The new record state after the battle step.</param>
        /// <param name="clearKit">Whether the record's personal slots leave the record for good.</param>
        /// <exception cref="InvalidOperationException">Thrown when the record is missing; the caller treats it as uncertain.</exception>
        /// <remarks>
        /// The revision advances by one so previews built before the battle cannot commit after it.
        /// </remarks>
        internal void ApplyBattleOutcome(int soldierId, IndividualSoldierState state, bool clearKit) {
            foreach (IndividualSoldierRecord record in _records) {
                if (record.SoldierId != soldierId) {
                    continue;
                }
                record.State = state;
                if (clearKit && record.Slots != null) {
                    record.Slots.Clear();
                }
                _revision = Math.Max(_revision, record.LastMutationId) + 1;
                record.LastMutationId = _revision;
                return;
            }
            throw new InvalidOperationException("Missing soldier record " + soldierId + " for the battle outcome.");
        }

        /// <summary>Registers the post-Done reconciliation listener and the town menu entries.</summary>
        public override void RegisterEvents() {
            CampaignEvents.PlayerUpgradedTroopsEvent.AddNonSerializedListener(this, OnPlayerUpgradedTroops);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
        }

        /// <summary>Registers the town menu entries once per launched session.</summary>
        /// <param name="starter">The campaign game starter of the launched session.</param>
        private static void OnSessionLaunched(CampaignGameStarter starter) {
            TroopUpgradeMenu.Register(starter);
        }

        /// <summary>Records the upgrade notification this registry is about to fire itself.</summary>
        /// <param name="from">The source troop of the committed upgrade.</param>
        /// <param name="to">The target troop of the committed upgrade.</param>
        /// <param name="count">The number of upgraded soldiers.</param>
        internal void ExpectUpgradeNotification(CharacterObject from, CharacterObject to, int count) {
            _expectedUpgrade = (from, to, count);
        }

        /// <summary>Reconciles one upgrade event; an uncommitted tracked upgrade is a fault, never a kit dispensing.</summary>
        private void OnPlayerUpgradedTroops(CharacterObject from, CharacterObject to, int count) {
            (CharacterObject From, CharacterObject To, int Count)? expected = _expectedUpgrade;
            _expectedUpgrade = null;
            if (expected != null && expected.Value.From == from && expected.Value.To == to
                && expected.Value.Count == count) {
                return;
            }
            if (TroopUpgradeBypassRules.IsTrackedTroop(from != null ? from.StringId : null)
                || TroopUpgradeBypassRules.IsTrackedTroop(to != null ? to.StringId : null)) {
                Fault("UnexpectedUpgrade: a tracked-branch upgrade happened outside the registry commit. "
                    + "Items and kits are not adjusted automatically; load the original test save.");
            }
        }

        /// <summary>Stores and reloads the flat registry record using the plan §6.7 key set.</summary>
        public override void SyncData(IDataStore dataStore) {
            IndividualStateRecord record = new() {
                Schema = _schema,
                ScenarioId = _scenarioId,
                NextSoldierId = _nextSoldierId,
                BattlePending = _battlePending,
                Fault = _fault,
                Records = new List<IndividualSoldierRecord>(_records),
                Revision = _revision,
            };
            int found = 0;
            if (dataStore.SyncData("registry", ref record)) {
                found++;
            }
            if (dataStore.IsLoading) {
                ApplyLoaded(record, found);
            }
        }

        /// <summary>Applies the loaded record through the pure validator without repairing data.</summary>
        private void ApplyLoaded(IndividualStateRecord record, int found) {
            _observation = null;
            _expectedUpgrade = null;
            if (found == 0) {
                _records.Clear();
                _schema = IndividualStateValidation.CurrentSchema;
                _scenarioId = "";
                _nextSoldierId = 1;
                _revision = 0;
                _battlePending = false;
                _fault = "";
                _loadPhase = IndividualStatePhase.Disabled;
                return;
            }
            List<IndividualSoldierRecord> records = record.Records ?? new List<IndividualSoldierRecord>();
            IndividualStateLoadResult result = IndividualStateValidation.Validate(record.Schema,
                record.ScenarioId ?? "", record.NextSoldierId, records, record.BattlePending, record.Revision);
            _records.Clear();
            switch (result.Phase) {
                case IndividualStatePhase.Disabled:
                    _schema = IndividualStateValidation.CurrentSchema;
                    _scenarioId = "";
                    _nextSoldierId = 1;
                    _revision = 0;
                    _battlePending = false;
                    _fault = "";
                    _loadPhase = IndividualStatePhase.Disabled;
                    break;
                case IndividualStatePhase.Valid:
                    _schema = record.Schema;
                    _scenarioId = record.ScenarioId ?? "";
                    _nextSoldierId = record.NextSoldierId;
                    _revision = result.Revision;
                    _battlePending = record.BattlePending;
                    _records.AddRange(result.Records);
                    NormalizeEquippedTroopIds();
                    _fault = "";
                    _loadPhase = IndividualStatePhase.Valid;
                    if (_battlePending) {
                        // Plan §12.5: a save mid-battle lost the runtime bindings; never resume it.
                        Fault("BattlePending: a save taken during an unfinished battle cannot resume the "
                            + "personal kits. Load the original test save taken before the battle.");
                    }
                    break;
                default:
                    _schema = IndividualStateValidation.CurrentSchema;
                    _scenarioId = "";
                    _nextSoldierId = 1;
                    _revision = 0;
                    _battlePending = false;
                    _fault = string.Join("; ", result.Reasons);
                    _loadPhase = IndividualStatePhase.RecoveryRequired;
                    break;
            }
        }

        /// <summary>
        /// Normalizes the troop type of equipped records loaded from older saves.
        /// </summary>
        /// <remarks>
        /// Saves written before the upgrade commit synced record.TroopId keep the source troop on
        /// records whose roster stack is already the target troop. The battle coordinator compares
        /// record types against roster types per troop, so equipped records that still carry the
        /// source type would block every battle, and the upgrade pool would offer the soldier for
        /// a second upgrade. This deterministic compatibility rule is applied once at load; it is
        /// a version-compatibility normalization, not a repair of a corrupted state.
        /// </remarks>
        private void NormalizeEquippedTroopIds() {
            foreach (IndividualSoldierRecord record in _records) {
                if (record.Slots != null && record.Slots.Count > 0
                    && string.Equals(record.TroopId, FirstChainProfile.SourceTroopId, StringComparison.Ordinal)) {
                    record.TroopId = FirstChainProfile.TargetTroopId;
                }
            }
        }

        /// <summary>Activates the first-chain profile after all caller-side gates passed.</summary>
        /// <param name="scenarioId">The profile scenario ID to store.</param>
        /// <returns>The confirmation message for the console.</returns>
        /// <remarks>
        /// The caller must have checked the debug gate, mode exclusivity, and the absence of
        /// supported troops in the main party (plan §10.2). The activation stores the profile
        /// and moves the registry straight to the valid phase, so it takes effect in the same
        /// session; a save/load round trip is not required (regression: the first in-game run
        /// reported success while IsProfileActive stayed false until a reload).
        /// </remarks>
        internal string ActivateProfile(string scenarioId) {
            if (_loadPhase == IndividualStatePhase.RecoveryRequired) {
                return "The registry requires recovery. Load the original test save first.";
            }
            if (IsProfileActive && string.Equals(_scenarioId, scenarioId, StringComparison.Ordinal)) {
                return "The first-chain profile is already active in this campaign.";
            }
            _scenarioId = scenarioId;
            _revision++;
            _loadPhase = IndividualStatePhase.Valid;
            return "First-chain profile activated: scenario=" + scenarioId + "; revision=" + _revision + "\n"
                + "Recruit volunteers through the normal screen; confirmed recruits get empty records.";
        }

        /// <summary>Begins observing one confirmed volunteer recruitment call.</summary>
        /// <param name="cart">The cart entries captured before the native call.</param>
        /// <param name="before">The per-type roster counts captured before the native call.</param>
        /// <param name="goldBefore">The hero gold captured before the native call.</param>
        /// <remarks>A second observation replaces the previous one; only one basket call can run at a time.</remarks>
        internal void BeginRecruitment(IReadOnlyList<RecruitmentCartEntry> cart,
            IReadOnlyDictionary<string, RecruitmentRosterCount> before, long goldBefore) {
            _observation = new RecruitmentObservation(cart, before, goldBefore);
        }

        /// <summary>Completes the observation after the native call returned normally.</summary>
        /// <param name="after">The per-type roster counts read after the native call.</param>
        /// <param name="goldAfter">The hero gold read after the native call.</param>
        /// <remarks>
        /// A matching result adds one empty healthy record per recruited recruit in a single
        /// update; any mismatch records the reason and blocks further operations without
        /// inventing records or repeating the native hire.
        /// </remarks>
        internal void CompleteRecruitment(IReadOnlyDictionary<string, RecruitmentRosterCount> after, long goldAfter) {
            RecruitmentObservation? observation = _observation;
            _observation = null;
            if (observation == null) {
                return;
            }
            RecruitmentRosterCount beforeSource = CountOf(observation.Before, FirstChainProfile.SourceTroopId);
            RecruitmentRosterCount afterSource = CountOf(after, FirstChainProfile.SourceTroopId);
            RecruitmentRosterCount beforeTarget = CountOf(observation.Before, FirstChainProfile.TargetTroopId);
            RecruitmentRosterCount afterTarget = CountOf(after, FirstChainProfile.TargetTroopId);
            bool untouched = afterSource == beforeSource && afterTarget == beforeTarget
                && goldAfter == observation.GoldBefore;
            if (untouched) {
                // An early exit without any world change simply resets the observation (plan §10.3).
                return;
            }
            if (!RecruitmentReconciliation.TryReconcile(observation.Cart, FirstChainProfile.SourceTroopId,
                FirstChainProfile.TargetTroopId, observation.Before, after,
                observation.GoldBefore, goldAfter, out int recruitedCount, out string mismatch)) {
                Fault("RecruitmentMismatch: " + mismatch);
                return;
            }
            if (recruitedCount == 0) {
                return;
            }
            for (int index = 0; index < recruitedCount; index++) {
                _records.Add(new IndividualSoldierRecord(_nextSoldierId, FirstChainProfile.SourceTroopId,
                    IndividualSoldierState.Healthy, new List<PersonalEquipmentSlot>(), 0));
                _nextSoldierId++;
            }
            _revision++;
        }

        /// <summary>Aborts the observation after an exception or an early exit of the native call.</summary>
        /// <param name="after">The per-type roster counts read after the failed call.</param>
        /// <param name="goldAfter">The hero gold read after the failed call.</param>
        /// <remarks>
        /// An untouched world simply clears the observation; a partially changed world records
        /// the mismatch and blocks further operations instead of replaying the native hire.
        /// </remarks>
        internal void AbortRecruitment(IReadOnlyDictionary<string, RecruitmentRosterCount> after, long goldAfter) {
            RecruitmentObservation? observation = _observation;
            _observation = null;
            if (observation == null) {
                return;
            }
            RecruitmentRosterCount beforeSource = CountOf(observation.Before, FirstChainProfile.SourceTroopId);
            RecruitmentRosterCount afterSource = CountOf(after, FirstChainProfile.SourceTroopId);
            RecruitmentRosterCount beforeTarget = CountOf(observation.Before, FirstChainProfile.TargetTroopId);
            RecruitmentRosterCount afterTarget = CountOf(after, FirstChainProfile.TargetTroopId);
            bool untouched = afterSource == beforeSource && afterTarget == beforeTarget
                && goldAfter == observation.GoldBefore;
            if (!untouched) {
                Fault("RecruitmentInterrupted: the world changed during the failed recruitment call. "
                    + "Load the original test save.");
            }
        }

        /// <summary>Checks whether an operation ID was already finalized in the registry.</summary>
        /// <param name="operationId">The operation ID to look for.</param>
        /// <returns>True when any record carries this ID as its last mutation.</returns>
        internal bool IsOperationApplied(long operationId) {
            foreach (IndividualSoldierRecord record in _records) {
                if (record.LastMutationId == operationId) {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Applies one finalized upgrade to the records and returns replaced items.</summary>
        /// <param name="plans">The per-soldier keep/take/return plans in stable order.</param>
        /// <param name="operationId">The operation ID that marks these plans as applied.</param>
        /// <param name="elements">The live elements of the taken stacks, captured before removal.</param>
        /// <exception cref="InvalidOperationException">Thrown when a record, slot, or element is missing; the commit treats it as uncertain.</exception>
        /// <remarks>
        /// Returns are added back to the party inventory by the caller through the same item
        /// operations; this method only fixes the registry slots and the operation marker.
        /// </remarks>
        internal void ApplyUpgrade(IReadOnlyList<SoldierAllocationPlan> plans, long operationId,
            IReadOnlyDictionary<ItemStackKey, EquipmentElement> elements) {
            foreach (SoldierAllocationPlan plan in plans) {
                IndividualSoldierRecord? record = null;
                foreach (IndividualSoldierRecord candidate in _records) {
                    if (candidate.SoldierId == plan.SoldierId) {
                        record = candidate;
                        break;
                    }
                }
                if (record == null) {
                    throw new InvalidOperationException("Missing soldier record " + plan.SoldierId + ".");
                }
                record.Slots ??= new List<PersonalEquipmentSlot>();
                foreach (ItemStackKey key in plan.ReturnItems) {
                    record.Slots.RemoveAll(slot => SlotKey(slot) == key);
                }
                foreach (SlotAssignment take in plan.Take) {
                    if (!elements.TryGetValue(take.Key, out EquipmentElement element) || element.Item == null) {
                        throw new InvalidOperationException("Missing taken element " + take.Key.ToLockString() + ".");
                    }
                    record.Slots.RemoveAll(slot => slot.SlotIndex == take.SlotIndex);
                    record.Slots.Add(new PersonalEquipmentSlot(take.SlotIndex, element,
                        take.Key.ItemId, take.Key.ModifierId));
                }
                foreach (SlotAssignment keep in plan.Keep) {
                    bool found = false;
                    foreach (PersonalEquipmentSlot slot in record.Slots) {
                        if (slot.SlotIndex == keep.SlotIndex && SlotKey(slot) == keep.Key) {
                            found = true;
                            break;
                        }
                    }
                    if (!found) {
                        throw new InvalidOperationException("Missing kept slot " + keep.SlotIndex
                            + " for soldier " + plan.SoldierId + ".");
                    }
                }
                record.LastMutationId = operationId;
                // The roster stack becomes the target troop at commit, so the record must follow.
                // The battle coordinator compares record troop types against roster types per
                // troop; records that keep the source type while the roster holds infantrymen
                // raise BattleAmbiguous and block the whole battle (2026-12-22 in-game runs).
                record.TroopId = FirstChainProfile.TargetTroopId;
            }
            _revision = operationId;
        }

        /// <summary>Reads the exact stack key of one saved slot with normalized control IDs.</summary>
        private static ItemStackKey SlotKey(PersonalEquipmentSlot slot) {
            return ItemStackKey.Create(slot.ItemId, slot.ModifierId);
        }

        /// <summary>Reports the registry state and any blocking fault without changing data.</summary>
        internal string Describe() {
            var text = new StringBuilder($"schema={_schema}; phase={_loadPhase}; scenario={Display(_scenarioId)}; "
                + $"nextSoldierId={_nextSoldierId}; revision={_revision}; battlePending={_battlePending}; "
                + $"records={_records.Count}\n");
            if (!string.IsNullOrEmpty(_fault)) {
                text.AppendLine("REGISTRY FAULT: " + _fault);
            }
            foreach (IndividualSoldierRecord record in _records) {
                text.AppendLine($"soldier {record.SoldierId}: troop={Display(record.TroopId)} state={record.State} "
                    + $"slots={record.Slots.Count} lastMutation={record.LastMutationId}");
            }
            return text.ToString();
        }

        /// <summary>Records a visible first failure and blocks further registry operations.</summary>
        private void Fault(string error) {
            if (string.IsNullOrEmpty(_fault)) {
                _fault = error;
            }
        }

        /// <summary>Reads one troop count with a zero default for absent types.</summary>
        private static RecruitmentRosterCount CountOf(IReadOnlyDictionary<string, RecruitmentRosterCount> counts,
            string troopId) {
            return counts.TryGetValue(troopId, out RecruitmentRosterCount value) ? value : default;
        }

        /// <summary>Displays an empty control string with the console's explicit token.</summary>
        private static string Display(string value) {
            return string.IsNullOrEmpty(value) ? "none" : value;
        }

        /// <summary>The non-persistent snapshot of one observed recruitment basket call.</summary>
        private sealed class RecruitmentObservation {
            /// <summary>Creates one observation snapshot.</summary>
            /// <param name="cart">The cart entries from before the call.</param>
            /// <param name="before">The roster counts from before the call.</param>
            /// <param name="goldBefore">The hero gold from before the call.</param>
            internal RecruitmentObservation(IReadOnlyList<RecruitmentCartEntry> cart,
                IReadOnlyDictionary<string, RecruitmentRosterCount> before, long goldBefore) {
                Cart = cart;
                Before = before;
                GoldBefore = goldBefore;
            }

            /// <summary>The cart entries from before the call.</summary>
            internal IReadOnlyList<RecruitmentCartEntry> Cart { get; }

            /// <summary>The roster counts from before the call.</summary>
            internal IReadOnlyDictionary<string, RecruitmentRosterCount> Before { get; }

            /// <summary>The hero gold from before the call.</summary>
            internal long GoldBefore { get; }
        }
    }
}
