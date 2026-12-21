using System;
using System.Collections.Generic;
using System.Text;
using TaleWorlds.CampaignSystem;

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

        /// <summary>True when the loaded registry blocks new operations until the original save is loaded.</summary>
        internal bool IsRecoveryRequired => _loadPhase == IndividualStatePhase.RecoveryRequired;

        /// <summary>True when the loaded registry is complete and usable.</summary>
        internal bool IsReady => _loadPhase == IndividualStatePhase.Valid;

        /// <summary>True when the first-chain profile is activated in this campaign.</summary>
        internal bool IsProfileActive => _loadPhase == IndividualStatePhase.Valid
            && string.Equals(_scenarioId, FirstChainProfile.Id, StringComparison.Ordinal);

        /// <summary>True when the registry holds records, a fault, or a pending battle marker.</summary>
        internal bool HasCommitment => _loadPhase != IndividualStatePhase.Disabled || _records.Count > 0
            || _battlePending || !string.IsNullOrEmpty(_fault);

        /// <summary>Registers no automatic campaign mutations in this milestone.</summary>
        public override void RegisterEvents() {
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
                    _fault = "";
                    _loadPhase = IndividualStatePhase.Valid;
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

        /// <summary>Activates the first-chain profile after all caller-side gates passed.</summary>
        /// <param name="scenarioId">The profile scenario ID to store.</param>
        /// <returns>The confirmation message for the console.</returns>
        /// <remarks>
        /// The caller must have checked the debug gate, mode exclusivity, and the absence of
        /// supported troops in the main party (plan §10.2); this method only stores the profile.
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
