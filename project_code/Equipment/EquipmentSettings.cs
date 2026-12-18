using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.PerCampaign;

namespace WarAndEconomy.Equipment {
    /// <summary>Per-campaign MCM settings for the two-soldier equipment prototype.</summary>
    /// <remarks>
    /// The battle loot share is now derived from surviving fighters rather than a fixed
    /// percentage, so the former <c>BattleLootShare</c> setting has been removed. This
    /// settings class remains as the provider cache identity for the mod options screen.
    /// </remarks>
    public sealed class EquipmentSettings : AttributePerCampaignSettings<EquipmentSettings> {
        /// <summary>Stable settings identifier used by the MCM provider cache.</summary>
        public override string Id => "WarAndEconomy";

        /// <summary>Display name shown inside the mod options screen.</summary>
        public override string DisplayName => "WarAndEconomy";

        /// <summary>Folder name for the per-campaign JSON settings file.</summary>
        public override string FolderName => "WarAndEconomy";
    }
}
