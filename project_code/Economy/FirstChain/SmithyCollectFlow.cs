using System;
using System.Collections.Generic;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using WarAndEconomy.Equipment.Individual;
using WarAndEconomy.Items;

namespace WarAndEconomy.Economy.FirstChain {
    /// <summary>Pure pre-write validation of one smithy output collection.</summary>
    /// <remarks>
    /// Plan §15.6: every refusal happens before the first change; the smithy never dispenses
    /// to a soldier record and the upgrade button never reads the output stock as an inventory.
    /// </remarks>
    internal static class SmithyCollectRules {
        /// <summary>Validates the collection preconditions.</summary>
        /// <param name="smithyActive">Whether the smithy is active and healthy.</param>
        /// <param name="playerInTown">Whether the main party is physically in the smithy town.</param>
        /// <param name="townOwnedByPlayer">Whether the town belongs to the player clan.</param>
        /// <param name="screenFree">Whether no mission, map event, encounter, or non-map state is active.</param>
        /// <param name="availableOutput">The output stock count of the collected pair.</param>
        /// <param name="count">The requested collection count.</param>
        /// <returns>An empty string when the collection may proceed; otherwise the refusal.</returns>
        internal static string Validate(bool smithyActive, bool playerInTown, bool townOwnedByPlayer,
            bool screenFree, int availableOutput, int count) {
            if (!smithyActive) {
                return "The smithy is not active.";
            }
            if (!playerInTown) {
                return "The player must be physically in the smithy town.";
            }
            if (!townOwnedByPlayer) {
                return "The smithy town is not owned by the player clan.";
            }
            if (!screenFree) {
                return "Another screen with a temporary inventory is open.";
            }
            if (count <= 0) {
                return "The collection count must be positive.";
            }
            if (count > availableOutput) {
                return "The output stock holds only " + availableOutput + " of the pair.";
            }
            return "";
        }
    }

    /// <summary>Drives the town-menu collection of smithy outputs through the shared transfer.</summary>
    /// <remarks>
    /// Plan §15.6: the flow remembers the town, the exact pair, the count, and the pre-transfer
    /// stock; the commit re-validates everything and transfers through the shared two-sided
    /// ItemTransfer with compensation; a repeated confirm of the same request adds nothing.
    /// </remarks>
    internal static class SmithyCollectFlow {
        /// <summary>The key of the collectible output pair; the base output has no modifier.</summary>
        internal static ItemStackKey OutputKey => ItemStackKey.Create(FirstChainProfile.TestSwordItemId, "");

        /// <summary>Registers the collect option on the town menu.</summary>
        /// <param name="starter">The campaign game starter of the launched session.</param>
        internal static void Register(CampaignGameStarter starter) {
            if (starter == null) {
                throw new ArgumentNullException(nameof(starter));
            }
            starter.AddGameMenuOption("town", "wae_collect", "Collect smithy output",
                OnCondition, OnConsequence, false, -1, false, null);
        }

        /// <summary>Read-only availability check for the menu option.</summary>
        private static bool OnCondition(MenuCallbackArgs args) {
            TownSmithyCampaignBehavior? smithy = TownSmithyCampaignBehavior.Current();
            return smithy != null && smithy.IsActive && MobileParty.MainParty != null;
        }

        /// <summary>Opens the collection inquiry from the town menu.</summary>
        private static void OnConsequence(MenuCallbackArgs args) {
            OpenCollect();
        }

        /// <summary>Opens the collection flow: quantity choice, then the confirm summary.</summary>
        /// <returns>The user-facing result message.</returns>
        internal static string OpenCollect() {
            TownSmithyCampaignBehavior? smithy = TownSmithyCampaignBehavior.Current();
            if (smithy == null || !smithy.IsActive) {
                return "The smithy is not active.";
            }
            int available = smithy.ReadOutputStock(FirstChainProfile.TestSwordItemId);
            if (available <= 0) {
                return "The smithy output stock is empty.";
            }
            var elements = new List<InquiryElement>();
            for (int count = 1; count <= available; count++) {
                elements.Add(new InquiryElement(count, count.ToString(), null));
            }
            var data = new MultiSelectionInquiryData("Collect smithy output",
                "The output stock holds " + available + " x " + FirstChainProfile.TestSwordItemId
                + ". Choose how many to collect into your party inventory:",
                elements, true, 1, 1, "Confirm", "Cancel",
                selected => OnQuantitySelected(smithy, selected), selected => { }, "", true);
            MBInformationManager.ShowMultiSelectionInquiry(data, true, true);
            return "Collection flow opened.";
        }

        /// <summary>Shows the summary confirmation for the chosen count.</summary>
        private static void OnQuantitySelected(TownSmithyCampaignBehavior smithy, List<InquiryElement> selected) {
            if (selected == null || selected.Count != 1 || !(selected[0].Identifier is int count)) {
                return;
            }
            int available = smithy.ReadOutputStock(FirstChainProfile.TestSwordItemId);
            string reason = SmithyCollectRules.Validate(smithy.IsActive, PlayerInSmithyTown(),
                TownOwnedByPlayer(), ScreenFree(), available, count);
            if (reason.Length > 0) {
                if (reason.StartsWith("Another screen", StringComparison.Ordinal)) {
                    reason += " [" + DescribeScreenBlock() + "]";
                }
                InformationManager.DisplayMessage(new InformationMessage("WarAndEconomy: " + reason));
                return;
            }
            var data = new InquiryData("Collect smithy output",
                "Collect " + count + " x " + FirstChainProfile.TestSwordItemId + " from the smithy output "
                + "stock of '" + smithy.DescribeTown() + "' into the main party inventory.\n"
                + "The stock will decrease by the same count; the transfer is verified on both sides.",
                true, true, "Collect", "Cancel",
                () => CommitCollect(smithy, count), () => { }, "");
            InformationManager.ShowInquiry(data, true, true);
        }

        /// <summary>Commits one collection request through the shared transfer.</summary>
        private static void CommitCollect(TownSmithyCampaignBehavior smithy, int count) {
            long requestId = smithy.NextCollectRequestId();
            if (smithy.IsCollectApplied(requestId)) {
                return;
            }
            string error;
            ItemTransferResult result = smithy.CollectOutput(OutputKey, count, requestId, out error);
            InformationManager.DisplayMessage(new InformationMessage("WarAndEconomy: collect " + result
                + (error.Length > 0 ? ": " + error : " — " + count + " x " + FirstChainProfile.TestSwordItemId
                    + " collected.")));
        }

        /// <summary>Checks whether the main party is physically inside the smithy town.</summary>
        private static bool PlayerInSmithyTown() {
            TownSmithyCampaignBehavior? smithy = TownSmithyCampaignBehavior.Current();
            MobileParty? party = MobileParty.MainParty;
            if (smithy == null || party == null) {
                return false;
            }
            Settlement? current = party.CurrentSettlement;
            return current != null && smithy.IsTownSettlement(current);
        }

        /// <summary>Checks whether the smithy town belongs to the player clan.</summary>
        private static bool TownOwnedByPlayer() {
            TownSmithyCampaignBehavior? smithy = TownSmithyCampaignBehavior.Current();
            return smithy?.TownOwnedByPlayerClan() ?? false;
        }

        /// <summary>Checks that no blocking screen is active, allowing the smithy town's own encounter.</summary>
        private static bool ScreenFree() {
            return TownSmithyCampaignBehavior.Current()?.IsScreenFreeForCollect() ?? false;
        }

        /// <summary>Describes which screen condition blocks a collection, or an empty string when free.</summary>
        /// <returns>A short diagnostic code naming the first failing condition.</returns>
        /// <remarks>
        /// The screen refusal is a single boolean in the pure rules; this helper names the failing
        /// condition for diagnostics so a test run can tell a town-menu encounter from a real
        /// temporary-inventory screen (2026-12-22 in-game run).
        /// </remarks>
        internal static string DescribeScreenBlock() {
            Game? game = Game.Current;
            MobileParty? party = MobileParty.MainParty;
            if (game == null) {
                return "GameMissing";
            }
            if (party == null) {
                return "PartyMissing";
            }
            if (Mission.Current != null) {
                return "MissionActive";
            }
            if (party.MapEvent != null) {
                return "MapEventActive";
            }
            if (PlayerEncounter.Current != null) {
                return "EncounterActive:" + PlayerEncounter.Current.GetType().Name;
            }
            GameState? active = game.GameStateManager.ActiveState;
            if (active is MapState) {
                return "";
            }
            return "NonMapState:" + (active != null ? active.GetType().Name : "null");
        }
    }

    /// <summary>The town menu registration and the collect option for the smithy outputs.</summary>
    /// <remarks>
    /// The behavior hooks the session launch so the option registers exactly once per session.
    /// </remarks>
    internal static class SmithyMenuBootstrapper {
        /// <summary>Registers the smithy menu entries on the launched session.</summary>
        /// <param name="starter">The campaign game starter.</param>
        internal static void Register(CampaignGameStarter starter) {
            SmithyCollectFlow.Register(starter);
        }
    }
}