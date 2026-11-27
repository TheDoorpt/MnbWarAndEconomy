using Bannerlord.UIExtenderEx;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace WarAndEconomy {
    /// <summary>
    /// Provides the entry point for the WarAndEconomy module.
    /// </summary>
    public class SubModule : MBSubModuleBase {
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
