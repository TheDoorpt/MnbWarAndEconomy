using System;

namespace WarAndEconomy.Equipment {
    /// <summary>Reports the MCM settings provider availability without forcing it to exist.</summary>
    /// <remarks>
    /// The battle loot share is now derived from surviving fighters, not a fixed MCM percentage,
    /// so this helper only confirms that the mod options provider is reachable for diagnostics.
    /// </remarks>
    internal static class EquipmentSettingsAccess {
        /// <summary>Describes whether the per-campaign MCM provider is available.</summary>
        /// <returns>A diagnostic string without changing the campaign or settings file.</returns>
        internal static string Describe() {
            EquipmentSettings? settings = GetSettings(out string status);
            return settings != null
                ? "MCM available=True; the battle loot share is derived from surviving fighters, not a fixed percentage."
                : $"MCM available=False; the survivor-based loot share works without MCM. {status}";
        }

        /// <summary>Resolves the optional provider while retaining a diagnostic reason for fallback.</summary>
        /// <param name="status">The reason the provider could not supply a settings instance.</param>
        /// <returns>The campaign's settings, or null when MCM is not ready.</returns>
        private static EquipmentSettings? GetSettings(out string status) {
            status = "The per-campaign settings instance is not ready.";
            try {
                return EquipmentSettings.Instance;
            }
            catch (Exception exception) {
                status = exception.GetType().Name + ": " + exception.Message;
                return null;
            }
        }
    }
}
