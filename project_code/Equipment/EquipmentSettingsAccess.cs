using System;

namespace WarAndEconomy.Equipment {
    /// <summary>Reads the MCM loot share without forcing the settings provider to exist.</summary>
    /// <remarks>
    /// Falls back to the agreed default outside an MCM-loaded game or when the
    /// per-campaign instance is not ready, so battles never crash during tests.
    /// </remarks>
    internal static class EquipmentSettingsAccess {
        /// <summary>Agreed default: 30 percent of the dead soldiers' pool value.</summary>
        internal const int DefaultSharePercent = 30;

        /// <summary>Reads the configured share, clamped to the documented 0..100 range.</summary>
        /// <returns>The effective share percent, or the default when MCM is unavailable.</returns>
        internal static int ReadSharePercent() {
            EquipmentSettings? settings = null;
            try {
                settings = EquipmentSettings.Instance;
            }
            catch (Exception) {
                // MCM resolves the instance through its service container; absence must not crash battles.
            }
            if (settings == null) {
                return DefaultSharePercent;
            }
            int share = settings.BattleLootShare;
            return share < 0 || share > 100 ? DefaultSharePercent : share;
        }
    }
}
