using System;

namespace WarAndEconomy.Equipment {
    /// <summary>Reads the MCM loot share without forcing the settings provider to exist.</summary>
    /// <remarks>
    /// Falls back to the agreed default outside an MCM-loaded game or when the
    /// per-campaign instance is not ready, so battles never crash during tests.
    /// </remarks>
    internal static class EquipmentSettingsAccess {
        /// <summary>Lowest share permitted by the player's settings.</summary>
        internal const int MinimumSharePercent = 10;

        /// <summary>Agreed default: 30 percent of the dead soldiers' pool value.</summary>
        internal const int DefaultSharePercent = 30;

        /// <summary>Reads the configured share, clamped to the documented 10..100 range.</summary>
        /// <returns>The effective share percent, or the default when MCM is unavailable.</returns>
        internal static int ReadSharePercent() {
            EquipmentSettings? settings = GetSettings(out _);
            return settings != null ? NormalizeSharePercent(settings.BattleLootShare) : DefaultSharePercent;
        }

        /// <summary>Reports whether the effective share comes from MCM or the fallback.</summary>
        /// <returns>A diagnostic string without changing the configured share or campaign.</returns>
        internal static string Describe() {
            EquipmentSettings? settings = GetSettings(out string status);
            return settings != null
                ? $"MCM available=True; stored={settings.BattleLootShare}%; effective={NormalizeSharePercent(settings.BattleLootShare)}%; range=10..100%."
                : $"MCM available=False; effective={DefaultSharePercent}%; range=10..100%; {status}";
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

        /// <summary>Constrains existing settings, including old zero-percent values, to the supported range.</summary>
        /// <param name="sharePercent">The stored setting before validation.</param>
        /// <returns>A share between 10 and 100 percent, inclusive.</returns>
        internal static int NormalizeSharePercent(int sharePercent) =>
            sharePercent < MinimumSharePercent ? MinimumSharePercent : sharePercent > 100 ? 100 : sharePercent;
    }
}
