using Bannerlord.UIExtenderEx;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using WarAndEconomy.Economy.FirstChain;
using WarAndEconomy.Equipment;
using WarAndEconomy.Equipment.Individual;

namespace WarAndEconomy {
    /// <summary>
    /// Provides the entry point for the WarAndEconomy module.
    /// </summary>
    public class SubModule : MBSubModuleBase {
        /// <summary>Registers the opt-in equipment preparation registry for new and loaded campaigns.</summary>
        protected override void OnGameStart(Game game, IGameStarter gameStarter) {
            base.OnGameStart(game, gameStarter);
            if (game.GameType is Campaign && gameStarter is CampaignGameStarter campaignStarter) {
                campaignStarter.AddBehavior(new EquipmentPrototypeCampaignBehavior());
                campaignStarter.AddBehavior(new EquipmentBattleCampaignBehavior());
                campaignStarter.AddBehavior(new IndividualEquipmentCampaignBehavior());
                campaignStarter.AddBehavior(new IndividualBattleCoordinator());
                campaignStarter.AddBehavior(new TownSmithyCampaignBehavior());
                campaignStarter.AddBehavior(new VillagerSupplyCampaignBehavior());
                // R3 §4: the type must exist before the settlement XML deserialization.
                SmithyBuildingTypes.EnsureRegistered();
            }
        }

        /// <summary>
        /// Registers this module's Harmony patches and UI extensions.
        /// </summary>
        protected override void OnSubModuleLoad() {
            base.OnSubModuleLoad();

            var harmony = new Harmony("com.thedoor.warandeconomy");
            harmony.PatchAll(typeof(SubModule).Assembly);

            var extender = UIExtender.Create("WarAndEconomy");
            extender.Register(typeof(SubModule).Assembly);
            extender.Enable();
        }
    }
}
