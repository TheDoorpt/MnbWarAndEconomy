using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>Read-only console diagnostics for the first-chain equipment requirements.</summary>
    /// <remarks>This file holds no campaign mutations; future registry commands join it in later portions.</remarks>
    public static class IndividualEquipmentCommands {
        /// <summary>The default upgrade target of the first economic chain.</summary>
        private const string DefaultTargetTroopId = "imperial_infantryman";

        /// <summary>Lists the battle variants and slot requirements of one troop without changing campaign data.</summary>
        /// <param name="arguments">Zero arguments for the default target, or exactly one troop string ID.</param>
        /// <returns>A multi-line read-only report, or the command usage and a not-found diagnostic.</returns>
        [CommandLineFunctionality.CommandLineArgumentFunction("equipment_variants", "wae")]
        public static string Variants(List<string> arguments) {
            if (arguments == null || arguments.Count > 1) {
                return "Usage: wae.equipment_variants [troop_id]";
            }
            string troopId = arguments != null && arguments.Count == 1 ? arguments[0] : DefaultTargetTroopId;
            CharacterObject? target = FindTroop(troopId);
            if (target == null) {
                return "Troop not found: " + troopId;
            }
            return EquipmentVariantReader.Describe(EquipmentVariantReader.ReadFromGame(target));
        }

        /// <summary>Reports the persisted individual registry without changing campaign data.</summary>
        /// <param name="arguments">An empty list; this diagnostic accepts no arguments.</param>
        /// <returns>The registry phase, records, and any blocking fault.</returns>
        [CommandLineFunctionality.CommandLineArgumentFunction("individual_registry", "wae")]
        public static string Registry(List<string> arguments) {
            if (arguments != null && arguments.Count != 0) {
                return "Usage: wae.individual_registry";
            }
            IndividualEquipmentCampaignBehavior? behavior = GetBehavior();
            return behavior != null ? behavior.Describe() : "No active individual registry behavior.";
        }

        /// <summary>Reads the persisted individual registry of the current campaign.</summary>
        private static IndividualEquipmentCampaignBehavior? GetBehavior() {
            Campaign? campaign = Campaign.Current;
            return campaign != null ? campaign.GetCampaignBehavior<IndividualEquipmentCampaignBehavior>() : null;
        }

        /// <summary>Finds one troop by its stable string ID without relying on localized names.</summary>
        /// <param name="troopId">The troop string ID to look up.</param>
        /// <returns>The matching troop, or null when the object list is unavailable or the ID is unknown.</returns>
        private static CharacterObject? FindTroop(string troopId) {
            if (string.IsNullOrWhiteSpace(troopId)) {
                return null;
            }
            MBReadOnlyList<CharacterObject>? all = CharacterObject.All;
            if (all == null) {
                return null;
            }
            foreach (CharacterObject troop in all) {
                if (troop != null && string.Equals(troop.StringId, troopId, StringComparison.Ordinal)) {
                    return troop;
                }
            }
            return null;
        }
    }
}
