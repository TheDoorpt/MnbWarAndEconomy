using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;

namespace WarAndEconomy.Equipment {
    /// <summary>Exposes opt-in preparation and read-only diagnostics through the in-game console.</summary>
    public static class EquipmentPrototypeCommands {
        /// <summary>Lists the implemented commands and their preparation-only scope.</summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("help", "wae")]
        public static string Help(List<string> arguments) {
            return "Preparation-only prototype; combat equipment is NOT changed. Use a disposable test save.\n"
                + "wae.help\nwae.debug on|off (mutations require game cheat mode; resets on load)\n"
                + "wae.equipment_inventory (read-only troop IDs, exact sword/modifier keys, and locks)\n"
                + "wae.setup_equipment <troop_id> <sword_1_id> <modifier_1_id|none> <sword_2_id> <modifier_2_id|none>\n"
                + "wae.check_equipment (read-only registry, references, and snapshot balance)\n"
                + "wae.cleanup_equipment (returns only the reserved pair once; requires debug mode)\n"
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
            EquipmentPrototypeCampaignBehavior? behavior = GetBehavior();
            return behavior != null ? behavior.SetDebug(arguments[0] == "on") : "No active prototype campaign behavior.";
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
            return behavior != null ? behavior.Describe() : "No active prototype campaign behavior.";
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
