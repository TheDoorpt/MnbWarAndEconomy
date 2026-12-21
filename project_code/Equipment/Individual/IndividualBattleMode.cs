namespace WarAndEconomy.Equipment.Individual {
    /// <summary>The battle handler selected by the shared patch entry points.</summary>
    /// <remarks>
    /// Plan §12.1: exactly one handler owns the battle mutations; a prefix must never issue a
    /// new kit while another postfix confirms the legacy swords or a second loot delivery.
    /// </remarks>
    internal enum BattleHandlerChoice {
        /// <summary>Neither mode has any commitment; the vanilla battle runs unchanged.</summary>
        Vanilla,

        /// <summary>The legacy two-sword prototype owns the battle.</summary>
        Legacy,

        /// <summary>The first-chain registry owns the battle.</summary>
        FirstChain,

        /// <summary>Both modes hold commitments; activation must be refused with a diagnostic conflict.</summary>
        Conflict
    }

    /// <summary>Pure handler selection of the shared battle patch entry points.</summary>
    internal static class IndividualBattleMode {
        /// <summary>Selects the single battle owner from the two mode commitments.</summary>
        /// <param name="legacyCommitment">Whether the legacy prototype has any commitment or fault.</param>
        /// <param name="firstChainCommitment">Whether the first-chain registry has any tracked commitment.</param>
        /// <returns>The one handler that may mutate this battle.</returns>
        internal static BattleHandlerChoice SelectHandler(bool legacyCommitment, bool firstChainCommitment) {
            if (legacyCommitment && firstChainCommitment) {
                return BattleHandlerChoice.Conflict;
            }
            if (legacyCommitment) {
                return BattleHandlerChoice.Legacy;
            }
            if (firstChainCommitment) {
                return BattleHandlerChoice.FirstChain;
            }
            return BattleHandlerChoice.Vanilla;
        }
    }
}