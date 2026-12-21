using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using WarAndEconomy.Economy.FirstChain;

namespace WarAndEconomy.Equipment {
    /// <summary>Snaps the exact pair counts before the native transfer moves anything.</summary>
    /// <remarks>
    /// Plan §14.2: the wrapper observes the single native transfer call; an exclusion happens
    /// before the call, so both sides stay untouched and the context is local to one call.
    /// </remarks>
    [HarmonyPatch(typeof(VillagerCampaignBehavior), "MoveItemsToVillagerParty")]
    internal static class VillagerSupplyLoadingPatch {
        /// <summary>Snaps the pair counts before the native transfer.</summary>
        /// <param name="village">The village argument of the native call.</param>
        /// <param name="villagerParty">The carrier argument of the native call.</param>
        /// <param name="__state">The local loading context, or null when ignored.</param>
        private static void Prefix(Village village, MobileParty villagerParty, out SupplyLoadingContext? __state) {
            VillagerSupplyCampaignBehavior? behavior = VillagerSupplyCampaignBehavior.Current();
            __state = behavior != null ? behavior.BeginLoading(village, villagerParty) : null;
        }

        /// <summary>Reserves from the real before/after result of the native transfer.</summary>
        /// <param name="village">The village argument after the call.</param>
        /// <param name="villagerParty">The carrier argument after the call.</param>
        /// <param name="__state">The context from the prefix.</param>
        private static void Postfix(Village village, MobileParty villagerParty, SupplyLoadingContext? __state) {
            VillagerSupplyCampaignBehavior? behavior = VillagerSupplyCampaignBehavior.Current();
            behavior?.EndLoading(__state, village, villagerParty);
        }
    }

    /// <summary>Transfers the reserve to the smithy stock before the native sale runs.</summary>
    /// <remarks>
    /// Plan §14.4: the boundary is the single native sale caller; the native code never sees the
    /// transferred unit again, and a failed transfer never reopens a closed trip.
    /// </remarks>
    [HarmonyPatch(typeof(SellGoodsForTradeAction), nameof(SellGoodsForTradeAction.ApplyByVillagerTrade))]
    internal static class VillagerSupplySalePatch {
        /// <summary>Blocks only the sale of an unprovable arrival; everything else runs natively.</summary>
        /// <param name="settlement">The settlement being entered.</param>
        /// <param name="villagerParty">The villager party selling its cargo.</param>
        /// <returns>False only when this party's sale must be skipped with a recorded reason.</returns>
        private static bool Prefix(Settlement settlement, MobileParty villagerParty) {
            VillagerSupplyCampaignBehavior? behavior = VillagerSupplyCampaignBehavior.Current();
            return behavior == null || behavior.BeforeVillagerSale(settlement, villagerParty);
        }
    }

    /// <summary>Blocks the dialog purchase of the reserved carrier cargo while the trip is active.</summary>
    [HarmonyPatch(typeof(VillagerCampaignBehavior), "conversation_player_decided_to_buy_on_consequence")]
    internal static class VillagerSupplyBuyGuardPatch {
        /// <summary>Refuses the purchase consequence for our carrier with an active reservation.</summary>
        /// <returns>False only for the reserved carrier; other conversations stay vanilla.</returns>
        private static bool Prefix() {
            VillagerSupplyCampaignBehavior? behavior = VillagerSupplyCampaignBehavior.Current();
            if (behavior == null || !behavior.BlocksDialogPurchase()) {
                return true;
            }
            InformationManager.DisplayMessage(new InformationMessage(
                "WarAndEconomy: this villager carries a reserved supply shipment; the purchase is blocked "
                + "until the trip reaches its receiver."));
            return false;
        }
    }

    /// <summary>Observes the dialog robbery around its consequence to resolve the reserve.</summary>
    [HarmonyPatch(typeof(VillagerCampaignBehavior), "conversation_village_farmer_looted_leave_on_consequence")]
    internal static class VillagerSupplyRobberyPatch {
        /// <summary>Snaps the pair count before the robbery consequence takes cargo.</summary>
        /// <param name="__state">The count before the consequence, or -1 to ignore.</param>
        private static void Prefix(out int __state) {
            VillagerSupplyCampaignBehavior? behavior = VillagerSupplyCampaignBehavior.Current();
            __state = behavior != null ? behavior.SnapshotConversationCarrier() : -1;
        }

        /// <summary>Compares the counts after the consequence and resolves the loss outcome.</summary>
        /// <param name="__state">The snapshot from the prefix.</param>
        private static void Postfix(int __state) {
            VillagerSupplyCampaignBehavior.Current()?.ResolveConversationLoot(__state);
        }
    }
}