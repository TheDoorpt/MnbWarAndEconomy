using System;
using System.Collections.Generic;
using System.Text;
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

        /// <summary>Reports the exact item of every equipped slot of every tracked record.</summary>
        /// <param name="arguments">An empty list; this diagnostic accepts no arguments.</param>
        /// <returns>A per-soldier slot report, or the usage and the not-found diagnostic.</returns>
        /// <remarks>
        /// This read-only report is the visual and acceptance evidence for the kit contents
        /// (plan §8 B01): unlike wae.individual_registry it prints the exact item and modifier
        /// per slot, so distinct kits can be told apart in the console and against the battle
        /// journal.
        /// </remarks>
        [CommandLineFunctionality.CommandLineArgumentFunction("kit_report", "wae")]
        public static string KitReport(List<string> arguments) {
            if (arguments != null && arguments.Count != 0) {
                return "Usage: wae.kit_report";
            }
            IndividualEquipmentCampaignBehavior? behavior = GetBehavior();
            if (behavior == null) {
                return "No active individual registry behavior.";
            }
            var text = new StringBuilder();
            foreach (IndividualSoldierRecord record in behavior.Records) {
                if (record.Slots == null || record.Slots.Count == 0) {
                    continue;
                }
                text.AppendLine($"soldier {record.SoldierId}: troop={record.TroopId} state={record.State}");
                foreach (PersonalEquipmentSlot slot in record.Slots) {
                    text.AppendLine($"  slot {slot.SlotIndex}: {slot.ItemId}"
                        + (slot.ModifierId.Length != 0 ? $" mod={slot.ModifierId}" : ""));
                }
            }
            return text.Length != 0 ? text.ToString() : "No equipped records.";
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

        /// <summary>Dumps the first-chain inventory read for the target troop without changing campaign data.</summary>
        /// <param name="arguments">Zero arguments for the default target, or exactly one troop string ID.</param>
        /// <returns>The lock availability and per-stack facts, or the usage and a not-found diagnostic.</returns>
        [CommandLineFunctionality.CommandLineArgumentFunction("individual_inventory", "wae")]
        public static string IndividualInventory(List<string> arguments) {
            if (arguments == null || arguments.Count > 1) {
                return "Usage: wae.individual_inventory [troop_id]";
            }
            string troopId = arguments != null && arguments.Count == 1 ? arguments[0] : DefaultTargetTroopId;
            CharacterObject? target = FindTroop(troopId);
            if (target == null) {
                return "Troop not found: " + troopId;
            }
            return IndividualInventoryReader.Describe(IndividualInventoryReader.Read(target));
        }

        /// <summary>Builds and prints the first-upgrade preview without changing campaign data.</summary>
        /// <param name="arguments">Optional count and variant index; defaults are 1 and 0.</param>
        /// <returns>The preview details or the structured refusal reason.</returns>
        [CommandLineFunctionality.CommandLineArgumentFunction("upgrade_preview", "wae")]
        public static string UpgradePreview(List<string> arguments) {
            if (!TryReadUpgradeArguments(arguments, out int count, out int variantIndex, out string error)) {
                return error;
            }
            if (!TroopUpgradeService.TryPlan(count, variantIndex, out TroopUpgradePreview? preview, out error)) {
                return "Upgrade preview refused: " + error;
            }
            if (preview == null) {
                return "Upgrade preview refused: no result.";
            }
            var text = new StringBuilder($"count={preview.Count}; unitPrice={preview.UnitPrice}; "
                + $"totalPrice={preview.TotalPrice}; variant={preview.Snapshot.VariantSignature}\n");
            foreach (SoldierAllocationPlan plan in preview.Plans) {
                text.Append("soldier ").Append(plan.SoldierId).Append(": keep=").Append(plan.Keep.Count)
                    .Append(" take=").Append(plan.Take.Count).Append(" return=").Append(plan.ReturnItems.Count);
                foreach (SlotAssignment take in plan.Take) {
                    text.Append(" [").Append(take.SlotIndex).Append("=").Append(take.Key.ToLockString()).Append(']');
                }
                text.AppendLine();
            }
            text.AppendLine("Experience: not required for the first upgrade. Money is charged once at commit.");
            return text.ToString();
        }

        /// <summary>Re-plans and commits one first upgrade; the console path requires the debug gate.</summary>
        /// <param name="arguments">Optional count and variant index; defaults are 1 and 0.</param>
        /// <returns>The commit outcome and diagnostic.</returns>
        /// <remarks>
        /// The commit re-reads and re-verifies everything itself (plan §8.2); this console path
        /// exists for controlled testing, while the normal player flow uses the upgrade menu.
        /// </remarks>
        [CommandLineFunctionality.CommandLineArgumentFunction("upgrade_apply", "wae")]
        public static string UpgradeApply(List<string> arguments) {
            if (!TryReadUpgradeArguments(arguments, out int count, out int variantIndex, out string error)) {
                return error;
            }
            string gateError;
            if (!WarAndEconomy.Diagnostics.DebugMutationAccess.EnsureAllowed(out gateError)) {
                return gateError;
            }
            if (!TroopUpgradeService.TryPlan(count, variantIndex, out TroopUpgradePreview? preview, out error)) {
                return "Upgrade refused: " + error;
            }
            if (preview == null) {
                return "Upgrade refused: no result.";
            }
            TroopUpgradeCommitResult result = TroopUpgradeService.Commit(preview, out error);
            return result + ": " + (error.Length > 0 ? error : "upgrade committed.") + "\n"
                + (GetBehavior()?.Describe() ?? "");
        }

        /// <summary>Reads the optional count and variant index of the upgrade commands.</summary>
        private static bool TryReadUpgradeArguments(List<string>? arguments, out int count, out int variantIndex,
            out string error) {
            count = 1;
            variantIndex = 0;
            error = "";
            arguments ??= new List<string>();
            if (arguments.Count > 2) {
                error = "Usage: wae.upgrade_preview|wae.upgrade_apply [count] [variantIndex]";
                return false;
            }
            if (arguments.Count >= 1 && !int.TryParse(arguments[0], out count)) {
                error = "Invalid count: " + arguments[0];
                return false;
            }
            if (arguments.Count == 2 && !int.TryParse(arguments[1], out variantIndex)) {
                error = "Invalid variant index: " + arguments[1];
                return false;
            }
            return true;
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
