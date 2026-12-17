using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using TaleWorlds.CampaignSystem;
using WarAndEconomy.Equipment;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the battle behavior's real datastore contract without native campaign objects.</summary>
    public class EquipmentBattleSaveTests {
        /// <summary>Round-trips the default opt-out state without serializing runtime agents or scene references.</summary>
        [Fact]
        public void SyncData_DefaultState_RoundTrips() {
            Dictionary<string, object?> saved = Save(new EquipmentBattleCampaignBehavior());
            var loaded = new EquipmentBattleCampaignBehavior();
            loaded.SyncData(new MemoryStore(saved, false));
            Assert.Equal(15, saved.Count);
            Assert.Equal(saved, Save(loaded));
            Assert.False(loaded.HasCommitment);
            Assert.DoesNotContain("agent", saved.Keys);
            Assert.DoesNotContain("mission", saved.Keys);
        }

        /// <summary>Leaves old preparation-only saves opted out when the new behavior has no keys.</summary>
        [Fact]
        public void SyncData_NoPriorKeys_LeavesCombatDisabled() {
            var loaded = new EquipmentBattleCampaignBehavior();
            loaded.SyncData(new MemoryStore(new(), false));
            Assert.False(loaded.HasCommitment);
            Assert.Equal(false, Save(loaded)["enabled"]);
        }

        /// <summary>Blocks cleanup and combat rather than accepting a partially missing save record.</summary>
        [Theory]
        [InlineData("schema")]
        [InlineData("enabled")]
        [InlineData("committed")]
        [InlineData("owner")]
        [InlineData("troop")]
        [InlineData("battle")]
        [InlineData("first_state")]
        [InlineData("second_state")]
        [InlineData("first_seed")]
        [InlineData("second_seed")]
        [InlineData("killed_mask")]
        [InlineData("wounded_mask")]
        [InlineData("settled")]
        [InlineData("player_loot_mask")]
        [InlineData("fault")]
        public void SyncData_MissingKey_RequiresRecovery(string key) {
            Dictionary<string, object?> saved = Save(new EquipmentBattleCampaignBehavior());
            saved.Remove(key);
            var loaded = new EquipmentBattleCampaignBehavior();
            loaded.SyncData(new MemoryStore(saved, false));
            Assert.True(loaded.HasCommitment);
            Assert.NotEqual("", Save(loaded)["fault"]);
        }

        /// <summary>Rejects enabled or committed records that have no real owning party references.</summary>
        [Theory]
        [InlineData("enabled")]
        [InlineData("committed")]
        public void SyncData_MissingOwner_RequiresRecovery(string key) {
            Dictionary<string, object?> saved = Save(new EquipmentBattleCampaignBehavior());
            saved[key] = true;
            var loaded = new EquipmentBattleCampaignBehavior();
            loaded.SyncData(new MemoryStore(saved, false));
            Assert.NotEqual("", Save(loaded)["fault"]);
        }

        /// <summary>Does not resume a scene from stale descriptor values after loading.</summary>
        [Fact]
        public void SyncData_UnsettledBattle_RequiresOriginalSave() {
            Dictionary<string, object?> saved = Save(new EquipmentBattleCampaignBehavior());
            saved["settled"] = false;
            var loaded = new EquipmentBattleCampaignBehavior();
            loaded.SyncData(new MemoryStore(saved, false));
            Assert.True(loaded.HasCommitment);
            Assert.Contains("interrupted", Assert.IsType<string>(Save(loaded)["fault"]));
        }

        /// <summary>Rejects unknown schemas and leftover individual state in an uncommitted record.</summary>
        [Theory]
        [InlineData("schema", 2)]
        [InlineData("first_state", 1)]
        [InlineData("first_seed", 10)]
        [InlineData("killed_mask", 1)]
        public void SyncData_UnsupportedOrResidualValues_RequiresRecovery(string key, int value) {
            Dictionary<string, object?> saved = Save(new EquipmentBattleCampaignBehavior());
            saved[key] = value;
            var loaded = new EquipmentBattleCampaignBehavior();
            loaded.SyncData(new MemoryStore(saved, false));
            Assert.NotEqual("", Save(loaded)["fault"]);
        }

        /// <summary>Captures exactly the keys used by the production battle behavior.</summary>
        private static Dictionary<string, object?> Save(EquipmentBattleCampaignBehavior behavior) {
            var values = new Dictionary<string, object?>();
            behavior.SyncData(new MemoryStore(values, true));
            return values;
        }

        /// <summary>Implements only the documented managed IDataStore read/write contract.</summary>
        private sealed class MemoryStore : IDataStore {
            private readonly Dictionary<string, object?> _values;
            public bool IsSaving { get; }
            public bool IsLoading => !IsSaving;

            /// <summary>Uses the supplied dictionary as a saving or loading datastore.</summary>
            internal MemoryStore(Dictionary<string, object?> values, bool saving) {
                _values = values;
                IsSaving = saving;
            }

            /// <summary>Preserves the game's false return for a missing key.</summary>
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
                    throw new InvalidOperationException("Stored type does not match " + key);
                }
                return true;
            }
        }
    }
}
