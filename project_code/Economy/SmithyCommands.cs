using System;
using System.Collections.Generic;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using WarAndEconomy.Diagnostics;
using WarAndEconomy.Economy.FirstChain;
using WarAndEconomy.Equipment.Individual;
using WarAndEconomy.Items;

namespace WarAndEconomy.Economy {
    /// <summary>Console diagnostics and setup for the first economic chain services.</summary>
    /// <remarks>
    /// Plan §17: every command reports its inputs and outcomes; mutations require the shared
    /// debug gate and re-validate through the service itself.
    /// </remarks>
    internal static class SmithyCommands {
        /// <summary>Validates and applies the smithy setup for one town.</summary>
        /// <param name="arguments">Optional town string ID and recipe ID; both are required for a first setup.</param>
        /// <returns>The validation and setup outcome plus the smithy state report.</returns>
        [CommandLineFunctionality.CommandLineArgumentFunction("setup_smithy", "wae")]
        public static string SetupSmithy(List<string> arguments) {
            arguments ??= new List<string>();
            if (arguments.Count == 0 || arguments.Count > 2) {
                return "Usage: wae.setup_smithy <townStringId> [recipeId]";
            }
            string gateError;
            if (!DebugMutationAccess.EnsureAllowed(out gateError)) {
                return gateError;
            }
            TownSmithyCampaignBehavior? behavior = TownSmithyCampaignBehavior.Current();
            if (behavior == null) {
                return "No active campaign.";
            }
            string refusal = behavior.ValidateSetup(arguments[0], arguments.Count > 1 ? arguments[1] : "");
            if (refusal.Length > 0) {
                return "Smithy setup refused: " + refusal;
            }
            string failure = behavior.ApplySetup(arguments[0], arguments.Count > 1 ? arguments[1] : "");
            if (failure.Length > 0) {
                return "Smithy setup failed: " + failure;
            }
            return "Smithy setup applied.\n" + behavior.Describe();
        }

        /// <summary>Reports the whole first-chain state without changing data.</summary>
        /// <param name="arguments">Unused.</param>
        /// <returns>The registry report and the smithy report.</returns>
        [CommandLineFunctionality.CommandLineArgumentFunction("chain_status", "wae")]
        public static string ChainStatus(List<string>? arguments) {
            var text = new StringBuilder("== First chain status ==\n");
            IndividualEquipmentCampaignBehavior? registry = GetRegistry();
            if (registry != null) {
                text.Append(registry.Describe());
            }
            else {
                text.AppendLine("Registry: no active campaign.");
            }
            TownSmithyCampaignBehavior? smithy = TownSmithyCampaignBehavior.Current();
            if (smithy != null) {
                text.AppendLine(smithy.Describe());
            }
            else {
                text.AppendLine("Smithy: no active campaign.");
            }
            VillagerSupplyCampaignBehavior? supply = VillagerSupplyCampaignBehavior.Current();
            if (supply != null) {
                text.AppendLine(supply.Describe());
            }
            else {
                text.AppendLine("Supply: no active campaign.");
            }
            return text.ToString();
        }

        /// <summary>Validates and applies the supply assignment for one village and town.</summary>
        /// <param name="arguments">Village string ID, town string ID, and optional quota (default 1).</param>
        /// <returns>The validation and setup outcome plus the supply report.</returns>
        [CommandLineFunctionality.CommandLineArgumentFunction("setup_supply", "wae")]
        public static string SetupSupply(List<string> arguments) {
            arguments ??= new List<string>();
            if (arguments.Count < 2 || arguments.Count > 3) {
                return "Usage: wae.setup_supply <villageStringId> <townStringId> [quota]";
            }
            int quota = 1;
            if (arguments.Count == 3 && !int.TryParse(arguments[2], out quota)) {
                return "Invalid quota: " + arguments[2];
            }
            string gateError;
            if (!DebugMutationAccess.EnsureAllowed(out gateError)) {
                return gateError;
            }
            VillagerSupplyCampaignBehavior? behavior = VillagerSupplyCampaignBehavior.Current();
            if (behavior == null) {
                return "No active campaign.";
            }
            string refusal = behavior.ValidateSetup(arguments[0], arguments[1], quota);
            if (refusal.Length > 0) {
                return "Supply setup refused: " + refusal;
            }
            string failure = behavior.ApplySetup(arguments[0], arguments[1], quota);
            if (failure.Length > 0) {
                return "Supply setup failed: " + failure;
            }
            return "Supply assignment applied; it waits for the next native villager loading.\n" + behavior.Describe();
        }

        /// <summary>Collects smithy outputs into the main party through the shared transfer.</summary>
        /// <param name="arguments">Optional positive count; the default is the whole available pair.</param>
        /// <returns>The transfer outcome plus the smithy report.</returns>
        [CommandLineFunctionality.CommandLineArgumentFunction("collect", "wae")]
        public static string CollectOutput(List<string>? arguments) {
            arguments ??= new List<string>();
            string gateError;
            if (!DebugMutationAccess.EnsureAllowed(out gateError)) {
                return gateError;
            }
            TownSmithyCampaignBehavior? smithy = TownSmithyCampaignBehavior.Current();
            if (smithy == null) {
                return "No active campaign.";
            }
            int count = smithy.ReadOutputStock(WarAndEconomy.Equipment.Individual.FirstChainProfile.TestSwordItemId);
            if (arguments.Count >= 1 && (!int.TryParse(arguments[0], out count) || count <= 0)) {
                return "Invalid count: " + arguments[0];
            }
            long requestId = smithy.NextCollectRequestId();
            ItemTransferResult result = smithy.CollectOutput(WarAndEconomy.Economy.FirstChain.SmithyCollectFlow.OutputKey,
                count, requestId, out string error);
            return "Collect " + result + ": " + (error.Length > 0 ? error : count + " moved.") + "\n"
                + smithy.Describe();
        }

        /// <summary>Validates and enables the whole first-chain scenario in one debug command.</summary>
        /// <param name="arguments">The source village string ID and the receiver town string ID.</param>
        /// <returns>The profile, smithy, and supply setup outcomes plus the chain status.</returns>
        /// <remarks>
        /// Plan §13.1 step 3 and §17.2: the command checks every prerequisite first, enables the
        /// profile when inactive, and publishes the smithy and the single assignment; a repeated
        /// run with the same IDs returns the status without further changes.
        /// </remarks>
        [CommandLineFunctionality.CommandLineArgumentFunction("setup_chain", "wae")]
        public static string SetupChain(List<string>? arguments) {
            arguments ??= new List<string>();
            if (arguments.Count != 2) {
                return "Usage: wae.setup_chain <villageStringId> <townStringId>";
            }
            string gateError;
            if (!DebugMutationAccess.EnsureAllowed(out gateError)) {
                return gateError;
            }
            string villageId = arguments[0];
            string townId = arguments[1];
            var report = new StringBuilder("== wae.setup_chain ==\n");
            Campaign? campaign = Campaign.Current;
            IndividualEquipmentCampaignBehavior? registry = campaign?
                .GetCampaignBehavior<IndividualEquipmentCampaignBehavior>();
            if (registry == null) {
                return "No active campaign.";
            }
            if (!registry.IsProfileActive) {
                report.AppendLine("Profile activation: " + IndividualEquipmentCommands.Activate(new List<string>()));
                if (!registry.IsProfileActive) {
                    return report.ToString();
                }
            }
            else {
                report.AppendLine("Profile: already active.");
            }
            TownSmithyCampaignBehavior? smithy = TownSmithyCampaignBehavior.Current();
            if (smithy == null) {
                report.AppendLine("Smithy: no active campaign.");
                return report.ToString();
            }
            string smithyRefusal = smithy.ValidateSetup(townId, "");
            if (smithyRefusal.Length > 0) {
                report.AppendLine("Smithy setup refused: " + smithyRefusal);
                return report.ToString();
            }
            string smithyFailure = smithy.ApplySetup(townId, "");
            report.AppendLine(smithyFailure.Length > 0
                ? "Smithy setup failed: " + smithyFailure : "Smithy: ready in '" + townId + "'.");
            if (smithyFailure.Length > 0) {
                return report.ToString();
            }
            VillagerSupplyCampaignBehavior? supply = VillagerSupplyCampaignBehavior.Current();
            if (supply == null) {
                report.AppendLine("Supply: no active campaign.");
                return report.ToString();
            }
            string supplyRefusal = supply.ValidateSetup(villageId, townId, 1);
            if (supplyRefusal.Length > 0) {
                report.AppendLine("Supply setup refused: " + supplyRefusal);
                return report.ToString();
            }
            string supplyFailure = supply.ApplySetup(villageId, townId, 1);
            report.AppendLine(supplyFailure.Length > 0
                ? "Supply setup failed: " + supplyFailure : "Supply: assigned for '" + villageId + "' -> '" + townId + "'.");
            report.Append(ChainStatus(null));
            return report.ToString();
        }

        /// <summary>Lists the iron-producing villages with their trade state.</summary>
        /// <param name="arguments">Unused.</param>
        /// <returns>The read-only candidate report.</returns>
        [CommandLineFunctionality.CommandLineArgumentFunction("chain_candidates", "wae")]
        public static string ChainCandidates(List<string>? arguments) {
            VillagerSupplyCampaignBehavior? behavior = VillagerSupplyCampaignBehavior.Current();
            return behavior?.DescribeCandidates() ?? "No active campaign.";
        }

        /// <summary>Disables new supply reservations following the availability policy.</summary>
        /// <param name="arguments">Unused.</param>
        /// <returns>What the disabling did to the current state.</returns>
        [CommandLineFunctionality.CommandLineArgumentFunction("disable_supply", "wae")]
        public static string DisableSupply(List<string>? arguments) {
            string gateError;
            if (!DebugMutationAccess.EnsureAllowed(out gateError)) {
                return gateError;
            }
            VillagerSupplyCampaignBehavior? behavior = VillagerSupplyCampaignBehavior.Current();
            return behavior?.Disable() ?? "No active campaign.";
        }

        /// <summary>Resolves the current campaign registry behavior.</summary>
        private static IndividualEquipmentCampaignBehavior? GetRegistry() {
            Campaign? campaign = Campaign.Current;
            return campaign != null ? campaign.GetCampaignBehavior<IndividualEquipmentCampaignBehavior>() : null;
        }
    }
}