using System;
using System.Collections.Generic;
using WarAndEconomy.Equipment.Individual;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the pure registry validation rules without a campaign or datastore.</summary>
    public class IndividualStateValidationTests {
        /// <summary>Accepts a minimal complete record set.</summary>
        [Fact]
        public void Validate_CompleteRecords_Accepts() {
            var record = new IndividualSoldierRecord(1, "imperial_recruit", IndividualSoldierState.Healthy,
                new List<PersonalEquipmentSlot>(), 0);
            IndividualStateLoadResult result = IndividualStateValidation.Validate(1, "scenario", 2,
                new List<IndividualSoldierRecord> { record }, false);
            Assert.Equal(IndividualStatePhase.Valid, result.Phase);
            Assert.Empty(result.Reasons);
        }

        /// <summary>Treats an empty record set without a scenario as the disabled state, not corruption.</summary>
        [Fact]
        public void Validate_EmptyRecordsWithoutScenario_IsDisabled() {
            IndividualStateLoadResult result = IndividualStateValidation.Validate(1, "", 1,
                new List<IndividualSoldierRecord>(), false);
            Assert.Equal(IndividualStatePhase.Disabled, result.Phase);
            Assert.Empty(result.Reasons);
        }

        /// <summary>Rejects an empty record set that still claims a pending battle.</summary>
        [Fact]
        public void Validate_EmptyRecordsWithBattlePending_RequiresScenario() {
            IndividualStateLoadResult result = IndividualStateValidation.Validate(1, "", 1,
                new List<IndividualSoldierRecord>(), true);
            Assert.Equal(IndividualStatePhase.RecoveryRequired, result.Phase);
            Assert.Contains(result.Reasons, reason => reason.Contains("MissingScenarioId"));
        }

        /// <summary>Rejects an unsupported schema instead of migrating silently.</summary>
        [Fact]
        public void Validate_UnknownSchema_Rejects() {
            IndividualStateLoadResult result = IndividualStateValidation.Validate(2, "scenario", 1,
                new List<IndividualSoldierRecord>(), false);
            Assert.Equal(IndividualStatePhase.RecoveryRequired, result.Phase);
            Assert.Contains(result.Reasons, reason => reason.Contains("UnsupportedSchema:2"));
        }

        /// <summary>Rejects a missing scenario ID when the registry claims any content.</summary>
        [Fact]
        public void Validate_MissingScenarioIdWithRecords_Rejects() {
            var record = new IndividualSoldierRecord(1, "imperial_recruit", IndividualSoldierState.Healthy,
                new List<PersonalEquipmentSlot>(), 0);
            IndividualStateLoadResult result = IndividualStateValidation.Validate(1, "", 2,
                new List<IndividualSoldierRecord> { record }, false);
            Assert.Equal(IndividualStatePhase.RecoveryRequired, result.Phase);
            Assert.Contains(result.Reasons, reason => reason.Contains("MissingScenarioId"));
        }

        /// <summary>Rejects a non-positive next-ID counter.</summary>
        [Fact]
        public void Validate_InvalidNextId_Rejects() {
            IndividualStateLoadResult result = IndividualStateValidation.Validate(1, "scenario", 0,
                new List<IndividualSoldierRecord>(), false);
            Assert.Equal(IndividualStatePhase.RecoveryRequired, result.Phase);
            Assert.Contains(result.Reasons, reason => reason.Contains("InvalidNextSoldierId:0"));
        }

        /// <summary>Rejects duplicate soldier IDs.</summary>
        [Fact]
        public void Validate_DuplicateSoldierIds_Rejects() {
            var first = new IndividualSoldierRecord(1, "imperial_recruit", IndividualSoldierState.Healthy,
                new List<PersonalEquipmentSlot>(), 0);
            var second = new IndividualSoldierRecord(1, "imperial_recruit", IndividualSoldierState.Healthy,
                new List<PersonalEquipmentSlot>(), 0);
            IndividualStateLoadResult result = IndividualStateValidation.Validate(1, "scenario", 3,
                new List<IndividualSoldierRecord> { first, second }, false);
            Assert.Equal(IndividualStatePhase.RecoveryRequired, result.Phase);
            Assert.Contains(result.Reasons, reason => reason.Contains("InvalidOrDuplicateSoldierId:1"));
        }

        /// <summary>Rejects a record ID that the counter has not reached yet.</summary>
        [Fact]
        public void Validate_SoldierIdBeyondCounter_Rejects() {
            var record = new IndividualSoldierRecord(5, "imperial_recruit", IndividualSoldierState.Healthy,
                new List<PersonalEquipmentSlot>(), 0);
            IndividualStateLoadResult result = IndividualStateValidation.Validate(1, "scenario", 3,
                new List<IndividualSoldierRecord> { record }, false);
            Assert.Equal(IndividualStatePhase.RecoveryRequired, result.Phase);
            Assert.Contains(result.Reasons, reason => reason.Contains("SoldierIdBeyondCounter:5"));
        }

        /// <summary>Rejects a record without a troop control ID.</summary>
        [Fact]
        public void Validate_MissingTroopId_Rejects() {
            var record = new IndividualSoldierRecord(1, "", IndividualSoldierState.Healthy,
                new List<PersonalEquipmentSlot>(), 0);
            IndividualStateLoadResult result = IndividualStateValidation.Validate(1, "scenario", 2,
                new List<IndividualSoldierRecord> { record }, false);
            Assert.Equal(IndividualStatePhase.RecoveryRequired, result.Phase);
            Assert.Contains(result.Reasons, reason => reason.Contains("MissingTroopId:1"));
        }

        /// <summary>Rejects an out-of-range state value.</summary>
        [Fact]
        public void Validate_InvalidState_Rejects() {
            var record = new IndividualSoldierRecord(1, "imperial_recruit", (IndividualSoldierState)99,
                new List<PersonalEquipmentSlot>(), 0);
            IndividualStateLoadResult result = IndividualStateValidation.Validate(1, "scenario", 2,
                new List<IndividualSoldierRecord> { record }, false);
            Assert.Equal(IndividualStatePhase.RecoveryRequired, result.Phase);
            Assert.Contains(result.Reasons, reason => reason.Contains("InvalidState:99"));
        }

        /// <summary>Rejects a negative mutation ID.</summary>
        [Fact]
        public void Validate_NegativeMutationId_Rejects() {
            var record = new IndividualSoldierRecord(1, "imperial_recruit", IndividualSoldierState.Healthy,
                new List<PersonalEquipmentSlot>(), -1);
            IndividualStateLoadResult result = IndividualStateValidation.Validate(1, "scenario", 2,
                new List<IndividualSoldierRecord> { record }, false);
            Assert.Equal(IndividualStatePhase.RecoveryRequired, result.Phase);
            Assert.Contains(result.Reasons, reason => reason.Contains("NegativeMutationId"));
        }

        /// <summary>Rejects an out-of-range or duplicated slot index.</summary>
        [Theory]
        [InlineData(-1)]
        [InlineData(12)]
        public void Validate_InvalidSlotIndex_Rejects(int index) {
            var record = new IndividualSoldierRecord(1, "imperial_recruit", IndividualSoldierState.Healthy,
                new List<PersonalEquipmentSlot> { new PersonalEquipmentSlot(index, default, "", "") }, 0);
            IndividualStateLoadResult result = IndividualStateValidation.Validate(1, "scenario", 2,
                new List<IndividualSoldierRecord> { record }, false);
            Assert.Equal(IndividualStatePhase.RecoveryRequired, result.Phase);
            Assert.Contains(result.Reasons, reason => reason.Contains("SlotIndexOutOfRange"));
        }

        /// <summary>Rejects two slots claiming the same equipment index.</summary>
        [Fact]
        public void Validate_DuplicateSlotIndex_Rejects() {
            var record = new IndividualSoldierRecord(1, "imperial_recruit", IndividualSoldierState.Healthy,
                new List<PersonalEquipmentSlot> {
                    new PersonalEquipmentSlot(0, default, "", ""),
                    new PersonalEquipmentSlot(0, default, "", ""),
                }, 0);
            IndividualStateLoadResult result = IndividualStateValidation.Validate(1, "scenario", 2,
                new List<IndividualSoldierRecord> { record }, false);
            Assert.Equal(IndividualStatePhase.RecoveryRequired, result.Phase);
            Assert.Contains(result.Reasons, reason => reason.Contains("DuplicateSlotIndex:0"));
        }

        /// <summary>Rejects more records than the prototype scope supports.</summary>
        [Fact]
        public void Validate_TooManyRecords_Rejects() {
            var records = new List<IndividualSoldierRecord>();
            for (int id = 1; id <= IndividualStateValidation.MaxRecords + 1; id++) {
                records.Add(new IndividualSoldierRecord(id, "imperial_recruit", IndividualSoldierState.Healthy,
                    new List<PersonalEquipmentSlot>(), 0));
            }
            IndividualStateLoadResult result = IndividualStateValidation.Validate(1, "scenario",
                IndividualStateValidation.MaxRecords + 2, records, false);
            Assert.Equal(IndividualStatePhase.RecoveryRequired, result.Phase);
            Assert.Contains(result.Reasons, reason => reason.Contains("TooManyRecords"));
        }

        /// <summary>Rejects a negative registry revision.</summary>
        [Fact]
        public void Validate_NegativeRevision_Rejects() {
            var record = new IndividualSoldierRecord(1, "imperial_recruit", IndividualSoldierState.Healthy,
                new List<PersonalEquipmentSlot>(), 0);
            IndividualStateLoadResult result = IndividualStateValidation.Validate(1, "scenario", 2,
                new List<IndividualSoldierRecord> { record }, false, -1);
            Assert.Equal(IndividualStatePhase.RecoveryRequired, result.Phase);
            Assert.Contains(result.Reasons, reason => reason.Contains("NegativeRevision:-1"));
        }

        /// <summary>Keeps a valid revision through the validated result.</summary>
        [Fact]
        public void Validate_KeepsRevision() {
            var record = new IndividualSoldierRecord(1, "imperial_recruit", IndividualSoldierState.Healthy,
                new List<PersonalEquipmentSlot>(), 0);
            IndividualStateLoadResult result = IndividualStateValidation.Validate(1, "scenario", 2,
                new List<IndividualSoldierRecord> { record }, false, 42);
            Assert.Equal(IndividualStatePhase.Valid, result.Phase);
            Assert.Equal(42, result.Revision);
        }

        /// <summary>Keeps a valid battle marker without treating it as corruption.</summary>
        [Fact]
        public void Validate_BattlePendingMarker_KeptAsValid() {
            IndividualStateLoadResult result = IndividualStateValidation.Validate(1, "scenario", 1,
                new List<IndividualSoldierRecord>(), true);
            Assert.Equal(IndividualStatePhase.Valid, result.Phase);
            Assert.True(result.BattlePending);
        }
    }
}
