using System;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>The party-screen command families relevant to the tracked-troop protection.</summary>
    internal enum PartyScreenCommandKind {
        /// <summary>Any command that cannot change troop ownership; always allowed.</summary>
        Other,

        /// <summary>The vanilla upgrade command; refused for tracked types.</summary>
        UpgradeTroop,

        /// <summary>The prisoner recruitment command; refused for tracked types.</summary>
        RecruitTroop,

        /// <summary>A single-troop transfer between the two screen rosters.</summary>
        TransferTroop,

        /// <summary>The whole-package transfer of one roster side.</summary>
        TransferAllTroops
    }

    /// <summary>Pure refusal rules of the vanilla bypass protection for tracked troops.</summary>
    /// <remarks>
    /// Plan §10.5: tracked types never leave the main party through the party screen, so the
    /// upgrade and prisoner-recruit commands refuse unconditionally for them, transfers refuse
    /// whenever the main party is on screen, and the whole-package transfer refuses when the
    /// main party roster still holds a tracked type. Sorting and reordering stay allowed.
    /// </remarks>
    internal static class TroopUpgradeBypassRules {
        /// <summary>Checks whether one troop string ID belongs to the tracked test branch.</summary>
        /// <param name="troopId">The troop string ID, or null.</param>
        /// <returns>True for the source and target troops of the first chain.</returns>
        internal static bool IsTrackedTroop(string? troopId) {
            return string.Equals(troopId, FirstChainProfile.SourceTroopId, StringComparison.Ordinal)
                || string.Equals(troopId, FirstChainProfile.TargetTroopId, StringComparison.Ordinal);
        }

        /// <summary>Decides whether the party screen must refuse one command before any staging change.</summary>
        /// <param name="kind">The command family.</param>
        /// <param name="characterId">The troop string ID of the command, or null.</param>
        /// <param name="mainPartyOnScreen">Whether the main party is one of the two screen sides.</param>
        /// <param name="mainPartyHasTracked">Whether the main party member roster holds a tracked type.</param>
        /// <returns>True when the command must be refused with a visible reason.</returns>
        /// <remarks>
        /// A refusal happens before the window copies are modified, so no history, money, XP, or
        /// prisoner availability changes; the message points to the dedicated upgrade menu.
        /// </remarks>
        internal static bool ShouldReject(PartyScreenCommandKind kind, string? characterId,
            bool mainPartyOnScreen, bool mainPartyHasTracked) {
            switch (kind) {
                case PartyScreenCommandKind.UpgradeTroop:
                case PartyScreenCommandKind.RecruitTroop:
                    return IsTrackedTroop(characterId);
                case PartyScreenCommandKind.TransferTroop:
                    return mainPartyOnScreen && IsTrackedTroop(characterId);
                case PartyScreenCommandKind.TransferAllTroops:
                    return mainPartyOnScreen && mainPartyHasTracked;
                default:
                    return false;
            }
        }
    }
}
