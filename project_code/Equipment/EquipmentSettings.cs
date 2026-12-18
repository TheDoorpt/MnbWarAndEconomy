using System;
using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.PerCampaign;

namespace WarAndEconomy.Equipment {
    /// <summary>Per-campaign MCM settings for the two-soldier equipment prototype.</summary>
    /// <remarks>
    /// The loot share controls how much of the dead soldiers' pool value the winning player
    /// party receives. Values are whole percents; the modifier does not affect item value.
    /// </remarks>
    public sealed class EquipmentSettings : AttributePerCampaignSettings<EquipmentSettings> {
        /// <summary>Stable settings identifier used by the MCM provider cache.</summary>
        public override string Id => "WarAndEconomy";

        /// <summary>Display name shown inside the mod options screen.</summary>
        public override string DisplayName => "WarAndEconomy";

        /// <summary>Folder name for the per-campaign JSON settings file.</summary>
        public override string FolderName => "WarAndEconomy";

        /// <summary>Share of the dead soldiers' loot pool value delivered to the winning player party.</summary>
        [SettingPropertyInteger("Battle loot share", EquipmentSettingsAccess.MinimumSharePercent, 100, "0%", Order = 0,
            HintText = "Share of the dead soldiers' loot pool value the winning player party receives. "
                + "Items are indivisible; the delivered sum is the nearest achievable amount. "
                + "100% delivers the whole pool. AI winners still receive everything (vanilla rule).")]
        public int BattleLootShare { get; set; } = 30;
    }
}
