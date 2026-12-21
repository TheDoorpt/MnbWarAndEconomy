using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using WarAndEconomy.Economy.FirstChain;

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

        /// <summary>Activates the first-chain profile after the debug gate and scope checks pass.</summary>
        /// <param name="arguments">An empty list; this command accepts no arguments.</param>
        /// <returns>The activation result, the refusal reason, or the command usage.</returns>
        /// <remarks>
        /// Plan §10.2: activation requires an idle campaign map, no legacy commitment, and the
        /// absence of both supported troops in the main party; it never removes existing troops.
        /// </remarks>
        [CommandLineFunctionality.CommandLineArgumentFunction("activate_first_chain", "wae")]
        public static string Activate(List<string> arguments) {
            if (arguments != null && arguments.Count != 0) {
                return "Usage: wae.activate_first_chain";
            }
            string gateError;
            if (!WarAndEconomy.Diagnostics.DebugMutationAccess.EnsureAllowed(out gateError)) {
                return gateError;
            }
            Campaign? campaign = Campaign.Current;
            MobileParty? party = MobileParty.MainParty;
            if (campaign == null || party == null || Mission.Current != null) {
                return "Use this command in an active campaign on the idle map, outside missions and battles.";
            }
            IndividualEquipmentCampaignBehavior? behavior = GetBehavior();
            if (behavior == null) {
                return "No active individual registry behavior.";
            }
            if (behavior.IsRecoveryRequired) {
                return behavior.Describe();
            }
            ModeConflict.Mode mode = ModeConflict.GetCurrent();
            if (mode == ModeConflict.Mode.Conflict) {
                return "Both the legacy prototype and the first-chain registry are present. Load the original test save.";
            }
            if (mode == ModeConflict.Mode.Legacy) {
                return "The legacy two-sword prototype is already active in this campaign. Load the original test save to start the first chain.";
            }
            if (behavior.IsProfileActive) {
                return "The first-chain profile is already active in this campaign.";
            }
            foreach (string troopId in new[] { FirstChainProfile.SourceTroopId, FirstChainProfile.TargetTroopId }) {
                CharacterObject? troop = FindTroop(troopId);
                if (troop == null) {
                    return "Troop not found: " + troopId + ". Activate the profile only in a campaign with the test branch loaded.";
                }
                if (party.MemberRoster.FindIndexOfTroop(troop) >= 0) {
                    return "The main party already contains " + troopId
                        + ". Prepare a fresh starting situation without supported troops before activating (plan §10.2).";
                }
            }
            return behavior.ActivateProfile(FirstChainProfile.Id);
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
