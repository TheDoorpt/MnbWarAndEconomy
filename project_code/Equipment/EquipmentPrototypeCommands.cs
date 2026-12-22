using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;

namespace WarAndEconomy.Equipment {
    /// <summary>Exposes opt-in preparation and read-only diagnostics through the in-game console.</summary>
    public static class EquipmentPrototypeCommands {
        /// <summary>Lists implemented commands and the separate preparation and combat opt-ins.</summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("help", "wae")]
        public static string Help(List<string> arguments) {
            return "Two-soldier prototype. Combat is OFF until explicitly enabled. Use a disposable test save.\n"
                + "wae.help\nwae.debug on|off (mutations require game cheat mode; resets on load)\n"
                + "wae.equipment_inventory (read-only troop IDs, exact sword/modifier keys, and locks)\n"
                + "wae.setup_equipment <troop_id> <sword_1_id> <modifier_1_id|none> <sword_2_id> <modifier_2_id|none>\n"
                + "wae.check_equipment (read-only registry, references, and snapshot balance)\n"
                + "wae.cleanup_equipment (returns only the reserved pair once; requires debug mode)\n"
                + "wae.equipment_combat on (requires debug and an active reservation; cleanup is blocked afterwards)\n"
                + "wae.equipment_report (writes current diagnostics to a new UTF-8 text file under Documents)\n"
                + "wae.battle_status (read-only first-chain battle coordinator journal: bindings, spawn, casualty)\n"
                + "wae.equipment_settings (read-only MCM availability; loot share is now survivors-based)\n"
                + "wae.equipment_variants [troop_id] (read-only battle variants and slot requirements; default imperial_infantryman)\n"
                + "wae.individual_inventory [troop_id] (read-only first-chain inventory read; default imperial_infantryman)\n"
                + "wae.individual_registry (read-only individual equipment registry and its load phase)\n"
                + "wae.kit_report (read-only exact item and modifier of every equipped slot)\n"
                + "wae.activate_first_chain (requires wae.debug on; activates the recruit->infantryman profile on an idle map)\n"
                + "wae.setup_chain <villageStringId> <townStringId> (requires wae.debug on; enables the profile, the smithy, and the assignment together)\n"
                + "wae.setup_smithy <townStringId> [recipeId] (requires wae.debug on; sets up the test smithy in one town)\n"
                + "wae.setup_supply <villageStringId> <townStringId> [quota] (requires wae.debug on; assigns the iron supply)\n"
                + "wae.disable_supply (requires wae.debug on; stops new supply reservations)\n"
                + "wae.collect [count] (requires wae.debug on; collects smithy outputs into the party)\n"
                + "wae.chain_candidates (read-only iron-producing village candidates)\n"
                + "wae.chain_status (read-only first-chain registry, smithy, and supply report)\n"
                + "wae.upgrade_preview [count] [variantIndex] (read-only first-upgrade preview)\n"
                + "wae.upgrade_apply [count] [variantIndex] (requires wae.debug on; re-plans and commits one upgrade)\n"
                + "Exactly two healthy ordinary foot soldiers and two different base swords must already exist.\n"
                + "Example syntax: wae.setup_equipment troop_id sword_a none sword_b modifier_id\n"
                + "Replace example IDs with actual values from wae.equipment_inventory. No troops or items are created.";
        }

        /// <summary>Explicitly permits or disables mutations for the current session.</summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("debug", "wae")]
        public static string Debug(List<string> arguments) {
            if (arguments.Count != 1 || (arguments[0] != "on" && arguments[0] != "off")) {
                return "Usage: wae.debug on|off";
            }
            string result = WarAndEconomy.Diagnostics.DebugMutationAccess.Set(arguments[0] == "on");
            EquipmentPrototypeCampaignBehavior? behavior = GetBehavior();
            if (behavior != null && arguments[0] == "off") {
                // The legacy gate stays in sync so either command can close both modes at once.
                behavior.SetDebug(false);
            }
            return result;
        }

        /// <summary>Lists the live inventory without enabling debug mode or changing campaign state.</summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("equipment_inventory", "wae")]
        public static string Inventory(List<string> arguments) {
            if (arguments.Count != 0) {
                return "Usage: wae.equipment_inventory";
            }
            EquipmentPrototypeCampaignBehavior? behavior = GetBehavior();
            return behavior != null ? behavior.DescribeInventory() : "No active prototype campaign behavior.";
        }

        /// <summary>Reserves existing inventory instances behind the session debug gate.</summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("setup_equipment", "wae")]
        public static string Setup(List<string> arguments) {
            if (arguments.Count != 5) {
                return "Usage: wae.setup_equipment <troop_id> <sword_1_id> <modifier_1_id|none> <sword_2_id> <modifier_2_id|none>";
            }
            EquipmentPrototypeCampaignBehavior? behavior = GetBehavior();
            if (behavior == null) {
                return "No active prototype campaign behavior.";
            }
            var first = new SwordKey(arguments[1], arguments[2] == "none" ? "" : arguments[2]);
            var second = new SwordKey(arguments[3], arguments[4] == "none" ? "" : arguments[4]);
            return behavior.Prepare(arguments[0], first, second);
        }

        /// <summary>Reports stored assignments without repairing or altering data.</summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("check_equipment", "wae")]
        public static string Check(List<string> arguments) {
            if (arguments.Count != 0) {
                return "Usage: wae.check_equipment";
            }
            EquipmentPrototypeCampaignBehavior? behavior = GetBehavior();
            if (behavior == null) {
                return "No active prototype campaign behavior.";
            }
            EquipmentBattleCampaignBehavior? combat = EquipmentBattleCampaignBehavior.Current();
            return behavior.Describe() + (combat != null ? "\n" + combat.Describe() : "");
        }

        /// <summary>Reports the first-chain battle coordinator journal without changing data.</summary>
        /// <returns>The binding/journal report, or a diagnostic when no coordinator is active.</returns>
        /// <remarks>
        /// This read-only diagnostic exposes the descriptor-to-SoldierId bindings, spawn states,
        /// and casualty outcomes that the first-chain battle integration records during a fight
        /// (plan §8 B01/B06/B07 evidence). It requires no debug mode because it changes nothing.
        /// </remarks>
        [CommandLineFunctionality.CommandLineArgumentFunction("battle_status", "wae")]
        public static string BattleStatus(List<string> arguments) {
            if (arguments != null && arguments.Count != 0) {
                return "Usage: wae.battle_status";
            }
            WarAndEconomy.Equipment.Individual.IndividualBattleCoordinator? coordinator =
                WarAndEconomy.Equipment.Individual.IndividualBattleCoordinator.Current();
            return coordinator != null
                ? coordinator.Describe()
                : "No active first-chain battle coordinator.";
        }

        /// <summary>Explicitly enables the narrow battle prototype without creating troops or items.</summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("equipment_combat", "wae")]
        public static string Combat(List<string> arguments) {
            if (arguments.Count != 1 || arguments[0] != "on") {
                return "Usage: wae.equipment_combat on. Load the original save to end combat testing.";
            }
            EquipmentBattleCampaignBehavior? behavior = EquipmentBattleCampaignBehavior.Current();
            return behavior != null ? behavior.Enable() : "No active combat prototype behavior.";
        }

        /// <summary>Reports the live MCM provider and effective share without enabling combat or debug mode.</summary>
        /// <param name="arguments">An empty list; this diagnostic accepts no arguments.</param>
        /// <returns>The provider status and effective share, or command usage.</returns>
        [CommandLineFunctionality.CommandLineArgumentFunction("equipment_settings", "wae")]
        public static string Settings(List<string> arguments) =>
            arguments.Count == 0 ? EquipmentSettingsAccess.Describe() : "Usage: wae.equipment_settings";

        /// <summary>Exports existing diagnostics without changing campaign state or overwriting prior reports.</summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("equipment_report", "wae")]
        public static string Report(List<string> arguments) {
            if (arguments.Count != 0) {
                return "Usage: wae.equipment_report";
            }
            EquipmentPrototypeCampaignBehavior? behavior = GetBehavior();
            if (behavior == null) {
                return "No active prototype campaign behavior.";
            }
            try {
                string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "Mount and Blade II Bannerlord", "WarAndEconomy", "Reports");
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, "equipment-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")
                    + "-" + Guid.NewGuid().ToString("N") + ".txt");
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                writer.WriteLine(Check(new List<string>()));
                writer.WriteLine(EquipmentSettingsAccess.Describe());
                writer.WriteLine(behavior.DescribeInventory());
                return "Equipment diagnostics written to: " + path;
            }
            catch (Exception exception) {
                return "Could not write equipment report: " + exception.Message;
            }
        }

        /// <summary>Returns only still-reserved items and refuses repeated returns.</summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("cleanup_equipment", "wae")]
        public static string Cleanup(List<string> arguments) {
            if (arguments.Count != 0) {
                return "Usage: wae.cleanup_equipment";
            }
            EquipmentPrototypeCampaignBehavior? behavior = GetBehavior();
            return behavior != null ? behavior.Release() : "No active prototype campaign behavior.";
        }

        /// <summary>Resolves the current campaign's behavior without retaining references across campaigns.</summary>
        private static EquipmentPrototypeCampaignBehavior? GetBehavior() {
            Campaign? campaign = Campaign.Current;
            return campaign != null ? campaign.GetCampaignBehavior<EquipmentPrototypeCampaignBehavior>() : null;
        }
    }
}
