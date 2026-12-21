using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements.Buildings;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace WarAndEconomy.Economy.FirstChain {
    /// <summary>Registers and idempotently initializes the mod's own smithy building type.</summary>
    /// <remarks>
    /// Plan §13.1 and R3: the registration runs from <c>SubModule.OnGameStart</c> before the
    /// settlement XML deserialization; a presumed instance created by the save loader is only
    /// initialized, never duplicated. The costs array keeps the game-required length of three
    /// because <c>Building.GetConstructionCost</c> indexes it by the current level.
    /// </remarks>
    internal static class SmithyBuildingTypes {
        /// <summary>The stable string ID of the test smithy building type.</summary>
        internal const string SmithyTypeId = "wae_town_smithy";

        /// <summary>The game-mandated construction cost slots for levels 0..2.</summary>
        /// <remarks>
        /// Level 0 is never read (StartLevel is 1); the prototype adds the building directly, so
        /// the displayed upgrade costs stay as deliberate placeholders, not a balance decision.
        /// </remarks>
        internal static readonly int[] ProductionCosts = { 0, 2000, 4000 };

        /// <summary>Ensures the smithy type exists and is initialized in the current campaign.</summary>
        /// <returns>The registered type, or null when no object manager exists yet.</returns>
        /// <exception cref="InvalidOperationException">Thrown when registration returns no instance.</exception>
        internal static BuildingType? EnsureRegistered() {
            Game? game = Game.Current;
            MBObjectManager? manager = game?.ObjectManager;
            if (manager == null) {
                return null;
            }
            BuildingType type = manager.GetObject<BuildingType>(SmithyTypeId)
                ?? manager.RegisterPresumedObject(new BuildingType(SmithyTypeId));
            if (type == null) {
                throw new InvalidOperationException("The building type registration returned no instance.");
            }
            if (!type.IsInitialized) {
                type.Initialize(
                    new TextObject("Town Smithy (test)"),
                    new TextObject("Test receiver of the first economic chain; produces the agreed test sword."),
                    (int[])ProductionCosts.Clone(),
                    Array.Empty<Tuple<BuildingEffectEnum, BuildingEffectIncrementType, float, float, float>>(),
                    false,
                    0f,
                    1);
            }
            return type;
        }
    }
}