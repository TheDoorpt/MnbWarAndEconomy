using System;
using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Workshops;
using TaleWorlds.Core;
using WarAndEconomy.Economy.FirstChain;
using WarAndEconomy.Equipment.Individual;

namespace WarAndEconomy.Equipment {
    /// <summary>Removes the protected test sword from the local workshops of the selected town.</summary>
    /// <remarks>
    /// Plan §16.2: the postfix runs on the selection result before the profitability and the
    /// input spending, for the started campaign, the active profile, and the receiver town only;
    /// the visible smithy and the hidden artisans are filtered by the exact item string ID,
    /// and the income becomes the local price sum of the remaining units.
    /// </remarks>
    [HarmonyPatch(typeof(WorkshopsCampaignBehavior), "GetItemsToProduce")]
    internal static class LocalProductionGuardPatch {
        /// <summary>Filters the protected pairs and replaces the income of the selected town.</summary>
        /// <param name="workshop">The workshop whose selection result arrives.</param>
        /// <param name="income">The workshop income, replaced for the filtered result.</param>
        /// <param name="__result">The production list filtered in place.</param>
        private static void Postfix(Workshop workshop, ref int income, List<EquipmentElement> __result) {
            IndividualEquipmentCampaignBehavior? registry = IndividualBattleCoordinator.Registry();
            if (Campaign.Current == null || registry == null || !registry.IsProfileActive || registry.HasFault) {
                return;
            }
            TownSmithyCampaignBehavior? smithy = TownSmithyCampaignBehavior.Current();
            if (smithy == null || !smithy.IsActive || workshop == null || workshop.Settlement == null
                || !smithy.IsTownSettlement(workshop.Settlement) || __result == null) {
                return;
            }
            if (!WorkshopOutputFilter.HasProtected(__result, FirstChainProfile.TestSwordItemId)) {
                return;
            }
            int before = income;
            int removed;
            try {
                removed = WorkshopOutputFilter.Apply(__result, ref income,
                    FirstChainProfile.TestSwordItemId,
                    element => PriceOf(smithy, workshop, element));
            }
            catch (OverflowException) {
                // Both results stay as the game produced them; the guard never breaks the cycle.
                smithy.NoteWorkshopFilterOverflow(workshop);
                return;
            }
            if (removed > 0) {
                smithy.NoteWorkshopFilter(workshop, removed, before, income);
            }
        }

        /// <summary>Reads the local town price of one remaining element.</summary>
        private static int PriceOf(TownSmithyCampaignBehavior smithy, Workshop workshop, EquipmentElement element) {
            Town? town = TownSmithyCampaignBehavior.FindTownForSettlement(workshop.Settlement);
            if (town == null) {
                return element.Item != null ? element.Item.Value : 0;
            }
            return town.GetItemPrice(element, null, true);
        }
    }
}