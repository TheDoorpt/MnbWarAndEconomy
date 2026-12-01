using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using TaleWorlds.CampaignSystem;
using WarAndEconomy.Equipment;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Tests the actual SyncData contract without a game world or the native save serializer.</summary>
    public class EquipmentPrototypeSaveTests {
        /// <summary>Round-trips an empty registry through all declared save keys.</summary>
        [Fact]
        public void SyncData_EmptyRegistry_RoundTripsWithoutDebugFlag() {
            var saved = Save(new EquipmentPrototypeCampaignBehavior());
            var loaded = new EquipmentPrototypeCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(saved, false));
            Dictionary<string, object?> roundTrip = Save(loaded);
            Assert.Equal(13, roundTrip.Count);
            Assert.Equal(saved, roundTrip);
            Assert.DoesNotContain("debug", roundTrip.Keys);
            Assert.Equal(0, roundTrip["phase"]);
        }

        /// <summary>Treats a completely absent behavior record as a new opt-in registry.</summary>
        [Fact]
        public void SyncData_NoPriorBehaviorKeys_LeavesRegistryEmpty() {
            var loaded = new EquipmentPrototypeCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(new Dictionary<string, object?>(), false));
            Assert.Equal(0, Save(loaded)["phase"]);
        }

        /// <summary>Never repairs a partially missing registry by silently resetting it to empty.</summary>
        [Theory]
        [InlineData("schema")]
        [InlineData("phase")]
        [InlineData("owner")]
        [InlineData("troop")]
        [InlineData("soldier_1_sword")]
        [InlineData("soldier_2_sword")]
        [InlineData("first_item_id")]
        [InlineData("first_modifier_id")]
        [InlineData("second_item_id")]
        [InlineData("second_modifier_id")]
        [InlineData("first_inventory_baseline")]
        [InlineData("second_inventory_baseline")]
        [InlineData("fault")]
        public void SyncData_MissingKey_RequiresRecovery(string key) {
            var saved = Save(new EquipmentPrototypeCampaignBehavior());
            saved.Remove(key);
            var loaded = new EquipmentPrototypeCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(saved, false));
            Assert.Equal(3, Save(loaded)["phase"]);
        }

        /// <summary>Rejects unknown schemas, interrupted transfers, and invalid phase values.</summary>
        [Theory]
        [InlineData("schema", 2)]
        [InlineData("schema", 0)]
        [InlineData("phase", -1)]
        [InlineData("phase", 3)]
        [InlineData("phase", 4)]
        [InlineData("phase", 1)]
        public void SyncData_UnsupportedOrIncompleteState_RequiresRecovery(string key, int value) {
            var saved = Save(new EquipmentPrototypeCampaignBehavior());
            saved[key] = value;
            var loaded = new EquipmentPrototypeCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(saved, false));
            Assert.Equal(3, Save(loaded)["phase"]);
        }

        /// <summary>Does not treat leftover reservation identity in an empty phase as a fresh scenario.</summary>
        [Fact]
        public void SyncData_EmptyPhaseWithResidualAssignment_RequiresRecovery() {
            var saved = Save(new EquipmentPrototypeCampaignBehavior());
            saved["first_item_id"] = "missing_sword";
            var loaded = new EquipmentPrototypeCampaignBehavior();
            loaded.SyncData(new MemoryDataStore(saved, false));
            Assert.Equal(3, Save(loaded)["phase"]);
        }

        /// <summary>Captures the actual behavior save contract without serializing native engine objects.</summary>
        private static Dictionary<string, object?> Save(EquipmentPrototypeCampaignBehavior behavior) {
            var values = new Dictionary<string, object?>();
            behavior.SyncData(new MemoryDataStore(values, true));
            return values;
        }

        /// <summary>Implements only the public datastore contract using ordinary managed objects.</summary>
        private sealed class MemoryDataStore : IDataStore {
            private readonly Dictionary<string, object?> _values;

            /// <summary>Creates a saving or loading datastore over the supplied values.</summary>
            internal MemoryDataStore(Dictionary<string, object?> values, bool saving) {
                _values = values;
                IsSaving = saving;
            }

            public bool IsSaving { get; }
            public bool IsLoading => !IsSaving;

            /// <summary>Reads and writes fields with the same missing-key behavior as the game's datastore.</summary>
            public bool SyncData<T>(string key, [MaybeNull] ref T data) {
                if (IsSaving) {
                    _values.Add(key, data);
                    return true;
                }
                if (!_values.TryGetValue(key, out object? value)) {
                    return false;
                }
                if (value is T typed) {
                    data = typed;
                }
                else if (value == null && default(T) == null) {
                    data = default;
                }
                else {
                    throw new System.InvalidOperationException("Stored field type does not match " + key);
                }
                return true;
            }
        }
    }
}
