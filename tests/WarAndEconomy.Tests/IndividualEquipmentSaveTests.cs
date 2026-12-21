using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using WarAndEconomy.Equipment.Individual;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Tests the individual registry SyncData contract without a game world or native serializer.</summary>
    public class IndividualEquipmentSaveTests {
        /// <summary>Round-trips an empty disabled registry through its single record key.</summary>
        [Fact]
        public void SyncData_EmptyRegistry_RoundTrips() {
            Dictionary<string, object?> saved = Save(new IndividualEquipmentCampaignBehavior());
            IndividualStateRecord original = ReadRecord(saved);
            var loaded = new IndividualEquipmentCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(saved, false));
            Dictionary<string, object?> again = Save(loaded);
            IndividualStateRecord restored = ReadRecord(again);
            Assert.Single(saved);
            Assert.Equal(original.Schema, restored.Schema);
            Assert.Equal(original.ScenarioId, restored.ScenarioId);
            Assert.Equal(original.NextSoldierId, restored.NextSoldierId);
            Assert.Equal(original.BattlePending, restored.BattlePending);
            Assert.Equal(original.Fault, restored.Fault);
            Assert.NotNull(restored.Records);
            Assert.Empty(restored.Records);
        }

        /// <summary>Treats a completely absent behavior record as a fresh disabled registry.</summary>
        [Fact]
        public void SyncData_NoPriorKeys_LeavesRegistryDisabled() {
            var loaded = new IndividualEquipmentCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(new Dictionary<string, object?>(), false));
            Dictionary<string, object?> saved = Save(loaded);
            IndividualStateRecord record = ReadRecord(saved);
            Assert.Equal(IndividualStateValidation.CurrentSchema, record.Schema);
            Assert.Equal(1, record.NextSoldierId);
            Assert.False(record.BattlePending);
            Assert.Equal("", record.Fault);
        }

        /// <summary>Round-trips a valid filled registry with exact slots and control IDs.</summary>
        [Fact]
        public void SyncData_FilledRegistry_RoundTripsRecordsAndSlots() {
            var record = new IndividualSoldierRecord(7, "imperial_recruit", IndividualSoldierState.Healthy,
                new List<PersonalEquipmentSlot> {
                    new PersonalEquipmentSlot(0, new EquipmentElement(new ItemObject("simple_sabre_sword_t2"),
                        new ItemModifier()), "simple_sabre_sword_t2", ""),
                },
                3);
            Dictionary<string, object?> saved = SaveRecords(new List<IndividualSoldierRecord> { record },
                "test_scenario", 8);
            var loaded = new IndividualEquipmentCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(saved, false));
            Dictionary<string, object?> again = Save(loaded);
            IndividualStateRecord restored = ReadRecord(again);
            Assert.NotNull(restored.Records);
            Assert.Single(restored.Records);
            IndividualSoldierRecord soldier = restored.Records[0];
            Assert.Equal(7, soldier.SoldierId);
            Assert.Equal("imperial_recruit", soldier.TroopId);
            Assert.Equal(IndividualSoldierState.Healthy, soldier.State);
            Assert.Equal(3, soldier.LastMutationId);
            Assert.NotNull(soldier.Slots);
            PersonalEquipmentSlot slot = Assert.Single(soldier.Slots);
            Assert.Equal(0, slot.SlotIndex);
            Assert.Equal("simple_sabre_sword_t2", slot.ItemId);
            Assert.Equal("", slot.ModifierId);
            Assert.Equal("test_scenario", restored.ScenarioId);
            Assert.Equal(8, restored.NextSoldierId);
            Assert.Equal("", restored.Fault);
        }

        /// <summary>Rejects an unknown schema instead of treating it as a newer format.</summary>
        [Fact]
        public void SyncData_UnknownSchema_RequiresRecovery() {
            Dictionary<string, object?> saved = SaveRecords(new List<IndividualSoldierRecord>(),
                "test_scenario", 1);
            IndividualStateRecord record = ReadRecord(saved);
            record.Schema = 2;
            saved["registry"] = record;
            var loaded = new IndividualEquipmentCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(saved, false));
            Dictionary<string, object?> again = Save(loaded);
            IndividualStateRecord restored = ReadRecord(again);
            Assert.Equal(IndividualStateValidation.CurrentSchema, restored.Schema);
            Assert.Contains("UnsupportedSchema:2", restored.Fault);
        }

        /// <summary>Rejects a missing scenario ID when the registry claims any content.</summary>
        [Theory]
        [InlineData("")]
        [InlineData(null)]
        public void SyncData_MissingScenarioId_WithRecords_RequiresRecovery(string? scenarioId) {
            var record = new IndividualSoldierRecord(1, "imperial_recruit", IndividualSoldierState.Healthy,
                new List<PersonalEquipmentSlot>(), 0);
            Dictionary<string, object?> saved = SaveRecords(new List<IndividualSoldierRecord> { record },
                scenarioId ?? "", 2);
            SetScenarioId(saved, scenarioId);
            var loaded = new IndividualEquipmentCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(saved, false));
            Dictionary<string, object?> again = Save(loaded);
            IndividualStateRecord restored = ReadRecord(again);
            Assert.Contains("MissingScenarioId", restored.Fault);
        }

        /// <summary>Treats an empty registry without a scenario ID as the disabled state, not corruption.</summary>
        [Fact]
        public void SyncData_MissingScenarioId_EmptyRegistry_IsDisabled() {
            Dictionary<string, object?> saved = SaveRecords(new List<IndividualSoldierRecord>(), "", 1);
            SetScenarioId(saved, null);
            var loaded = new IndividualEquipmentCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(saved, false));
            Dictionary<string, object?> again = Save(loaded);
            IndividualStateRecord restored = ReadRecord(again);
            Assert.Equal("", restored.Fault);
            Assert.NotNull(restored.Records);
            Assert.Empty(restored.Records);
        }

        /// <summary>Rejects a non-positive next-ID counter.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(-5)]
        public void SyncData_InvalidNextId_RequiresRecovery(int nextId) {
            Dictionary<string, object?> saved = SaveRecords(new List<IndividualSoldierRecord>(),
                "test_scenario", nextId);
            var loaded = new IndividualEquipmentCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(saved, false));
            Dictionary<string, object?> again = Save(loaded);
            IndividualStateRecord restored = ReadRecord(again);
            Assert.Contains("InvalidNextSoldierId", restored.Fault);
        }

        /// <summary>Rejects duplicate soldier IDs.</summary>
        [Fact]
        public void SyncData_DuplicateSoldierId_RequiresRecovery() {
            var record = new IndividualSoldierRecord(5, "imperial_recruit", IndividualSoldierState.Healthy,
                new List<PersonalEquipmentSlot>(), 0);
            Dictionary<string, object?> saved = SaveRecords(new List<IndividualSoldierRecord> { record, record },
                "test_scenario", 6);
            var loaded = new IndividualEquipmentCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(saved, false));
            Dictionary<string, object?> again = Save(loaded);
            IndividualStateRecord restored = ReadRecord(again);
            Assert.Contains("InvalidOrDuplicateSoldierId:5", restored.Fault);
        }

        /// <summary>Rejects a record ID that the counter has not reached yet.</summary>
        [Fact]
        public void SyncData_SoldierIdBeyondCounter_RequiresRecovery() {
            var record = new IndividualSoldierRecord(9, "imperial_recruit", IndividualSoldierState.Healthy,
                new List<PersonalEquipmentSlot>(), 0);
            Dictionary<string, object?> saved = SaveRecords(new List<IndividualSoldierRecord> { record },
                "test_scenario", 6);
            var loaded = new IndividualEquipmentCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(saved, false));
            Dictionary<string, object?> again = Save(loaded);
            IndividualStateRecord restored = ReadRecord(again);
            Assert.Contains("SoldierIdBeyondCounter:9", restored.Fault);
        }

        /// <summary>Rejects a slot whose control IDs disagree with the live element.</summary>
        [Fact]
        public void SyncData_ControlMismatch_RequiresRecovery() {
            var record = new IndividualSoldierRecord(1, "imperial_recruit", IndividualSoldierState.Healthy,
                new List<PersonalEquipmentSlot> {
                    new PersonalEquipmentSlot(0, new EquipmentElement(new ItemObject("actual_item")),
                        "claimed_item", ""),
                },
                0);
            Dictionary<string, object?> saved = SaveRecords(new List<IndividualSoldierRecord> { record },
                "test_scenario", 2);
            var loaded = new IndividualEquipmentCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(saved, false));
            Dictionary<string, object?> again = Save(loaded);
            IndividualStateRecord restored = ReadRecord(again);
            Assert.Contains("ControlItemMismatch", restored.Fault);
        }

        /// <summary>Rejects a missing live item while its control ID claims one.</summary>
        [Fact]
        public void SyncData_MissingItemWithControlId_RequiresRecovery() {
            var record = new IndividualSoldierRecord(1, "imperial_recruit", IndividualSoldierState.Healthy,
                new List<PersonalEquipmentSlot> {
                    new PersonalEquipmentSlot(0, default, "claimed_item", ""),
                },
                0);
            Dictionary<string, object?> saved = SaveRecords(new List<IndividualSoldierRecord> { record },
                "test_scenario", 2);
            var loaded = new IndividualEquipmentCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(saved, false));
            Dictionary<string, object?> again = Save(loaded);
            IndividualStateRecord restored = ReadRecord(again);
            Assert.Contains("MissingItemWithControlId", restored.Fault);
        }

        /// <summary>Rejects duplicate slot indexes and duplicate items inside one kit.</summary>
        [Theory]
        [InlineData("slot")]
        [InlineData("item")]
        public void SyncData_DuplicateSlots_RequiresRecovery(string kind) {
            ItemObject sword = new("simple_sabre_sword_t2");
            var slots = kind == "slot"
                ? new List<PersonalEquipmentSlot> {
                    new PersonalEquipmentSlot(0, new EquipmentElement(sword), sword.StringId, ""),
                    new PersonalEquipmentSlot(0, new EquipmentElement(new ItemObject("other")), "other", ""),
                }
                : new List<PersonalEquipmentSlot> {
                    new PersonalEquipmentSlot(0, new EquipmentElement(sword), sword.StringId, ""),
                    new PersonalEquipmentSlot(5, new EquipmentElement(sword), sword.StringId, ""),
                };
            var record = new IndividualSoldierRecord(1, "imperial_recruit", IndividualSoldierState.Healthy, slots, 0);
            Dictionary<string, object?> saved = SaveRecords(new List<IndividualSoldierRecord> { record },
                "test_scenario", 2);
            var loaded = new IndividualEquipmentCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(saved, false));
            Dictionary<string, object?> again = Save(loaded);
            IndividualStateRecord restored = ReadRecord(again);
            Assert.NotEqual("", restored.Fault);
        }

        /// <summary>Keeps a valid battle marker without treating it as corruption.</summary>
        [Fact]
        public void SyncData_BattlePendingMarker_RoundTrips() {
            Dictionary<string, object?> saved = SaveRecords(new List<IndividualSoldierRecord>(),
                "test_scenario", 1);
            IndividualStateRecord record = ReadRecord(saved);
            record.BattlePending = true;
            saved["registry"] = record;
            var loaded = new IndividualEquipmentCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(saved, false));
            Dictionary<string, object?> again = Save(loaded);
            IndividualStateRecord restored = ReadRecord(again);
            Assert.True(restored.BattlePending);
            Assert.Equal("", restored.Fault);
        }

        /// <summary>Builds a record dictionary with the given records, scenario, and counter.</summary>
        private static Dictionary<string, object?> SaveRecords(List<IndividualSoldierRecord> records,
            string scenarioId, int nextId) {
            var record = new IndividualStateRecord {
                Schema = IndividualStateValidation.CurrentSchema,
                ScenarioId = scenarioId,
                NextSoldierId = nextId,
                BattlePending = false,
                Fault = "",
                Records = records,
            };
            return new Dictionary<string, object?> { ["registry"] = record };
        }

        /// <summary>Reads the registry record with an explicit null check.</summary>
        private static IndividualStateRecord ReadRecord(Dictionary<string, object?> values) {
            Assert.True(values.TryGetValue("registry", out object? value));
            Assert.NotNull(value);
            Assert.IsType<IndividualStateRecord>(value);
            return (IndividualStateRecord)value;
        }

        /// <summary>Writes a possibly null scenario ID through a nullable-local to satisfy the compiler.</summary>
        private static void SetScenarioId(Dictionary<string, object?> values, string? scenarioId) {
            IndividualStateRecord record = ReadRecord(values);
            string? value = scenarioId;
            record.ScenarioId = value;
            values["registry"] = record;
        }

        /// <summary>Captures exactly the keys used by the production registry behavior.</summary>
        private static Dictionary<string, object?> Save(IndividualEquipmentCampaignBehavior behavior) {
            var values = new Dictionary<string, object?>();
            behavior.SyncData(new MemoryDataStore(values, true));
            return values;
        }
    }
}
