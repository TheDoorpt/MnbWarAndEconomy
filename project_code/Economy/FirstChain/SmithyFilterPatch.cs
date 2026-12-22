using HarmonyLib;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Buildings;

namespace WarAndEconomy.Economy.FirstChain {
    /// <summary>Keeps the mod's smithy type out of every settlement except the configured town.</summary>
    /// <remarks>
    /// R3 §5: the native filter returns true everywhere for an unknown type, so
    /// <c>BuildDevelopmentsAtGameStart</c> would spread it across all fortified settlements.
    /// For the own ID the patch decides alone: only the active phase, the selected town, and
    /// never a castle; without a loaded behavior the answer stays false.
    /// </remarks>
    [HarmonyPatch(typeof(DefaultBuildingModel), nameof(DefaultBuildingModel.CanAddBuildingTypeToTown))]
    internal static class SmithyFilterPatch {
        /// <summary>Decides the own type and passes every other type to the original model.</summary>
        /// <param name="buildingType">The building type the game asks about.</param>
        /// <param name="town">The candidate town.</param>
        /// <param name="__result">The replaced answer for the own type.</param>
        /// <returns>False only for the own type; the original runs for everything else.</returns>
        /// <remarks>
        /// The prefix parameter must keep the game's name <c>buildingType</c>: Harmony binds
        /// prefix parameters by name, and a mismatch throws a patching exception at load.
        /// </remarks>
        private static bool Prefix(BuildingType buildingType, Town town, ref bool __result) {
            if (buildingType == null || buildingType.StringId != SmithyBuildingTypes.SmithyTypeId) {
                return true;
            }
            TownSmithyCampaignBehavior? behavior = TownSmithyCampaignBehavior.Current();
            __result = behavior != null && behavior.IsSmithyFilterAllowed(town);
            return false;
        }
    }
}