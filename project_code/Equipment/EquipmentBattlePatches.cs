using System;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.BattleWreckages;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using WarAndEconomy.Equipment.Individual;
using GameEquipment = TaleWorlds.Core.Equipment;

namespace WarAndEconomy.Equipment {
    /// <summary>Routes every shared battle hook to the single mode that owns the battle.</summary>
    /// <remarks>
    /// Plan §12.1: the branch happens before any mutation, so one prefix can never issue a new
    /// kit while another postfix confirms the legacy swords or delivers a second loot batch.
    /// A conflict between both commitments is a diagnostic refusal that leaves the battle vanilla.
    /// </remarks>
    internal static class EquipmentBattleRouter {
        /// <summary>Resolves the battle owner for the current campaign state.</summary>
        /// <param name="legacy">The legacy prototype behavior, or null outside a campaign.</param>
        /// <param name="battle">The first-chain battle coordinator, or null outside a campaign.</param>
        /// <returns>The single handler choice; a conflict degrades to vanilla with a registry fault.</returns>
        internal static BattleHandlerChoice Route(out EquipmentBattleCampaignBehavior? legacy,
            out IndividualBattleCoordinator? battle) {
            legacy = EquipmentBattleCampaignBehavior.Current();
            battle = IndividualBattleCoordinator.Current();
            IndividualEquipmentCampaignBehavior? registry = IndividualBattleCoordinator.Registry();
            BattleHandlerChoice choice = IndividualBattleMode.SelectHandler(
                legacy?.HasCommitment ?? false, registry?.HasCommitment ?? false);
            if (choice == BattleHandlerChoice.Conflict && registry != null) {
                registry.NoteBattleFault("BattleConflict: the legacy prototype and the first-chain registry both "
                    + "hold commitments; personal-kit processing is disabled for this save.");
            }
            return choice == BattleHandlerChoice.Conflict ? BattleHandlerChoice.Vanilla : choice;
        }
    }

    /// <summary>Distinguishes an executed prefix from a prefix skipped by another Harmony patch.</summary>
    internal sealed class EquipmentBattlePatchState {
        internal int Slot = -1;
        internal bool FirstChainAccepted;

        /// <summary>Marks a native casualty exception as uncertain without suppressing the exception itself.</summary>
        internal void NativeCasualtyFailed(Exception? exception) {
            EquipmentBattleCampaignBehavior? behavior = EquipmentBattleCampaignBehavior.Current();
            if (Slot >= 0 && exception != null && behavior != null) {
                behavior.Fault("Native casualty processing failed: " + exception.Message);
            }
            if (exception != null && FirstChainAccepted) {
                IndividualEquipmentCampaignBehavior? registry = IndividualBattleCoordinator.Registry();
                registry?.NoteBattleFault("Native casualty processing failed: " + exception.Message);
            }
        }
    }

    /// <summary>Binds finalized battle rosters before origins are supplied to initial waves and reinforcements.</summary>
    [HarmonyPatch(typeof(MapEventSide), nameof(MapEventSide.MakeReadyForMission))]
    internal static class EquipmentBattleReadyPatch {
        /// <summary>Ignores unarmed campaigns and prepares only the owning party's supported event.</summary>
        private static void Postfix(MapEventSide __instance) {
            BattleHandlerChoice choice = EquipmentBattleRouter.Route(
                out EquipmentBattleCampaignBehavior? legacy, out IndividualBattleCoordinator? battle);
            if (choice == BattleHandlerChoice.Legacy && legacy != null) {
                legacy.PrepareBattle(__instance.MapEvent);
            }
            else if (choice == BattleHandlerChoice.FirstChain && battle != null) {
                battle.PrepareBattle(__instance.MapEvent);
            }
        }
    }

    /// <summary>Supplies exact equipment at the common agent creation boundary and verifies the returned agent.</summary>
    [HarmonyPatch(typeof(Mission), nameof(Mission.SpawnAgent),
        new[] { typeof(AgentBuildData), typeof(bool), typeof(GameEquipment), typeof(ItemObject) })]
    internal static class EquipmentBattleSpawnPatch {
        /// <summary>Preserves ordinary spawning unless an armed, supported personal origin is found.</summary>
        private static bool Prefix(Mission __instance, AgentBuildData agentBuildData,
            ref GameEquipment? agentSpawnEquipment, ref ItemObject? formationBannerItem, ref Agent? __result,
            out EquipmentBattlePatchState? __state) {
            __state = null;
            BattleHandlerChoice choice = EquipmentBattleRouter.Route(
                out EquipmentBattleCampaignBehavior? legacy, out IndividualBattleCoordinator? battle);
            if (choice == BattleHandlerChoice.Legacy && legacy != null) {
                __state = new EquipmentBattlePatchState();
                return legacy.BeforeSpawn(__instance, agentBuildData,
                    ref agentSpawnEquipment, ref formationBannerItem, ref __result, out __state.Slot);
            }
            if (choice == BattleHandlerChoice.FirstChain && battle != null) {
                __state = new EquipmentBattlePatchState { FirstChainAccepted = true };
                return battle.BeforeSpawn(__instance, agentBuildData,
                    ref agentSpawnEquipment, ref formationBannerItem, ref __result);
            }
            return true;
        }

        /// <summary>Commits only actual agents with the exact selected sword.</summary>
        private static void Postfix(Mission __instance, AgentBuildData agentBuildData,
            Agent? __result, EquipmentBattlePatchState? __state) {
            if (__state == null) {
                return;
            }
            BattleHandlerChoice choice = EquipmentBattleRouter.Route(
                out EquipmentBattleCampaignBehavior? legacy, out IndividualBattleCoordinator? battle);
            if (choice == BattleHandlerChoice.Legacy && legacy != null) {
                legacy.AfterSpawn(__state.Slot, __result);
                legacy.CaptureSpawn(__instance, agentBuildData, __result);
            }
            else if (choice == BattleHandlerChoice.FirstChain && battle != null) {
                battle.AfterSpawn(agentBuildData, __result);
            }
        }

        /// <summary>Leaves native exceptions visible and never claims a partially built agent was safely removed.</summary>
        private static Exception? Finalizer(Exception? __exception, EquipmentBattlePatchState? __state) {
            if (__exception == null || __state == null) {
                return __exception;
            }
            BattleHandlerChoice choice = EquipmentBattleRouter.Route(
                out EquipmentBattleCampaignBehavior? legacy, out IndividualBattleCoordinator? battle);
            if (choice == BattleHandlerChoice.Legacy && legacy != null && __state.Slot >= 0) {
                legacy.SpawnFailed(__state.Slot, __exception);
            }
            else if (choice == BattleHandlerChoice.FirstChain && battle != null) {
                IndividualEquipmentCampaignBehavior? registry = IndividualBattleCoordinator.Registry();
                registry?.NoteBattleFault("Agent creation failed: " + __exception.Message);
            }
            return __exception;
        }
    }

    /// <summary>Records deaths at the boundary that still contains party and individual descriptor information.</summary>
    [HarmonyPatch(typeof(MapEventParty), nameof(MapEventParty.OnTroopKilled))]
    internal static class EquipmentBattleKilledPatch {
        /// <summary>Skips only an already applied casualty of the same tracked individual.</summary>
        private static bool Prefix(MapEventParty __instance, UniqueTroopDescriptor troopSeed, out EquipmentBattlePatchState? __state) {
            __state = null;
            BattleHandlerChoice choice = EquipmentBattleRouter.Route(
                out EquipmentBattleCampaignBehavior? legacy, out IndividualBattleCoordinator? battle);
            if (choice == BattleHandlerChoice.Legacy && legacy != null) {
                __state = new EquipmentBattlePatchState();
                return legacy.BeforeCasualty(__instance, troopSeed, true, out __state.Slot);
            }
            if (choice == BattleHandlerChoice.FirstChain && battle != null) {
                __state = new EquipmentBattlePatchState();
                bool accepted = battle.BeforeCasualty(__instance, troopSeed, true);
                __state.FirstChainAccepted = true;
                return accepted;
            }
            return true;
        }

        /// <summary>Synchronizes the registry only after the native death state is present.</summary>
        private static void Postfix(MapEventParty __instance, UniqueTroopDescriptor troopSeed, EquipmentBattlePatchState? __state) {
            if (__state == null) {
                return;
            }
            BattleHandlerChoice choice = EquipmentBattleRouter.Route(
                out EquipmentBattleCampaignBehavior? legacy, out IndividualBattleCoordinator? battle);
            if (choice == BattleHandlerChoice.Legacy && legacy != null) {
                legacy.AfterCasualty(__instance, troopSeed, true, __state.Slot);
            }
            else if (choice == BattleHandlerChoice.FirstChain && battle != null) {
                battle.AfterCasualty(__instance, troopSeed, true);
            }
        }

        /// <summary>Prevents automatic loot delivery after partially completed native casualty processing.</summary>
        private static Exception? Finalizer(Exception? __exception, EquipmentBattlePatchState? __state) {
            if (__state != null) {
                __state.NativeCasualtyFailed(__exception);
            }
            return __exception;
        }
    }

    /// <summary>Records wounds without releasing the living soldier's sword.</summary>
    [HarmonyPatch(typeof(MapEventParty), nameof(MapEventParty.OnTroopWounded))]
    internal static class EquipmentBattleWoundedPatch {
        /// <summary>Skips only an already applied wound of the same tracked individual.</summary>
        private static bool Prefix(MapEventParty __instance, UniqueTroopDescriptor troopSeed, out EquipmentBattlePatchState? __state) {
            __state = null;
            BattleHandlerChoice choice = EquipmentBattleRouter.Route(
                out EquipmentBattleCampaignBehavior? legacy, out IndividualBattleCoordinator? battle);
            if (choice == BattleHandlerChoice.Legacy && legacy != null) {
                __state = new EquipmentBattlePatchState();
                return legacy.BeforeCasualty(__instance, troopSeed, false, out __state.Slot);
            }
            if (choice == BattleHandlerChoice.FirstChain && battle != null) {
                __state = new EquipmentBattlePatchState();
                bool accepted = battle.BeforeCasualty(__instance, troopSeed, false);
                __state.FirstChainAccepted = true;
                return accepted;
            }
            return true;
        }

        /// <summary>Checks the native result before recording personal ownership.</summary>
        private static void Postfix(MapEventParty __instance, UniqueTroopDescriptor troopSeed, EquipmentBattlePatchState? __state) {
            if (__state == null) {
                return;
            }
            BattleHandlerChoice choice = EquipmentBattleRouter.Route(
                out EquipmentBattleCampaignBehavior? legacy, out IndividualBattleCoordinator? battle);
            if (choice == BattleHandlerChoice.Legacy && legacy != null) {
                legacy.AfterCasualty(__instance, troopSeed, false, __state.Slot);
            }
            else if (choice == BattleHandlerChoice.FirstChain && battle != null) {
                battle.AfterCasualty(__instance, troopSeed, false);
            }
        }

        /// <summary>Leaves native exceptions visible and prevents a later automatic return of uncertain equipment.</summary>
        private static Exception? Finalizer(Exception? __exception, EquipmentBattlePatchState? __state) {
            if (__state != null) {
                __state.NativeCasualtyFailed(__exception);
            }
            return __exception;
        }
    }

    /// <summary>Diagnoses unsupported routing before it can silently invalidate personal ownership.</summary>
    [HarmonyPatch(typeof(MapEventParty), nameof(MapEventParty.OnTroopRouted))]
    internal static class EquipmentBattleRoutedPatch {
        /// <summary>Leaves native routing unchanged but blocks further personal transfers and cleanup.</summary>
        private static void Prefix(MapEventParty __instance, UniqueTroopDescriptor troopSeed) {
            BattleHandlerChoice choice = EquipmentBattleRouter.Route(
                out _, out IndividualBattleCoordinator? battle);
            if (choice == BattleHandlerChoice.FirstChain && battle != null) {
                battle.BeforeRoute(__instance, troopSeed);
            }
        }
    }

    /// <summary>Refuses the tracked personal battle when the encounter shape is unsupported.</summary>
    /// <remarks>
    /// Plan §12.1: the decision runs in the attack condition and again right before the attack
    /// consequence, because the composition can change between showing the option and clicking
    /// it. The patch never enables a previously disabled vanilla option.
    /// </remarks>
    [HarmonyPatch(typeof(Helpers.MenuHelper), nameof(Helpers.MenuHelper.EncounterAttackCondition))]
    internal static class EquipmentBattleEncounterConditionPatch {
        /// <summary>Blocks an unsupported tracked encounter before the native condition runs.</summary>
        private static bool Prefix(ref bool __result) {
            BattleHandlerChoice choice = EquipmentBattleRouter.Route(out _, out IndividualBattleCoordinator? battle);
            if (choice != BattleHandlerChoice.FirstChain || battle == null) {
                return true;
            }
            if (battle.CheckEncounter(MapEvent.PlayerMapEvent)) {
                return true;
            }
            __result = false;
            return false;
        }
    }

    /// <summary>Re-checks the tracked battle decision right before the attack consequence starts the mission.</summary>
    [HarmonyPatch(typeof(Helpers.MenuHelper), nameof(Helpers.MenuHelper.EncounterAttackConsequence))]
    internal static class EquipmentBattleEncounterConsequencePatch {
        /// <summary>Refuses the attack when the composition changed into an unsupported shape.</summary>
        private static bool Prefix() {
            BattleHandlerChoice choice = EquipmentBattleRouter.Route(out _, out IndividualBattleCoordinator? battle);
            if (choice != BattleHandlerChoice.FirstChain || battle == null) {
                return true;
            }
            return battle.CheckEncounter(MapEvent.PlayerMapEvent);
        }
    }

    /// <summary>Prevents template items or template-value gold being generated from tracked casualties.</summary>
    [HarmonyPatch(typeof(MapEvent), "LootCasualtyCharacter")]
    internal static class EquipmentBattleTemplateLootPatch {
        /// <summary>Scopes exclusion to the exact event, owning party, and fully tracked troop type.</summary>
        private static bool Prefix(MapEvent __instance, CharacterObject casualtyCharacter, MapEventParty defeatedParty) {
            BattleHandlerChoice choice = EquipmentBattleRouter.Route(
                out EquipmentBattleCampaignBehavior? legacy, out IndividualBattleCoordinator? battle);
            if (choice == BattleHandlerChoice.Legacy && legacy != null) {
                return !legacy.SuppressTemplateLoot(__instance, defeatedParty, casualtyCharacter);
            }
            if (choice == BattleHandlerChoice.FirstChain && battle != null) {
                return !battle.SuppressTemplateLoot(__instance, defeatedParty, casualtyCharacter);
            }
            return true;
        }
    }

    /// <summary>Stops native template loot generation for the shared dead pool battle.</summary>
    /// <remarks>
    /// The legacy mod collects all equipment from dead soldiers into a shared pool and delivers it
    /// through SettleBattle; the first-chain path never replaces the native batch loot, so this
    /// hook stays a legacy-only suppression.
    /// </remarks>
    [HarmonyPatch(typeof(MapEvent), "LootDefeatedPartyCasualties")]
    internal static class EquipmentBattleNativeLootPatch {
        /// <summary>Skips native template loot generation for the mod's shared pool battle.</summary>
        private static bool Prefix(MapEvent __instance) {
            BattleHandlerChoice choice = EquipmentBattleRouter.Route(
                out EquipmentBattleCampaignBehavior? legacy, out _);
            if (choice == BattleHandlerChoice.Legacy && legacy != null) {
                return !legacy.ShouldSuppressNativeLoot(__instance);
            }
            return true;
        }
    }

    /// <summary>Delivers both winning-side and losing-side tracked deaths before native capture changes ownership.</summary>
    [HarmonyPatch(typeof(MapEvent), "CalculateAndCommitMapEventResults")]
    internal static class EquipmentBattleResultPatch {
        /// <summary>Uses the resolved winner rather than assuming that loot belongs to the player.</summary>
        private static void Prefix(MapEvent __instance) {
            BattleHandlerChoice choice = EquipmentBattleRouter.Route(
                out EquipmentBattleCampaignBehavior? legacy, out IndividualBattleCoordinator? battle);
            if (choice == BattleHandlerChoice.Legacy && legacy != null) {
                legacy.SettleBattle(__instance);
            }
            else if (choice == BattleHandlerChoice.FirstChain && battle != null) {
                battle.SettleBattle(__instance);
            }
        }
    }

    /// <summary>Excludes already accounted tracked bodies from a new wreckage's copied loot sources.</summary>
    [HarmonyPatch(typeof(BattleWreckage), MethodType.Constructor,
        new[] { typeof(MapEvent), typeof(BattleWreckage.WreckageType), typeof(CampaignTime) })]
    internal static class EquipmentBattleWreckagePatch {
        /// <summary>Never removes actual casualties or globally filters a troop type in unrelated battles.</summary>
        private static void Postfix(BattleWreckage __instance, MapEvent mapEvent) {
            BattleHandlerChoice choice = EquipmentBattleRouter.Route(
                out EquipmentBattleCampaignBehavior? legacy, out IndividualBattleCoordinator? battle);
            if (choice == BattleHandlerChoice.Legacy && legacy != null) {
                legacy.FilterWreckage(__instance, mapEvent);
            }
            else if (choice == BattleHandlerChoice.FirstChain && battle != null) {
                battle.FilterWreckage(__instance, mapEvent);
            }
        }
    }
}