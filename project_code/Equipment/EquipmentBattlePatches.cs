using System;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.BattleWreckages;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using GameEquipment = TaleWorlds.Core.Equipment;

namespace WarAndEconomy.Equipment {
    /// <summary>Distinguishes an executed prefix from a prefix skipped by another Harmony patch.</summary>
    internal sealed class EquipmentBattlePatchState {
        internal int Slot = -1;

        /// <summary>Marks a native casualty exception as uncertain without suppressing the exception itself.</summary>
        internal void NativeCasualtyFailed(Exception? exception) {
            EquipmentBattleCampaignBehavior? behavior = EquipmentBattleCampaignBehavior.Current();
            if (Slot >= 0 && exception != null && behavior != null) {
                behavior.Fault("Native casualty processing failed: " + exception.Message);
            }
        }
    }

    /// <summary>Binds finalized battle rosters before origins are supplied to initial waves and reinforcements.</summary>
    [HarmonyPatch(typeof(MapEventSide), nameof(MapEventSide.MakeReadyForMission))]
    internal static class EquipmentBattleReadyPatch {
        /// <summary>Ignores unarmed campaigns and prepares only the owning party's supported event.</summary>
        private static void Postfix(MapEventSide __instance) {
            EquipmentBattleCampaignBehavior? behavior = EquipmentBattleCampaignBehavior.Current();
            if (behavior != null) {
                behavior.PrepareBattle(__instance.MapEvent);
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
            EquipmentBattleCampaignBehavior? behavior = EquipmentBattleCampaignBehavior.Current();
            if (behavior == null || !behavior.HasCommitment) {
                return true;
            }
            __state = new EquipmentBattlePatchState();
            return behavior.BeforeSpawn(__instance, agentBuildData,
                ref agentSpawnEquipment, ref formationBannerItem, ref __result, out __state.Slot);
        }

        /// <summary>Commits only actual agents with the exact selected sword.</summary>
        private static void Postfix(Mission __instance, AgentBuildData agentBuildData,
            Agent? __result, EquipmentBattlePatchState? __state) {
            EquipmentBattleCampaignBehavior? behavior = EquipmentBattleCampaignBehavior.Current();
            if (behavior != null && __state != null) {
                behavior.AfterSpawn(__state.Slot, __result);
                behavior.CaptureSpawn(__instance, agentBuildData, __result);
            }
        }

        /// <summary>Leaves native exceptions visible and never claims a partially built agent was safely removed.</summary>
        private static Exception? Finalizer(Exception? __exception, EquipmentBattlePatchState? __state) {
            EquipmentBattleCampaignBehavior? behavior = EquipmentBattleCampaignBehavior.Current();
            if (__exception != null && behavior != null && __state != null) {
                behavior.SpawnFailed(__state.Slot, __exception);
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
            EquipmentBattleCampaignBehavior? behavior = EquipmentBattleCampaignBehavior.Current();
            if (behavior == null || !behavior.HasCommitment) {
                return true;
            }
            __state = new EquipmentBattlePatchState();
            return behavior.BeforeCasualty(__instance, troopSeed, true, out __state.Slot);
        }

        /// <summary>Synchronizes the registry only after the native death state is present.</summary>
        private static void Postfix(MapEventParty __instance, UniqueTroopDescriptor troopSeed, EquipmentBattlePatchState? __state) {
            EquipmentBattleCampaignBehavior? behavior = EquipmentBattleCampaignBehavior.Current();
            if (behavior != null && __state != null) {
                behavior.AfterCasualty(__instance, troopSeed, true, __state.Slot);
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
            EquipmentBattleCampaignBehavior? behavior = EquipmentBattleCampaignBehavior.Current();
            if (behavior == null || !behavior.HasCommitment) {
                return true;
            }
            __state = new EquipmentBattlePatchState();
            return behavior.BeforeCasualty(__instance, troopSeed, false, out __state.Slot);
        }

        /// <summary>Checks the native result before recording personal ownership.</summary>
        private static void Postfix(MapEventParty __instance, UniqueTroopDescriptor troopSeed, EquipmentBattlePatchState? __state) {
            EquipmentBattleCampaignBehavior? behavior = EquipmentBattleCampaignBehavior.Current();
            if (behavior != null && __state != null) {
                behavior.AfterCasualty(__instance, troopSeed, false, __state.Slot);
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
            EquipmentBattleCampaignBehavior? behavior = EquipmentBattleCampaignBehavior.Current();
            if (behavior != null) {
                behavior.BeforeRoute(__instance, troopSeed);
            }
        }
    }

    /// <summary>Prevents template items or template-value gold being generated from tracked casualties.</summary>
    [HarmonyPatch(typeof(MapEvent), "LootCasualtyCharacter")]
    internal static class EquipmentBattleTemplateLootPatch {
        /// <summary>Scopes exclusion to the exact event, owning party, and fully tracked troop type.</summary>
        private static bool Prefix(MapEvent __instance, CharacterObject casualtyCharacter, MapEventParty defeatedParty) {
            EquipmentBattleCampaignBehavior? behavior = EquipmentBattleCampaignBehavior.Current();
            return behavior == null || !behavior.SuppressTemplateLoot(__instance, defeatedParty, casualtyCharacter);
        }
    }

    /// <summary>Stops native template loot generation for the shared dead pool battle.</summary>
    /// <remarks>
    /// The mod collects all equipment from dead soldiers into a shared pool and delivers it
    /// through SettleBattle. Native LootDefeatedPartyCasualties would generate additional
    /// random template loot from the same corpses, causing double delivery. This patch
    /// suppresses the native method entirely for the committed battle.
    /// </remarks>
    [HarmonyPatch(typeof(MapEvent), "LootDefeatedPartyCasualties")]
    internal static class EquipmentBattleNativeLootPatch {
        /// <summary>Skips native template loot generation for the mod's shared pool battle.</summary>
        private static bool Prefix(MapEvent __instance) {
            EquipmentBattleCampaignBehavior? behavior = EquipmentBattleCampaignBehavior.Current();
            return behavior == null || !behavior.ShouldSuppressNativeLoot(__instance);
        }
    }

    /// <summary>Delivers both winning-side and losing-side tracked deaths before native capture changes ownership.</summary>
    [HarmonyPatch(typeof(MapEvent), "CalculateAndCommitMapEventResults")]
    internal static class EquipmentBattleResultPatch {
        /// <summary>Uses the resolved winner rather than assuming that loot belongs to the player.</summary>
        private static void Prefix(MapEvent __instance) {
            EquipmentBattleCampaignBehavior? behavior = EquipmentBattleCampaignBehavior.Current();
            if (behavior != null) {
                behavior.SettleBattle(__instance);
            }
        }
    }

    /// <summary>Excludes already accounted tracked bodies from a new wreckage's copied loot sources.</summary>
    [HarmonyPatch(typeof(BattleWreckage), MethodType.Constructor,
        new[] { typeof(MapEvent), typeof(BattleWreckage.WreckageType), typeof(CampaignTime) })]
    internal static class EquipmentBattleWreckagePatch {
        /// <summary>Never removes actual casualties or globally filters a troop type in unrelated battles.</summary>
        private static void Postfix(BattleWreckage __instance, MapEvent mapEvent) {
            EquipmentBattleCampaignBehavior? behavior = EquipmentBattleCampaignBehavior.Current();
            if (behavior != null) {
                behavior.FilterWreckage(__instance, mapEvent);
            }
        }
    }
}
