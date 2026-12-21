using System;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;
using WarAndEconomy.Equipment.Individual;

namespace WarAndEconomy.Equipment {
    /// <summary>Refuses the vanilla party-screen commands that would bypass the tracked-troop registry.</summary>
    /// <remarks>
    /// The prefix runs inside <c>PartyScreenLogic.ProcessCommand</c>
    /// (TaleWorlds.CampaignSystem, token 0x06002DDF, re-verified 2026-12-21) before any window
    /// staging copy changes, so a refusal writes no history, money, XP, or prisoner state
    /// (plan §10.5). Sorting, reordering, and every untracked troop stay on the vanilla path.
    /// </remarks>
    [HarmonyPatch(typeof(PartyScreenLogic), "ProcessCommand")]
    internal static class TroopUpgradeBypassPatch {
        /// <summary>Refuses tracked-troop commands while the registry has any commitment.</summary>
        /// <param name="__instance">The party screen logic processing the command.</param>
        /// <param name="command">The command about to be staged.</param>
        /// <returns>False only when the command is refused with a visible reason.</returns>
        private static bool Prefix(PartyScreenLogic __instance, PartyScreenLogic.PartyCommand command) {
            IndividualEquipmentCampaignBehavior? behavior = GetBehavior();
            if (behavior == null || (!behavior.HasCommitment && !behavior.IsProfileActive)) {
                return true;
            }
            if (__instance == null || command == null) {
                return true;
            }
            PartyScreenCommandKind kind = Classify(command.Code);
            if (kind == PartyScreenCommandKind.Other) {
                return true;
            }
            string? characterId = command.Character != null ? command.Character.StringId : null;
            bool mainPartyOnScreen = TouchesMainParty(__instance);
            bool mainPartyHasTracked = mainPartyOnScreen && MainPartyHasTracked();
            if (!TroopUpgradeBypassRules.ShouldReject(kind, characterId, mainPartyOnScreen, mainPartyHasTracked)) {
                return true;
            }
            InformationManager.DisplayMessage(new InformationMessage(
                "WarAndEconomy: this command is blocked for the tracked test-branch troops. "
                + "Use the 'Squad equipment' town menu entry for the first upgrade; "
                + "the vanilla path cannot keep the personal kit consistent."));
            return false;
        }

        /// <summary>Maps one native command code to the protected family, or Other.</summary>
        private static PartyScreenCommandKind Classify(PartyScreenLogic.PartyCommandCode code) {
            switch (code) {
                case PartyScreenLogic.PartyCommandCode.UpgradeTroop:
                    return PartyScreenCommandKind.UpgradeTroop;
                case PartyScreenLogic.PartyCommandCode.RecruitTroop:
                    return PartyScreenCommandKind.RecruitTroop;
                case PartyScreenLogic.PartyCommandCode.TransferTroop:
                    return PartyScreenCommandKind.TransferTroop;
                case PartyScreenLogic.PartyCommandCode.TransferAllTroops:
                    return PartyScreenCommandKind.TransferAllTroops;
                default:
                    return PartyScreenCommandKind.Other;
            }
        }

        /// <summary>Detects the main party by the real screen sides, never by a fixed position.</summary>
        private static bool TouchesMainParty(PartyScreenLogic instance) {
            MobileParty? party = MobileParty.MainParty;
            if (party == null) {
                return false;
            }
            PartyBase main = party.Party;
            return instance.LeftOwnerParty == main || instance.RightOwnerParty == main;
        }

        /// <summary>Checks whether the main party member roster holds any tracked type.</summary>
        private static bool MainPartyHasTracked() {
            MobileParty? party = MobileParty.MainParty;
            if (party == null) {
                return false;
            }
            MBReadOnlyList<CharacterObject>? all = CharacterObject.All;
            if (all == null) {
                return false;
            }
            foreach (CharacterObject troop in all) {
                if (troop != null && TroopUpgradeBypassRules.IsTrackedTroop(troop.StringId)
                    && party.MemberRoster.FindIndexOfTroop(troop) >= 0) {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Resolves the current campaign's registry behavior.</summary>
        private static IndividualEquipmentCampaignBehavior? GetBehavior() {
            Campaign? campaign = Campaign.Current;
            return campaign != null ? campaign.GetCampaignBehavior<IndividualEquipmentCampaignBehavior>() : null;
        }
    }
}
