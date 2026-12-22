using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using WarAndEconomy.Equipment.Individual;
using WarAndEconomy.Items;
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

        /// <summary>
        /// The upgrade commit syncs the record troop type to the target troop.
        /// </summary>
        /// <remarks>
        /// Regression for the 2026-12-22 battle runs: records that kept the source troop after an
        /// upgrade made the battle coordinator see more target troops in the roster than records
        /// of that type and refused the whole battle with BattleAmbiguous.
        /// </remarks>
        [Fact]
        public void ApplyUpgrade_EquipsRecord_SyncsTroopIdToTarget() {
            var behavior = ActiveProfile();
            var cart = new List<RecruitmentCartEntry> {
                new RecruitmentCartEntry(FirstChainProfile.SourceTroopId, 20),
                new RecruitmentCartEntry(FirstChainProfile.SourceTroopId, 20),
            };
            behavior.BeginRecruitment(cart, Counts(3, 0), 1000);
            behavior.CompleteRecruitment(Counts(5, 0), 960);

            ItemStackKey swordKey = ItemStackKey.Create("simple_sabre_sword_t2", "");
            var elements = new Dictionary<ItemStackKey, EquipmentElement> {
                [swordKey] = new EquipmentElement(new ItemObject("simple_sabre_sword_t2"), new ItemModifier()),
            };
            var plan = new SoldierAllocationPlan(1, new List<SlotAssignment>(),
                new List<SlotAssignment> { new SlotAssignment(0, swordKey) },
                new List<ItemStackKey>(), 100);
            behavior.ApplyUpgrade(new List<SoldierAllocationPlan> { plan }, 7, elements);

            Dictionary<string, object?> saved = Save(behavior);
            IndividualStateRecord record = ReadRecord(saved);
            Assert.NotNull(record.Records);
            Assert.Equal(2, record.Records.Count);
            Assert.Equal(FirstChainProfile.TargetTroopId, record.Records[0].TroopId);
            // The untouched record keeps the source troop.
            Assert.Equal(FirstChainProfile.SourceTroopId, record.Records[1].TroopId);
        }

        /// <summary>
        /// Loading an older save with an equipped source-troop record normalizes it to the target.
        /// </summary>
        /// <remarks>
        /// Saves written before the commit synced TroopId keep the source type on equipped records;
        /// the deterministic load normalization keeps the battle reconciliation and the upgrade
        /// pool correct for those saves without a manual repair step.
        /// </remarks>
        [Fact]
        public void Load_EquippedSourceRecord_NormalizesTroopIdToTarget() {
            var record = new IndividualSoldierRecord(7, FirstChainProfile.SourceTroopId,
                IndividualSoldierState.Healthy,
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
            Assert.Equal(FirstChainProfile.TargetTroopId, restored.Records[0].TroopId);
            Assert.Equal("", restored.Fault);
        }

        /// <summary>Loading an unequipped source record never touches its troop type.</summary>
        [Fact]
        public void Load_UnequippedSourceRecord_KeepsSourceTroopId() {
            var record = new IndividualSoldierRecord(7, FirstChainProfile.SourceTroopId,
                IndividualSoldierState.Healthy, new List<PersonalEquipmentSlot>(), 0);
            Dictionary<string, object?> saved = SaveRecords(new List<IndividualSoldierRecord> { record },
                "test_scenario", 8);
            var loaded = new IndividualEquipmentCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(saved, false));
            Dictionary<string, object?> again = Save(loaded);
            IndividualStateRecord restored = ReadRecord(again);
            Assert.NotNull(restored.Records);
            Assert.Single(restored.Records);
            Assert.Equal(FirstChainProfile.SourceTroopId, restored.Records[0].TroopId);
        }

        /// <summary>Activation on a fresh registry takes effect without a save/load round trip.</summary>
        [Fact]
        public void ActivateProfile_FreshRegistry_TakesEffectImmediately() {
            var behavior = new IndividualEquipmentCampaignBehavior();
            Assert.False(behavior.IsProfileActive);
            string result = behavior.ActivateProfile(FirstChainProfile.Id);
            Assert.Contains("activated", result);
            Assert.True(behavior.IsProfileActive);
            Assert.True(behavior.IsReady);
            Assert.Equal(1, behavior.Revision);
        }

        /// <summary>A repeated activation of the same scenario keeps the registry active and stable.</summary>
        [Fact]
        public void ActivateProfile_SameScenarioAgain_StaysActiveWithoutNewRevision() {
            var behavior = new IndividualEquipmentCampaignBehavior();
            behavior.ActivateProfile(FirstChainProfile.Id);
            string result = behavior.ActivateProfile(FirstChainProfile.Id);
            Assert.Contains("already active", result);
            Assert.True(behavior.IsProfileActive);
            Assert.Equal(1, behavior.Revision);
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
            // The load normalization moves an equipped source record to the target troop (plan §12.2
            // compatibility rule); the dedicated Load_EquippedSourceRecord test covers it directly.
            Assert.Equal(FirstChainProfile.TargetTroopId, soldier.TroopId);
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

        /// <summary>Keeps the battle marker but faults the load: a save mid-battle cannot resume.</summary>
        [Fact]
        public void SyncData_BattlePendingMarker_RoundTripsWithFault() {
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
            Assert.Contains("BattlePending", restored.Fault);
        }

        /// <summary>A matching observation adds one empty record per recruit and advances the counters.</summary>
        [Fact]
        public void CompleteRecruitment_MatchingBasket_AddsEmptyRecords() {
            var behavior = ActiveProfile();
            var cart = new List<RecruitmentCartEntry> {
                new RecruitmentCartEntry(FirstChainProfile.SourceTroopId, 20),
                new RecruitmentCartEntry(FirstChainProfile.SourceTroopId, 20),
            };
            behavior.BeginRecruitment(cart, Counts(3, 0), 1000);
            behavior.CompleteRecruitment(Counts(5, 0), 960);
            Dictionary<string, object?> saved = Save(behavior);
            IndividualStateRecord record = ReadRecord(saved);
            Assert.Equal("", record.Fault);
            Assert.NotNull(record.Records);
            Assert.Equal(2, record.Records.Count);
            Assert.Equal(3, record.NextSoldierId);
            Assert.Equal(2, record.Revision);
            foreach (IndividualSoldierRecord soldier in record.Records) {
                Assert.Equal(FirstChainProfile.SourceTroopId, soldier.TroopId);
                Assert.Equal(IndividualSoldierState.Healthy, soldier.State);
                Assert.NotNull(soldier.Slots);
                Assert.Empty(soldier.Slots);
            }
        }

        /// <summary>An untouched world after the call silently resets the observation.</summary>
        [Fact]
        public void CompleteRecruitment_UntouchedWorld_ResetsObservation() {
            var behavior = ActiveProfile();
            behavior.BeginRecruitment(
                new List<RecruitmentCartEntry> { new RecruitmentCartEntry(FirstChainProfile.SourceTroopId, 20) },
                Counts(3, 0), 1000);
            behavior.CompleteRecruitment(Counts(3, 0), 1000);
            Dictionary<string, object?> saved = Save(behavior);
            IndividualStateRecord record = ReadRecord(saved);
            Assert.Equal("", record.Fault);
            Assert.NotNull(record.Records);
            Assert.Empty(record.Records);
            Assert.Equal(1, record.Revision);
        }

        /// <summary>A mismatch blocks further operations without inventing records.</summary>
        [Fact]
        public void CompleteRecruitment_Mismatch_FaultsWithoutRecords() {
            var behavior = ActiveProfile();
            behavior.BeginRecruitment(
                new List<RecruitmentCartEntry> { new RecruitmentCartEntry(FirstChainProfile.SourceTroopId, 20) },
                Counts(3, 0), 1000);
            behavior.CompleteRecruitment(Counts(9, 0), 900);
            Dictionary<string, object?> saved = Save(behavior);
            IndividualStateRecord record = ReadRecord(saved);
            Assert.Contains("RecruitmentMismatch", record.Fault);
            Assert.NotNull(record.Records);
            Assert.Empty(record.Records);
        }

        /// <summary>An interrupted call with a changed world blocks the registry.</summary>
        [Fact]
        public void AbortRecruitment_ChangedWorld_Faults() {
            var behavior = ActiveProfile();
            behavior.BeginRecruitment(
                new List<RecruitmentCartEntry> { new RecruitmentCartEntry(FirstChainProfile.SourceTroopId, 20) },
                Counts(3, 0), 1000);
            behavior.AbortRecruitment(Counts(4, 0), 980);
            Dictionary<string, object?> saved = Save(behavior);
            IndividualStateRecord record = ReadRecord(saved);
            Assert.Contains("RecruitmentInterrupted", record.Fault);
        }

        /// <summary>An interrupted call with an untouched world clears without a fault.</summary>
        [Fact]
        public void AbortRecruitment_UntouchedWorld_ClearsCleanly() {
            var behavior = ActiveProfile();
            behavior.BeginRecruitment(
                new List<RecruitmentCartEntry> { new RecruitmentCartEntry(FirstChainProfile.SourceTroopId, 20) },
                Counts(3, 0), 1000);
            behavior.AbortRecruitment(Counts(3, 0), 1000);
            Dictionary<string, object?> saved = Save(behavior);
            IndividualStateRecord record = ReadRecord(saved);
            Assert.Equal("", record.Fault);
            Assert.Equal(1, record.Revision);
        }

        /// <summary>Builds a behavior with the active profile and one activation revision.</summary>
        private static IndividualEquipmentCampaignBehavior ActiveProfile() {
            var behavior = new IndividualEquipmentCampaignBehavior();
            behavior.ActivateProfile(FirstChainProfile.Id);
            return behavior;
        }

        /// <summary>Builds the per-type count dictionary used by the tests.</summary>
        private static Dictionary<string, RecruitmentRosterCount> Counts(int sourceTotal, int sourceWounded) {
            var counts = new Dictionary<string, RecruitmentRosterCount>(StringComparer.Ordinal);
            counts[FirstChainProfile.SourceTroopId] = new RecruitmentRosterCount(sourceTotal, sourceWounded);
            counts[FirstChainProfile.TargetTroopId] = default;
            return counts;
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

        /// <summary>Writes a possibly null scenario ID to simulate a corrupted save.</summary>
        private static void SetScenarioId(Dictionary<string, object?> values, string? scenarioId) {
            IndividualStateRecord record = ReadRecord(values);
            record.ScenarioId = scenarioId;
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
