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
        /// <remarks>
        /// One soldier is upgraded per operation (plan §11.1, quota 1). The variant selection
        /// applies immediately without a second summary dialog: Bannerlord 1.5.7 does not render
        /// a second inquiry (InquiryData) opened from the callback of the first (MultiSelectionInquiryData),
        /// so the summary was unreachable visually (2026-12-22 in-game run, confirmed via bridge
        /// get_inquiry seeing yes_no in memory but the screen showing only the first dialog).
        /// The variant label now carries the key facts (slots, min class); the exact price and
        /// item list are shown in the success/refusal message after the commit. Mass upgrade
        /// stays available through the console path (wae.upgrade_apply [count]).
        /// </remarks>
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
            // Quantity is fixed at one; move through the state machine to the summary step
            // so the session invariant (variant chosen, quantity set) holds before committing.
            session.AcceptQuantity(session.WindowNumber, TroopUpgradeUiStep.Quantity, 1);
            if (!session.AcceptConfirm(session.WindowNumber, TroopUpgradeUiStep.Summary)) {
                return;
            }
            Registry.Close();
            // Build the preview and commit immediately; the price and item list are reported
            // in the result message instead of a separate summary dialog.
            if (!TroopUpgradeService.TryPlan(session.Quantity, VariantIndex(session),
                out TroopUpgradePreview? preview, out string error)) {
                InformationManager.DisplayMessage(new InformationMessage("WarAndEconomy: " + error));
                return;
            }
            if (preview == null) {
                InformationManager.DisplayMessage(new InformationMessage("WarAndEconomy: no preview built."));
                return;
            }
            TroopUpgradeCommitResult result = TroopUpgradeService.Commit(preview, out error);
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

        /// <summary>Describes one variant with a short readable label for the selection list.</summary>
        /// <remarks>
        /// The full template ItemId list is too long for the native multi-selection row and
        /// overlaps neighbouring elements (2026-12-22 in-game run); the label now names the
        /// variant number, the slot count, and the minimum item class, which fits one row.
        /// The exact item list stays available in `wae.equipment_variants`; the price and the
        /// per-slot allocation are reported in the commit result message because the summary
        /// dialog was removed (the engine does not render a second inquiry over the first).
        /// </remarks>
        private static string DescribeVariant(VariantRead variant) {
            int minClass = 0;
            foreach (VariantSlot slot in variant.Slots) {
                if (slot.TemplateClass > minClass) {
                    minClass = slot.TemplateClass;
                }
            }
            return "Variant " + (variant.Index + 1) + ": " + variant.Slots.Count
                + " slots, min class " + minClass;
        }

        /// <summary>Counts the healthy tracked soldiers in the stable order the planner uses.</summary>
        /// <remarks>
        /// The count is taken from the live party roster, not the registry records: registry
        /// records can become phantom entries when a soldier leaves the party through desertion,
        /// dismissal, or death outside a battle (the engine removes the roster stack without a
        /// per-record event). The registry remains the source for the equipment of already
        /// upgraded soldiers; the upgradeable source pool is whatever the party physically holds
        /// (2026-12-22 in-game run: the registry showed 22 healthy records while the party held
        /// only a few recruits after starvation desertions).
        /// </remarks>
        private static int CountHealthy(IndividualEquipmentCampaignBehavior behavior) {
            MobileParty? party = MobileParty.MainParty;
            CharacterObject? source = FindTroop(FirstChainProfile.SourceTroopId);
            if (party == null || source == null) {
                return 0;
            }
            int total = party.MemberRoster.FindIndexOfTroop(source) >= 0
                ? party.MemberRoster.GetElementNumber(party.MemberRoster.FindIndexOfTroop(source))
                : 0;
            int wounded = party.MemberRoster.FindIndexOfTroop(source) >= 0
                ? party.MemberRoster.GetElementWoundedNumber(party.MemberRoster.FindIndexOfTroop(source))
                : 0;
            int healthy = total - wounded;
            return healthy > 0 ? healthy : 0;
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
