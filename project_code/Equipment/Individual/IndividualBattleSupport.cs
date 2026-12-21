namespace WarAndEconomy.Equipment.Individual {
    /// <summary>The plain facts one battle presents to the support decision.</summary>
    /// <param name="IsFieldBattle">Whether the battle is a field battle.</param>
    /// <param name="IsNaval">Whether the battle is a naval battle.</param>
    /// <param name="IsPlayerEvent">Whether the player participates in the battle.</param>
    /// <param name="PlayerSideKnown">Whether the player side is one of the two battle sides.</param>
    /// <param name="MainPartyInBattle">Whether the main party participates in the battle.</param>
    /// <param name="AutoResolveSimulated">Whether the battle resolves automatically or is simulated.</param>
    /// <param name="AttackerPartyCount">The number of parties on the attacker side.</param>
    /// <param name="DefenderPartyCount">The number of parties on the defender side.</param>
    /// <param name="HasTrackedParticipants">Whether any tracked-troop participant exists in the battle.</param>
    /// <param name="RosterAmbiguous">Whether the tracked roster cannot be reconciled with the records.</param>
    internal sealed record IndividualBattleFacts(
        bool IsFieldBattle,
        bool IsNaval,
        bool IsPlayerEvent,
        bool PlayerSideKnown,
        bool MainPartyInBattle,
        bool AutoResolveSimulated,
        int AttackerPartyCount,
        int DefenderPartyCount,
        bool HasTrackedParticipants,
        bool RosterAmbiguous);

    /// <summary>The outcome of the pure support decision.</summary>
    internal enum IndividualBattleSupportResult {
        /// <summary>No tracked participants; the vanilla battle path runs.</summary>
        Vanilla,

        /// <summary>A supported personal field battle; preparation may bind the records.</summary>
        Prepare,

        /// <summary>An unsupported battle; refuse with the reason before any mutation.</summary>
        Refuse
    }

    /// <summary>Pure support decision of the first-chain battle integration.</summary>
    /// <remarks>
    /// Plan §12.1: one decision per encounter, computed before the mission and repeated right
    /// before the attack consequence. Automated battles, mixed sides, naval battles, sieges,
    /// ambiguous health, and unconfirmed rosters refuse with a reason instead of running a
    /// partial personal-kit path.
    /// </remarks>
    internal static class IndividualBattleSupport {
        /// <summary>Decides the vanilla, prepare, or refuse outcome for one battle.</summary>
        /// <param name="facts">The plain battle facts.</param>
        /// <returns>The decision and a structured reason, empty for Vanilla and Prepare.</returns>
        internal static (IndividualBattleSupportResult Result, string Reason) Decide(IndividualBattleFacts facts) {
            if (!facts.HasTrackedParticipants) {
                return (IndividualBattleSupportResult.Vanilla, "");
            }
            if (!facts.IsFieldBattle) {
                return (IndividualBattleSupportResult.Refuse,
                    "Only personal field battles are supported; this is a siege or another battle kind.");
            }
            if (facts.IsNaval) {
                return (IndividualBattleSupportResult.Refuse, "Naval battles are outside the personal-kit support.");
            }
            if (!facts.IsPlayerEvent || !facts.PlayerSideKnown) {
                return (IndividualBattleSupportResult.Refuse,
                    "The player does not take part in this battle with a known side.");
            }
            if (facts.AutoResolveSimulated) {
                return (IndividualBattleSupportResult.Refuse,
                    "Automatic or simulated battles cannot carry the personal kits.");
            }
            if (!facts.MainPartyInBattle) {
                return (IndividualBattleSupportResult.Refuse,
                    "The main party holding the tracked soldiers is absent from the battle.");
            }
            if (facts.AttackerPartyCount != 1 || facts.DefenderPartyCount != 1) {
                return (IndividualBattleSupportResult.Refuse,
                    "Mixed or multi-party battles are outside the first scope; one party per side only.");
            }
            if (facts.RosterAmbiguous) {
                return (IndividualBattleSupportResult.Refuse,
                    "The tracked roster is ambiguous; wait for full recovery or load the original test save.");
            }
            return (IndividualBattleSupportResult.Prepare, "");
        }
    }
}