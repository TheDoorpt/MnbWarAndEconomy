using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using WarAndEconomy.Equipment;
using WarAndEconomy.Equipment.Individual;

namespace WarAndEconomy.Economy.FirstChain {
    /// <summary>Decides which equipment mode may run in one campaign session.</summary>
    /// <remarks>
    /// The legacy two-sword reservation and the first-chain registry are mutually exclusive
    /// (plan §3.1): once either mode has a commitment or a fault, the other cannot activate.
    /// This pure decision is shared by the setup commands and the future battle dispatcher.
    /// </remarks>
    internal static class ModeConflict {
        /// <summary>The exclusive mode result of the current campaign.</summary>
        internal enum Mode {
            /// <summary>Neither mode is present; vanilla behavior applies.</summary>
            None,

            /// <summary>Only the legacy two-sword prototype is active.</summary>
            Legacy,

            /// <summary>Only the first-chain individual registry is active.</summary>
            FirstChain,

            /// <summary>Both modes have commitments or faults; activation is blocked.</summary>
            Conflict
        }

        /// <summary>Reads the current campaign's mode without changing any data.</summary>
        /// <returns>The exclusive mode decision.</returns>
        internal static Mode GetCurrent() {
            Campaign? campaign = Campaign.Current;
            if (campaign == null) {
                return Mode.None;
            }
            EquipmentPrototypeCampaignBehavior? legacy = campaign.GetCampaignBehavior<EquipmentPrototypeCampaignBehavior>();
            IndividualEquipmentCampaignBehavior? individual = campaign.GetCampaignBehavior<IndividualEquipmentCampaignBehavior>();
            bool legacyActive = legacy != null && legacy.HasCommitment;
            bool individualActive = individual != null && individual.HasCommitment;
            if (legacyActive && individualActive) {
                return Mode.Conflict;
            }
            if (legacyActive) {
                return Mode.Legacy;
            }
            if (individualActive) {
                return Mode.FirstChain;
            }
            return Mode.None;
        }

        /// <summary>Checks whether a new mode may be activated in the current campaign.</summary>
        /// <param name="requested">The mode the caller wants to activate.</param>
        /// <param name="reason">The refusal reason, empty when activation is allowed.</param>
        /// <returns>True when the requested mode may proceed.</returns>
        internal static bool CanActivate(Mode requested, out string reason) {
            Mode current = GetCurrent();
            switch (current) {
                case Mode.Conflict:
                    reason = "Both the legacy prototype and the first-chain registry are present. Load the original test save.";
                    return false;
                case Mode.Legacy when requested != Mode.Legacy:
                    reason = "The legacy two-sword prototype is already active in this campaign. Load the original test save to start the first chain.";
                    return false;
                case Mode.FirstChain when requested != Mode.FirstChain:
                    reason = "The first-chain registry is already active in this campaign. Load the original test save to start the legacy prototype.";
                    return false;
                default:
                    reason = "";
                    return true;
            }
        }
    }
}
