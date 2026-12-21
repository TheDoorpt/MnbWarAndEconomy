using System;
using System.Collections.Generic;
using System.Text;
using TaleWorlds.CampaignSystem;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>Owns the persisted individual-equipment registry and its save contract.</summary>
    /// <remarks>
    /// This behavior only stores and validates records; recruitment, upgrades, and battles are
    /// implemented in later portions. A new campaign starts disabled; a loaded record is applied
    /// through the pure validator and never repaired silently. The registry is owned exclusively
    /// by this behavior and the first-chain behavior must not write these keys (plan §6.7).
    /// </remarks>
    public sealed class IndividualEquipmentCampaignBehavior : CampaignBehaviorBase {
        private int _schema = IndividualStateValidation.CurrentSchema;
        private string _scenarioId = "";
        private int _nextSoldierId = 1;
        private bool _battlePending;
        private string _fault = "";
        private readonly List<IndividualSoldierRecord> _records = new();
        private IndividualStatePhase _loadPhase = IndividualStatePhase.Disabled;

        /// <summary>True when the loaded registry blocks new operations until the original save is loaded.</summary>
        internal bool IsRecoveryRequired => _loadPhase == IndividualStatePhase.RecoveryRequired;

        /// <summary>True when the loaded registry is complete and usable.</summary>
        internal bool IsReady => _loadPhase == IndividualStatePhase.Valid;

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
            if (found == 0) {
                _records.Clear();
                _schema = IndividualStateValidation.CurrentSchema;
                _scenarioId = "";
                _nextSoldierId = 1;
                _battlePending = false;
                _fault = "";
                _loadPhase = IndividualStatePhase.Disabled;
                return;
            }
            List<IndividualSoldierRecord> records = record.Records ?? new List<IndividualSoldierRecord>();
            IndividualStateLoadResult result = IndividualStateValidation.Validate(record.Schema,
                record.ScenarioId ?? "", record.NextSoldierId, records, record.BattlePending);
            _records.Clear();
            switch (result.Phase) {
                case IndividualStatePhase.Disabled:
                    _schema = IndividualStateValidation.CurrentSchema;
                    _scenarioId = "";
                    _nextSoldierId = 1;
                    _battlePending = false;
                    _fault = "";
                    _loadPhase = IndividualStatePhase.Disabled;
                    break;
                case IndividualStatePhase.Valid:
                    _schema = record.Schema;
                    _scenarioId = record.ScenarioId ?? "";
                    _nextSoldierId = record.NextSoldierId;
                    _battlePending = record.BattlePending;
                    _records.AddRange(result.Records);
                    _fault = "";
                    _loadPhase = IndividualStatePhase.Valid;
                    break;
                default:
                    _schema = IndividualStateValidation.CurrentSchema;
                    _scenarioId = "";
                    _nextSoldierId = 1;
                    _battlePending = false;
                    _fault = string.Join("; ", result.Reasons);
                    _loadPhase = IndividualStatePhase.RecoveryRequired;
                    break;
            }
        }

        /// <summary>Reports the registry state and any blocking fault without changing data.</summary>
        internal string Describe() {
            var text = new StringBuilder($"schema={_schema}; phase={_loadPhase}; scenario={Display(_scenarioId)}; "
                + $"nextSoldierId={_nextSoldierId}; battlePending={_battlePending}; records={_records.Count}\n");
            if (!string.IsNullOrEmpty(_fault)) {
                text.AppendLine("REGISTRY FAULT: " + _fault);
            }
            foreach (IndividualSoldierRecord record in _records) {
                text.AppendLine($"soldier {record.SoldierId}: troop={Display(record.TroopId)} state={record.State} "
                    + $"slots={record.Slots.Count} lastMutation={record.LastMutationId}");
            }
            return text.ToString();
        }

        /// <summary>Displays an empty control string with the console's explicit token.</summary>
        private static string Display(string value) {
            return string.IsNullOrEmpty(value) ? "none" : value;
        }
    }
}
