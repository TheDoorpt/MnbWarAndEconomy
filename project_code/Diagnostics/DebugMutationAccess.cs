using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using WarAndEconomy.Equipment;

namespace WarAndEconomy.Diagnostics {
    /// <summary>The single non-persistent debug gate shared by every mutating MOD command.</summary>
    /// <remarks>
    /// The flag resets on every campaign load and is never saved. Mutating commands must call
    /// <see cref="EnsureAllowed"/> before touching campaign data; read-only diagnostics stay free.
    /// </remarks>
    public static class DebugMutationAccess {
        private static bool _enabled;

        /// <summary>Explicitly enables or disables mutations for the current session.</summary>
        /// <param name="enabled">True to allow mutations, false to block them.</param>
        /// <returns>The confirmation message for the console.</returns>
        /// <remarks>Enabling requires the game's cheat mode, matching the legacy prototype gate.</remarks>
        internal static string Set(bool enabled) {
            if (enabled && (Game.Current == null || !Game.Current.CheatMode)) {
                return "Enable the game's cheat mode before enabling debug mutations.";
            }
            _enabled = enabled;
            return enabled ? "Debug mutations ON for this session. Use a disposable test save." : "Debug mutations OFF.";
        }

        /// <summary>Resets the gate; called on every campaign load because the flag is never saved.</summary>
        internal static void Reset() {
            _enabled = false;
        }

        /// <summary>Checks whether mutating debug commands are allowed right now.</summary>
        /// <returns>True only when debug was explicitly enabled in this session.</returns>
        internal static bool IsEnabled => _enabled;

        /// <summary>Validates the mutation gate and reports the reason when it is closed.</summary>
        /// <param name="error">The refusal reason, empty when mutations are allowed.</param>
        /// <returns>True when a mutating command may proceed.</returns>
        internal static bool EnsureAllowed(out string error) {
            error = _enabled ? "" : "Enable cheat mode and run wae.debug on explicitly first.";
            return _enabled;
        }

        /// <summary>Returns the legacy prototype behavior of the current campaign, if any.</summary>
        internal static EquipmentPrototypeCampaignBehavior? LegacyBehavior() {
            Campaign? campaign = Campaign.Current;
            return campaign != null ? campaign.GetCampaignBehavior<EquipmentPrototypeCampaignBehavior>() : null;
        }
    }
}
