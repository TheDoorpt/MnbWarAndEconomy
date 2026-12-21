using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>The load validation result of one persisted state record pair.</summary>
    internal enum IndividualStatePhase {
        /// <summary>No record was ever written; the profile stays disabled.</summary>
        Disabled,

        /// <summary>The record is complete and valid; operations may proceed after the world check.</summary>
        Valid,

        /// <summary>The record is incomplete, corrupted, or belongs to another profile; operations are blocked.</summary>
        RecoveryRequired
    }

    /// <summary>One validated load result with its diagnostic reasons.</summary>
    internal sealed class IndividualStateLoadResult {
        /// <summary>Creates one load result.</summary>
        /// <param name="phase">The validation phase.</param>
        /// <param name="schema">The schema value read from the record.</param>
        /// <param name="scenarioId">The control scenario ID read from the record.</param>
        /// <param name="nextSoldierId">The next unused positive soldier ID.</param>
        /// <param name="records">The validated soldier records.</param>
        /// <param name="battlePending">Whether an unfinished battle marker was saved.</param>
        /// <param name="revision">The registry revision read from the record.</param>
        /// <param name="reasons">The structured reasons; empty for a valid result.</param>
        internal IndividualStateLoadResult(IndividualStatePhase phase, int schema, string scenarioId,
            int nextSoldierId, IReadOnlyList<IndividualSoldierRecord> records, bool battlePending,
            long revision, IReadOnlyList<string> reasons) {
            Phase = phase;
            Schema = schema;
            ScenarioId = scenarioId;
            NextSoldierId = nextSoldierId;
            Records = records;
            BattlePending = battlePending;
            Revision = revision;
            Reasons = reasons;
        }

        /// <summary>The validation phase.</summary>
        internal IndividualStatePhase Phase { get; }

        /// <summary>The schema value read from the record.</summary>
        internal int Schema { get; }

        /// <summary>The control scenario ID read from the record.</summary>
        internal string ScenarioId { get; }

        /// <summary>The next unused positive soldier ID.</summary>
        internal int NextSoldierId { get; }

        /// <summary>The validated soldier records.</summary>
        internal IReadOnlyList<IndividualSoldierRecord> Records { get; }

        /// <summary>Whether an unfinished battle marker was saved.</summary>
        internal bool BattlePending { get; }

        /// <summary>The registry revision read from the record.</summary>
        internal long Revision { get; }

        /// <summary>The structured reasons; empty for a valid result.</summary>
        internal IReadOnlyList<string> Reasons { get; }
    }

    /// <summary>Pure validation of the persisted individual-equipment state against the plan В§6.6/В§6.7 rules.</summary>
    /// <remarks>
    /// This class never mutates the campaign and never repairs data: an invalid record always
    /// becomes <see cref="IndividualStatePhase.RecoveryRequired"/> with the exact reason, and a
    /// missing record stays disabled. The behavior applies the result after reading its keys.
    /// </remarks>
    internal static class IndividualStateValidation {
        /// <summary>The only schema this validator accepts.</summary>
        internal const int CurrentSchema = 1;

        /// <summary>The maximum supported record count for this prototype scope.</summary>
        internal const int MaxRecords = 64;

        /// <summary>Validates a loaded record set and returns the phase with reasons.</summary>
        /// <param name="schema">The schema value read from the save.</param>
        /// <param name="scenarioId">The control scenario ID read from the save.</param>
        /// <param name="nextSoldierId">The next unused soldier ID read from the save.</param>
        /// <param name="records">The soldier records read from the save.</param>
        /// <param name="battlePending">The unfinished-battle marker read from the save.</param>
        /// <param name="revision">The registry revision read from the save.</param>
        /// <returns>The validated phase, normalized values, and structured reasons.</returns>
        /// <remarks>
        /// An empty record set with no scenario ID and no battle marker is the legitimate disabled
        /// state of a fresh campaign; every other invalid combination becomes RecoveryRequired.
        /// </remarks>
        internal static IndividualStateLoadResult Validate(int schema, string scenarioId, int nextSoldierId,
            IReadOnlyList<IndividualSoldierRecord> records, bool battlePending, long revision = 0) {
            var reasons = new List<string>();
            bool empty = records == null || records.Count == 0;
            if (empty && string.IsNullOrEmpty(scenarioId) && !battlePending) {
                return new IndividualStateLoadResult(IndividualStatePhase.Disabled, schema, scenarioId ?? "",
                    nextSoldierId, Array.Empty<IndividualSoldierRecord>(), false, revision, Array.Empty<string>());
            }
            if (schema != CurrentSchema) {
                reasons.Add("UnsupportedSchema:" + schema);
            }
            if (string.IsNullOrWhiteSpace(scenarioId)) {
                reasons.Add("MissingScenarioId");
            }
            if (nextSoldierId < 1) {
                reasons.Add("InvalidNextSoldierId:" + nextSoldierId);
            }
            if (revision < 0) {
                reasons.Add("NegativeRevision:" + revision);
            }
            if (records == null) {
                reasons.Add("NullRecordList");
                return Recovery(schema, scenarioId, nextSoldierId, revision, reasons);
            }
            if (records.Count > MaxRecords) {
                reasons.Add("TooManyRecords:" + records.Count);
            }
            var seenIds = new HashSet<int>();
            foreach (IndividualSoldierRecord record in records) {
                ValidateRecord(record, seenIds, nextSoldierId, reasons);
            }
            if (reasons.Count > 0) {
                return Recovery(schema, scenarioId, nextSoldierId, revision, reasons);
            }
            return new IndividualStateLoadResult(IndividualStatePhase.Valid, schema, scenarioId,
                nextSoldierId, records, battlePending, revision, Array.Empty<string>());
        }

        /// <summary>Validates one record's identity, state, and slot integrity.</summary>
        private static void ValidateRecord(IndividualSoldierRecord record, HashSet<int> seenIds,
            int nextSoldierId, List<string> reasons) {
            if (record == null) {
                reasons.Add("NullRecord");
                return;
            }
            if (record.SoldierId < 1 || !seenIds.Add(record.SoldierId)) {
                reasons.Add("InvalidOrDuplicateSoldierId:" + record.SoldierId);
            }
            if (record.SoldierId >= nextSoldierId) {
                reasons.Add("SoldierIdBeyondCounter:" + record.SoldierId);
            }
            if (string.IsNullOrWhiteSpace(record.TroopId)) {
                reasons.Add("MissingTroopId:" + record.SoldierId);
            }
            if (!Enum.IsDefined(typeof(IndividualSoldierState), record.State)) {
                reasons.Add("InvalidState:" + record.State + ":soldier=" + record.SoldierId);
            }
            if (record.LastMutationId < 0) {
                reasons.Add("NegativeMutationId:" + record.LastMutationId + ":soldier=" + record.SoldierId);
            }
            if (record.Slots == null) {
                reasons.Add("NullSlots:" + record.SoldierId);
                return;
            }
            var seenSlots = new HashSet<int>();
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (PersonalEquipmentSlot slot in record.Slots) {
                ValidateSlot(slot, seenSlots, seenKeys, record.SoldierId, reasons);
            }
        }

        /// <summary>Validates one slot's index range and its element/control consistency.</summary>
        private static void ValidateSlot(PersonalEquipmentSlot slot, HashSet<int> seenSlots, HashSet<string> seenKeys,
            int soldierId, List<string> reasons) {
            if (slot == null) {
                reasons.Add("NullSlot:soldier=" + soldierId);
                return;
            }
            if (slot.SlotIndex < 0 || slot.SlotIndex >= 12) {
                reasons.Add("SlotIndexOutOfRange:" + slot.SlotIndex + ":soldier=" + soldierId);
            }
            else if (!seenSlots.Add(slot.SlotIndex)) {
                reasons.Add("DuplicateSlotIndex:" + slot.SlotIndex + ":soldier=" + soldierId);
            }
            ItemObject? item = slot.Element.Item;
            bool hasControlId = !string.IsNullOrEmpty(slot.ItemId);
            if (item == null) {
                if (hasControlId) {
                    reasons.Add("MissingItemWithControlId:" + slot.ItemId + ":soldier=" + soldierId);
                }
                return;
            }
            if (!string.Equals(item.StringId, slot.ItemId, StringComparison.Ordinal)) {
                reasons.Add("ControlItemMismatch:" + slot.ItemId + ":" + item.StringId + ":soldier=" + soldierId);
            }
            string modifierId = NormalizeModifier(slot.Element.ItemModifier);
            if (!string.Equals(modifierId, slot.ModifierId, StringComparison.Ordinal)) {
                reasons.Add("ControlModifierMismatch:" + slot.ModifierId + ":" + modifierId + ":soldier=" + soldierId);
            }
            if (!seenKeys.Add(item.StringId + "\u0000" + modifierId)) {
                reasons.Add("DuplicateItemInKit:" + item.StringId + ":soldier=" + soldierId);
            }
        }

        /// <summary>Normalizes a modifier to the control string, matching the inventory key rules.</summary>
        /// <param name="modifier">The live modifier, or null for no modifier.</param>
        /// <returns>The empty string for no modifier, a null ID, or the custom <c>none</c>; otherwise its ID.</returns>
        /// <remarks>
        /// A bare managed <c>ItemModifier</c> exposes a null <c>StringId</c>, and the game stores
        /// the unmodified marker as <c>none</c>; both normalize to the empty control string so the
        /// saved control IDs stay comparable with <c>ItemStackKey</c>.
        /// </remarks>
        private static string NormalizeModifier(ItemModifier? modifier) {
            if (modifier == null) {
                return "";
            }
            string id = modifier.StringId;
            return string.IsNullOrEmpty(id) || string.Equals(id, "none", StringComparison.Ordinal) ? "" : id;
        }

        /// <summary>Builds the recovery result carrying every collected reason.</summary>
        private static IndividualStateLoadResult Recovery(int schema, string scenarioId, int nextSoldierId,
            long revision, List<string> reasons) {
            return new IndividualStateLoadResult(IndividualStatePhase.RecoveryRequired, schema, scenarioId,
                nextSoldierId, Array.Empty<IndividualSoldierRecord>(), false, revision, reasons);
        }
    }
}
