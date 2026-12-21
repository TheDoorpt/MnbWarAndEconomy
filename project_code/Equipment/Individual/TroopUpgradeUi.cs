using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>Drives the minimal upgrade UI session through native game inquiries.</summary>
    /// <remarks>
    /// Plan §11.1: one target, then the variant list with the available maximum, then the
    /// quantity, then a summary with explicit confirm and cancel. Every native callback is
    /// routed through the session's window-and-step check, so a stale dialog can never apply
    /// an operation; closing the flow invalidates the session. The flow only reads and then
    /// delegates the commit to <see cref="TroopUpgradeService"/>.
    /// </remarks>
    internal static class TroopUpgradeUi {
        private static readonly TroopUpgradeUiSessionRegistry Registry = new();

        /// <summary>Opens the upgrade flow from the town menu or the console.</summary>
        /// <returns>The user-facing result message.</returns>
        internal static string Open() {
            IndividualEquipmentCampaignBehavior? behavior = GetBehavior();
            if (behavior == null || !behavior.IsProfileActive || behavior.IsRecoveryRequired) {
                return "The first-chain profile is not active or requires recovery.";
            }
            MobileParty? party = MobileParty.MainParty;
            if (party == null) {
                return "No active main party.";
            }
            CharacterObject? source = FindTroop(FirstChainProfile.SourceTroopId);
            CharacterObject? target = FindTroop(FirstChainProfile.TargetTroopId);
            if (source == null || target == null) {
                return "The test branch troops are not loaded.";
            }
            int healthyCount = CountHealthy(behavior);
            if (healthyCount == 0) {
                return "No healthy tracked soldiers to upgrade.";
            }
            EquipmentVariantRead variants = EquipmentVariantReader.ReadFromGame(target);
            if (variants.Rejections.Count > 0) {
                return "Variant read rejected: " + string.Join("; ", variants.Rejections);
            }
            List<VariantRead> available = variants.Variants.Where(variant => variant.IsAvailable).ToList();
            if (available.Count == 0) {
                return "No battle variant of " + FirstChainProfile.TargetTroopId + " passed the checks.";
            }
            TroopUpgradeUiSession session = Registry.Open(party.Party.Id.ToString(), FirstChainProfile.Id);
            // The single supported target is accepted automatically; the session starts at the variant list.
            session.AcceptTarget(session.WindowNumber, TroopUpgradeUiStep.Target, healthyCount);
            ShowVariantStep(session, available, healthyCount);
            return "Upgrade flow opened; choose a variant in the dialog.";
        }

        /// <summary>Shows the variant selection inquiry and routes its callback through the session.</summary>
        private static void ShowVariantStep(TroopUpgradeUiSession session, List<VariantRead> available, int maxQuantity) {
            var elements = new List<InquiryElement>();
            for (int index = 0; index < available.Count; index++) {
                VariantRead variant = available[index];
                elements.Add(new InquiryElement(index, DescribeVariant(variant), null));
            }
            var data = new MultiSelectionInquiryData("Squad equipment",
                "Source: " + FirstChainProfile.SourceTroopId + " -> target: " + FirstChainProfile.TargetTroopId
                + "\nHealthy tracked soldiers: " + maxQuantity
                + "\nChoose the battle variant to equip (one per operation):",
                elements, true, 1, 1, "Confirm", "Cancel",
                selected => OnVariantSelected(session, selected), selected => OnFlowClosed(session), "", true);
            MBInformationManager.ShowMultiSelectionInquiry(data, true, true);
        }

        /// <summary>Handles the variant selection; a stale window or step is ignored.</summary>
        private static void OnVariantSelected(TroopUpgradeUiSession session, List<InquiryElement> selected) {
            if (selected == null || selected.Count != 1) {
                OnFlowClosed(session);
                return;
            }
            if (!(selected[0].Identifier is int index)) {
                OnFlowClosed(session);
                return;
            }
            if (!session.AcceptVariant(session.WindowNumber, TroopUpgradeUiStep.Variant,
                "variant#" + index, session.MaxQuantity)) {
                return;
            }
            ShowQuantityStep(session);
        }

        /// <summary>Shows the quantity inquiry from 1 to the displayed maximum.</summary>
        private static void ShowQuantityStep(TroopUpgradeUiSession session) {
            var elements = new List<InquiryElement>();
            for (int quantity = 1; quantity <= session.MaxQuantity; quantity++) {
                elements.Add(new InquiryElement(quantity, quantity.ToString(), null));
            }
            var data = new MultiSelectionInquiryData("Squad equipment",
                "How many tracked soldiers to upgrade in one operation?",
                elements, true, 1, 1, "Confirm", "Back",
                selected => OnQuantitySelected(session, selected), selected => OnBackRequested(session), "", true);
            MBInformationManager.ShowMultiSelectionInquiry(data, true, true);
        }

        /// <summary>Handles the quantity choice; going back resets the selection through the session.</summary>
        private static void OnQuantitySelected(TroopUpgradeUiSession session, List<InquiryElement> selected) {
            if (selected == null || selected.Count != 1) {
                OnFlowClosed(session);
                return;
            }
            if (!(selected[0].Identifier is int quantity)) {
                OnFlowClosed(session);
                return;
            }
            if (!session.AcceptQuantity(session.WindowNumber, TroopUpgradeUiStep.Quantity, quantity)) {
                return;
            }
            ShowSummaryStep(session);
        }

        /// <summary>Handles the back button on the quantity step; the session resets the selection.</summary>
        private static void OnBackRequested(TroopUpgradeUiSession session) {
            if (!session.AcceptQuantityBack(session.WindowNumber, TroopUpgradeUiStep.Quantity)) {
                OnFlowClosed(session);
                return;
            }
            IndividualEquipmentCampaignBehavior? behavior = GetBehavior();
            CharacterObject? target = behavior != null ? FindTroop(FirstChainProfile.TargetTroopId) : null;
            if (target == null) {
                OnFlowClosed(session);
                return;
            }
            EquipmentVariantRead variants = EquipmentVariantReader.ReadFromGame(target);
            List<VariantRead> available = variants.Variants.Where(variant => variant.IsAvailable).ToList();
            if (available.Count == 0) {
                OnFlowClosed(session);
                return;
            }
            ShowVariantStep(session, available, session.MaxQuantity);
        }

        /// <summary>Shows the final summary with the explicit confirm and cancel buttons.</summary>
        private static void ShowSummaryStep(TroopUpgradeUiSession session) {
            if (!TroopUpgradeService.TryPlan(session.Quantity, VariantIndex(session),
                out TroopUpgradePreview? preview, out string error)) {
                Registry.Close();
                InformationManager.DisplayMessage(new InformationMessage("WarAndEconomy: " + error));
                return;
            }
            if (preview == null) {
                Registry.Close();
                InformationManager.DisplayMessage(new InformationMessage("WarAndEconomy: no preview built."));
                return;
            }
            var data = new InquiryData("Squad equipment", DescribePreview(preview), true, true,
                "Confirm upgrade", "Cancel",
                () => OnConfirmed(session, preview), () => OnFlowClosed(session), "");
            InformationManager.ShowInquiry(data, true, true);
        }

        /// <summary>Commits the confirmed preview; the action only carries the confirm click.</summary>
        private static void OnConfirmed(TroopUpgradeUiSession session, TroopUpgradePreview preview) {
            if (!session.AcceptConfirm(session.WindowNumber, TroopUpgradeUiStep.Summary)) {
                return;
            }
            Registry.Close();
            TroopUpgradeCommitResult result = TroopUpgradeService.Commit(preview, out string error);
            InformationManager.DisplayMessage(new InformationMessage(
                "WarAndEconomy: " + result + (error.Length > 0 ? ": " + error : " — upgrade committed.")));
        }

        /// <summary>Closes the flow and invalidates the session for stale callbacks.</summary>
        private static void OnFlowClosed(TroopUpgradeUiSession session) {
            Registry.Close();
        }

        /// <summary>Reads the variant index encoded in the session selection.</summary>
        private static int VariantIndex(TroopUpgradeUiSession session) {
            string? signature = session.SelectedVariantSignature;
            if (signature != null && signature.StartsWith("variant#", StringComparison.Ordinal)
                && int.TryParse(signature.Substring("variant#".Length), out int index)) {
                return index;
            }
            return 0;
        }

        /// <summary>Describes one variant with its template slots for the selection list.</summary>
        private static string DescribeVariant(VariantRead variant) {
            var text = new StringBuilder("Variant " + (variant.Index + 1) + ": ");
            for (int slotIndex = 0; slotIndex < variant.Slots.Count; slotIndex++) {
                if (slotIndex > 0) {
                    text.Append(", ");
                }
                VariantSlot slot = variant.Slots[slotIndex];
                text.Append(slot.TemplateItemId);
            }
            return text.ToString();
        }

        /// <summary>Describes the full preview for the confirmation summary.</summary>
        private static string DescribePreview(TroopUpgradePreview preview) {
            var text = new StringBuilder();
            text.AppendLine("Target: " + preview.TargetTroopId + " x" + preview.Count);
            text.AppendLine("Price per soldier: " + preview.UnitPrice + "; total: " + preview.TotalPrice);
            text.AppendLine("Experience: not required for the first upgrade.");
            foreach (SoldierAllocationPlan plan in preview.Plans) {
                text.Append("Soldier ").Append(plan.SoldierId).Append(": keep=").Append(plan.Keep.Count)
                    .Append(", take=").Append(plan.Take.Count).Append(", return=").Append(plan.ReturnItems.Count);
                foreach (SlotAssignment take in plan.Take) {
                    text.Append(" [slot ").Append(take.SlotIndex).Append(" = ").Append(take.Key.ToLockString()).Append(']');
                }
                text.AppendLine();
            }
            text.Append("Confirm to take the items, swap the roster, and pay once.");
            return text.ToString();
        }

        /// <summary>Counts the healthy tracked soldiers in the stable order the planner uses.</summary>
        private static int CountHealthy(IndividualEquipmentCampaignBehavior behavior) {
            int count = 0;
            foreach (IndividualSoldierRecord record in behavior.Records) {
                if (record.State == IndividualSoldierState.Healthy
                    && string.Equals(record.TroopId, FirstChainProfile.SourceTroopId, StringComparison.Ordinal)) {
                    count++;
                }
            }
            return count;
        }

        /// <summary>Resolves the current campaign's registry behavior.</summary>
        private static IndividualEquipmentCampaignBehavior? GetBehavior() {
            Campaign? campaign = Campaign.Current;
            return campaign != null ? campaign.GetCampaignBehavior<IndividualEquipmentCampaignBehavior>() : null;
        }

        /// <summary>Finds one troop by its stable string ID.</summary>
        private static CharacterObject? FindTroop(string troopId) {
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

    /// <summary>Registers the town menu entries that open the first-chain flows.</summary>
    /// <remarks>
    /// Plan §11.1: one option each in the town menu, registered once per session. The condition
    /// only reads availability; the consequence re-checks it through the service itself.
    /// </remarks>
    internal static class TroopUpgradeMenu {
        /// <summary>Registers the upgrade option on the town menu.</summary>
        /// <param name="starter">The campaign game starter of the launched session.</param>
        internal static void Register(CampaignGameStarter starter) {
            if (starter == null) {
                throw new ArgumentNullException(nameof(starter));
            }
            starter.AddGameMenuOption("town", "wae_upgrade", "Squad equipment",
                OnCondition, OnConsequence, false, -1, false, null);
        }

        /// <summary>Read-only availability check for the menu option.</summary>
        private static bool OnCondition(MenuCallbackArgs args) {
            IndividualEquipmentCampaignBehavior? behavior = GetBehavior();
            return behavior != null && behavior.IsProfileActive && !behavior.IsRecoveryRequired
                && MobileParty.MainParty != null;
        }

        /// <summary>Opens the upgrade flow; the service re-checks everything before committing.</summary>
        private static void OnConsequence(MenuCallbackArgs args) {
            string result = TroopUpgradeUi.Open();
            if (result.StartsWith("Upgrade flow opened", StringComparison.Ordinal)) {
                return;
            }
            InformationManager.DisplayMessage(new InformationMessage("WarAndEconomy: " + result));
        }

        /// <summary>Resolves the current campaign's registry behavior.</summary>
        private static IndividualEquipmentCampaignBehavior? GetBehavior() {
            Campaign? campaign = Campaign.Current;
            return campaign != null ? campaign.GetCampaignBehavior<IndividualEquipmentCampaignBehavior>() : null;
        }
    }
}
