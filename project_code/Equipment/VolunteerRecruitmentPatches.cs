using System;
using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.ViewModelCollection.GameMenu.Recruitment;
using TaleWorlds.Library;
using WarAndEconomy.Equipment.Individual;

namespace WarAndEconomy.Equipment {
    /// <summary>Observes one confirmed volunteer recruitment basket and records its recruits once.</summary>
    /// <remarks>
    /// The accounting unit is the single <c>RecruitmentVM.OnDone</c> call
    /// (TaleWorlds.CampaignSystem.ViewModelCollection, token 0x06001136, verified 2026-12-21):
    /// the prefix snapshots the basket before the native mutation and the postfix reconciles the
    /// real roster and gold afterwards. Cancelling or reopening the screen never touches the
    /// world, so no other hook is needed; prisoner recruitment stays on the vanilla path.
    /// </remarks>
    [HarmonyPatch(typeof(RecruitmentVM), "OnDone")]
    internal static class VolunteerRecruitmentPatches {
        /// <summary>Prechecks the basket and starts the observation before the native confirm runs.</summary>
        /// <param name="__instance">The recruitment view model being confirmed.</param>
        /// <returns>False only when the whole basket is rejected because it mixes in the ready target troop.</returns>
        private static bool Prefix(RecruitmentVM __instance) {
            IndividualEquipmentCampaignBehavior? behavior = GetBehavior();
            if (behavior == null || !behavior.IsProfileActive || __instance == null) {
                return true;
            }
            List<RecruitmentCartEntry> cart = ReadCart(__instance);
            RecruitmentPrecheckResult precheck = RecruitmentReconciliation.PrecheckCart(cart,
                FirstChainProfile.SourceTroopId, FirstChainProfile.TargetTroopId);
            if (precheck == RecruitmentPrecheckResult.RejectCart) {
                InformationManager.DisplayMessage(new InformationMessage(
                    "WarAndEconomy: the volunteer basket mixes in a ready " + FirstChainProfile.TargetTroopId
                    + ". Remove that position from the basket; the whole basket was not recruited."));
                return false;
            }
            if (precheck == RecruitmentPrecheckResult.Track) {
                behavior.BeginRecruitment(cart, ReadRosterCounts(), ReadHeroGold());
            }
            return true;
        }

        /// <summary>Reconciles the real world after the native call and blocks mismatches.</summary>
        /// <param name="__instance">The recruitment view model being confirmed.</param>
        /// <param name="__exception">The native exception, if the call failed midway.</param>
        private static void Postfix(RecruitmentVM __instance, Exception? __exception) {
            IndividualEquipmentCampaignBehavior? behavior = GetBehavior();
            if (behavior == null) {
                return;
            }
            IReadOnlyDictionary<string, RecruitmentRosterCount> after = ReadRosterCounts();
            long gold = ReadHeroGold();
            if (__exception == null) {
                behavior.CompleteRecruitment(after, gold);
            }
            else {
                behavior.AbortRecruitment(after, gold);
            }
        }

        /// <summary>Resolves the current campaign's registry behavior without keeping stale references.</summary>
        private static IndividualEquipmentCampaignBehavior? GetBehavior() {
            Campaign? campaign = Campaign.Current;
            return campaign != null ? campaign.GetCampaignBehavior<IndividualEquipmentCampaignBehavior>() : null;
        }

        /// <summary>Reads the basket entries with their troop IDs and gold costs.</summary>
        private static List<RecruitmentCartEntry> ReadCart(RecruitmentVM instance) {
            var cart = new List<RecruitmentCartEntry>();
            MBBindingList<RecruitVolunteerTroopVM>? troops = instance.TroopsInCart;
            if (troops == null) {
                return cart;
            }
            foreach (RecruitVolunteerTroopVM entry in troops) {
                if (entry == null) {
                    continue;
                }
                CharacterObject? character = entry.Character;
                cart.Add(new RecruitmentCartEntry(character != null ? character.StringId : "", entry.Cost));
            }
            return cart;
        }

        /// <summary>Reads the total and wounded counts of both supported troops in the main party.</summary>
        private static Dictionary<string, RecruitmentRosterCount> ReadRosterCounts() {
            var counts = new Dictionary<string, RecruitmentRosterCount>(StringComparer.Ordinal);
            MobileParty? party = MobileParty.MainParty;
            if (party == null) {
                return counts;
            }
            foreach (string troopId in new[] { FirstChainProfile.SourceTroopId, FirstChainProfile.TargetTroopId }) {
                CharacterObject? troop = FindTroop(troopId);
                if (troop == null) {
                    continue;
                }
                int index = party.MemberRoster.FindIndexOfTroop(troop);
                if (index >= 0) {
                    counts[troopId] = new RecruitmentRosterCount(
                        party.MemberRoster.GetElementNumber(index),
                        party.MemberRoster.GetElementWoundedNumber(index));
                }
            }
            return counts;
        }

        /// <summary>Reads the hero gold as a wide value for the payment comparison.</summary>
        private static long ReadHeroGold() {
            Hero? hero = Hero.MainHero;
            return hero != null ? hero.Gold : 0;
        }

        /// <summary>Finds one troop by its stable string ID without relying on localized names.</summary>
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
}
