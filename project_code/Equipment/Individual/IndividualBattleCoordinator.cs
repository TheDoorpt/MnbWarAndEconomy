using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.BattleWreckages;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using GameEquipment = TaleWorlds.Core.Equipment;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>Runs the first-chain personal-kit battle path selected by the shared patch router.</summary>
    /// <remarks>
    /// Plan §12: one decision per encounter, bindings before the first spawn, kits built from
    /// saved slots only, once-only casualties and per-slot loot fates, and an explicit fault
    /// instead of a silent fallback. The coordinator is runtime state; a save mid-battle faults
    /// through the registry's pending marker instead of resuming.
    /// </remarks>
    public sealed class IndividualBattleCoordinator : CampaignBehaviorBase {
        private MapEvent? _battle;
        private IndividualBattleCasualtyLedger _ledger = new();
        private readonly Dictionary<int, Agent> _agents = new();
        private readonly Dictionary<string, int> _deadCounts = new();
        private readonly Dictionary<string, int> _woundedCounts = new();
        private bool _prepared;

        /// <summary>Resolves the current campaign coordinator without keeping stale references.</summary>
        /// <returns>The coordinator, or null outside a campaign.</returns>
        internal static IndividualBattleCoordinator? Current() {
            Campaign? campaign = Campaign.Current;
            return campaign != null ? campaign.GetCampaignBehavior<IndividualBattleCoordinator>() : null;
        }

        /// <summary>Resolves the current campaign registry behavior.</summary>
        /// <returns>The registry behavior, or null outside a campaign.</returns>
        internal static IndividualEquipmentCampaignBehavior? Registry() {
            Campaign? campaign = Campaign.Current;
            return campaign != null ? campaign.GetCampaignBehavior<IndividualEquipmentCampaignBehavior>() : null;
        }

        /// <summary>Registers the post-battle reconciliation listener.</summary>
        public override void RegisterEvents() {
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
        }

        /// <summary>Persists nothing: the battle bindings are runtime state by design.</summary>
        /// <param name="dataStore">The engine data store; ignored on both directions.</param>
        public override void SyncData(IDataStore dataStore) {
            // Runtime only: a load during an unfinished battle faults through the registry marker.
        }

        /// <summary>Checks the encounter gate before the attack option or consequence runs.</summary>
        /// <param name="battle">The player map event about to become a battle, or null.</param>
        /// <returns>True when the encounter may proceed on the vanilla or prepared path.</returns>
        /// <remarks>
        /// Plan §12.1: an unsupported tracked encounter refuses with a visible reason while the
        /// registry still can; this never enables a previously disabled vanilla option.
        /// </remarks>
        internal bool CheckEncounter(MapEvent? battle) {
            IndividualEquipmentCampaignBehavior? registry = Registry();
            if (battle == null || registry == null || !registry.HasCommitment) {
                return true;
            }
            (IndividualBattleSupportResult result, string reason) = IndividualBattleSupport.Decide(FactsFor(battle));
            if (result != IndividualBattleSupportResult.Refuse) {
                return true;
            }
            InformationManager.DisplayMessage(new InformationMessage("WarAndEconomy battle refused: " + reason));
            return false;
        }

        /// <summary>Prepares the bindings for a supported personal field battle.</summary>
        /// <param name="battle">The battle whose side mission is being prepared.</param>
        /// <remarks>
        /// A refusal here faults the registry and leaves the battle on the vanilla path; the
        /// encounter gate is the primary refusal point, this is the final backstop.
        /// </remarks>
        internal void PrepareBattle(MapEvent battle) {
            IndividualEquipmentCampaignBehavior? registry = Registry();
            if (battle == null || registry == null || registry.HasFault || !registry.IsProfileActive) {
                return;
            }
            MobileParty? mainParty = MobileParty.MainParty;
            PartyBase? owner = mainParty?.Party;
            IndividualBattleFacts facts = FactsFor(battle);
            if (!facts.HasTrackedParticipants) {
                return;
            }
            if (owner == null || owner.MapEvent != battle) {
                registry.NoteBattleFault("BattleUnprepared: tracked troops fight while the main party is absent.");
                return;
            }
            (IndividualBattleSupportResult decision, string reason) = IndividualBattleSupport.Decide(facts);
            if (decision == IndividualBattleSupportResult.Refuse) {
                registry.NoteBattleFault("BattleRefused: " + reason);
                return;
            }
            MapEventSide? playerSide = battle.GetMapEventSide(battle.PlayerSide);
            MapEventParty? ownerBattleParty = playerSide.Parties.FirstOrDefault(entry => entry.Party == owner);
            if (ownerBattleParty == null) {
                registry.NoteBattleFault("BattleUnprepared: the main party is absent from the player battle side.");
                return;
            }
            if (ReconcileRoster(registry, owner, out string reconcileError)) {
                // Recovery synced; rebuild the facts after the state transitions.
                facts = FactsFor(battle);
            }
            else {
                registry.NoteBattleFault("BattleAmbiguous: " + reconcileError);
                return;
            }
            var bindingSoldiers = new List<BindingSoldierCandidate>();
            foreach (IndividualSoldierRecord record in registry.Records) {
                if (record.State == IndividualSoldierState.Healthy && IsTrackedTroopId(record.TroopId)) {
                    bindingSoldiers.Add(new BindingSoldierCandidate(record.SoldierId, record.TroopId));
                }
            }
            var bindingDescriptors = new List<BindingDescriptorCandidate>();
            foreach (FlattenedTroopRosterElement entry in ownerBattleParty.Troops) {
                CharacterObject? troop = entry.Troop;
                if (troop != null && IsTrackedTroopId(troop.StringId) && !entry.IsKilled && !entry.IsWounded
                    && !entry.IsRouted) {
                    bindingDescriptors.Add(new BindingDescriptorCandidate(entry.Descriptor.UniqueSeed,
                        troop.StringId));
                }
            }
            // The registry may hold phantom records after departures, so the router binds within
            // each tracked troop type and caps the candidates by the live battle descriptors
            // (2026-12-22 in-game run: 22 flat records against 8 battle descriptors refused the
            // whole battle and every agent spawned with the vanilla party template).
            if (!IndividualBattleBindingRouter.TryBind(bindingSoldiers, bindingDescriptors,
                CountWoundedOfTracked(ownerBattleParty), _prepared, _ledger.Bindings,
                out IReadOnlyList<IndividualBinding> bindings, out string bindError)) {
                registry.NoteBattleFault("BattleBinding: " + bindError);
                return;
            }
            try {
                _ledger.Bind(bindings);
            }
            catch (ArgumentException exception) {
                registry.NoteBattleFault("BattleBinding: " + exception.Message);
                return;
            }
            _battle = battle;
            _prepared = true;
            registry.SetBattlePending(true);
        }

        /// <summary>Supplies the personal kit at the common agent creation boundary.</summary>
        /// <param name="mission">The mission spawning the agent.</param>
        /// <param name="data">The engine agent build data.</param>
        /// <param name="equipment">The spawn equipment slot, replaced by the personal kit.</param>
        /// <param name="banner">The formation banner item slot.</param>
        /// <param name="result">The native result slot, used for a duplicate spawn skip.</param>
        /// <returns>False only when a duplicate spawn of an already spawned soldier is skipped.</returns>
        internal bool BeforeSpawn(Mission mission, AgentBuildData data, ref GameEquipment? equipment,
            ref ItemObject? banner, ref Agent? result) {
            IndividualEquipmentCampaignBehavior? registry = Registry();
            if (mission == null || data == null || registry == null || registry.HasFault || !_prepared
                || data.AgentOrigin is not PartyGroupAgentOrigin origin) {
                return true;
            }
            PartyBase? originParty = origin.Party;
            if (originParty == null || originParty != MobileParty.MainParty?.Party) {
                return true;
            }
            int soldierId = _ledger.SoldierIdForSeed(origin.TroopDesc.UniqueSeed);
            if (soldierId == 0) {
                return true;
            }
            if (_agents.TryGetValue(soldierId, out Agent? existing) && existing != null) {
                result = existing;
                return false;
            }
            IndividualSoldierRecord? record = FindRecord(registry, soldierId);
            if (record == null) {
                registry.NoteBattleFault("SpawnUnbound: soldier " + soldierId + " has no registry record.");
                return true;
            }
            if (data.AgentNoWeapons || data.AgentCivilianEquipment || data.AgentBannerItem != null
                || data.AgentOverridenSpawnMissionEquipment != null) {
                registry.NoteBattleFault("SpawnScene: " + IndividualBattleKit.CheckSceneSupport(
                    data.AgentNoWeapons, data.AgentCivilianEquipment, data.AgentBannerItem != null,
                    data.AgentOverridenSpawnMissionEquipment != null, false));
                return true;
            }
            if (!_ledger.ReserveSpawn(soldierId)) {
                registry.NoteBattleFault("SpawnReserve: the spawn of soldier " + soldierId + " is not reservable.");
                return true;
            }
            GameEquipment selected = mission.DecideAgentSpawnEquipment(data, out ItemObject selectedBanner);
            if (selected[EquipmentIndex.Horse].Item != null || selectedBanner != null) {
                _ledger.CancelSpawn(soldierId);
                registry.NoteBattleFault("SpawnScene: "
                    + IndividualBattleKit.CheckSceneSupport(false, false, selectedBanner != null, false, true));
                return true;
            }
            var kitSlots = new List<IndividualKitSlot>();
            if (record.Slots != null) {
                foreach (PersonalEquipmentSlot slot in record.Slots) {
                    kitSlots.Add(new IndividualKitSlot(slot.SlotIndex, slot.ItemId, slot.ModifierId, slot.Element));
                }
            }
            if (kitSlots.Count == 0) {
                // An empty recruit keeps the vanilla template equipment; no personal kit exists.
                return true;
            }
            string slotReason = IndividualBattleKit.CheckSlots(kitSlots);
            if (slotReason.Length > 0) {
                _ledger.CancelSpawn(soldierId);
                registry.NoteBattleFault("SpawnKit: soldier " + soldierId + ": " + slotReason);
                return true;
            }
            equipment = IndividualBattleKit.BuildKit(kitSlots);
            banner = selectedBanner;
            return true;
        }

        /// <summary>Confirms the spawned agent, captures its actual kit, and releases failed reservations.</summary>
        /// <param name="data">The engine agent build data of the spawn call.</param>
        /// <param name="agent">The agent the engine created, or null on failure.</param>
        internal void AfterSpawn(AgentBuildData data, Agent? agent) {
            IndividualEquipmentCampaignBehavior? registry = Registry();
            if (registry == null || !_prepared || data?.AgentOrigin is not PartyGroupAgentOrigin origin) {
                return;
            }
            int soldierId = _ledger.SoldierIdForSeed(origin.TroopDesc.UniqueSeed);
            if (soldierId == 0) {
                return;
            }
            IndividualSoldierRecord? record = FindRecord(registry, soldierId);
            bool hasKit = record != null && record.Slots != null && record.Slots.Count > 0;
            if (agent == null) {
                _ledger.CancelSpawn(soldierId);
                registry.NoteBattleFault("SpawnFailed: the engine created no agent for soldier " + soldierId + ".");
                return;
            }
            if (hasKit) {
                var kitSlots = new List<IndividualKitSlot>();
                if (record != null && record.Slots != null) {
                    foreach (PersonalEquipmentSlot slot in record.Slots) {
                        kitSlots.Add(new IndividualKitSlot(slot.SlotIndex, slot.ItemId, slot.ModifierId, slot.Element));
                    }
                }
                if (!IndividualBattleKit.VerifyAgentEquipment(agent.SpawnEquipment, kitSlots)) {
                    _ledger.CancelSpawn(soldierId);
                    registry.NoteBattleFault("SpawnVerify: the agent of soldier " + soldierId
                        + " does not carry the exact personal kit.");
                    return;
                }
                var captured = new List<IndividualCapturedSlot>();
                GameEquipment? actual = agent.SpawnEquipment;
                if (actual != null) {
                    for (int index = 0; index < (int)EquipmentIndex.NumEquipmentSetSlots; index++) {
                        if (actual[index].Item != null) {
                            captured.Add(new IndividualCapturedSlot(soldierId, index, actual[index]));
                        }
                    }
                }
                try {
                    _ledger.CaptureEquipment(soldierId, captured);
                }
                catch (ArgumentException exception) {
                    registry.NoteBattleFault("SpawnCapture: soldier " + soldierId + ": " + exception.Message);
                    return;
                }
            }
            if (_ledger.ConfirmSpawn(soldierId)) {
                _agents[soldierId] = agent;
            }
        }

        /// <summary>Rejects duplicate native casualty application and validates tracked origins before a new loss.</summary>
        /// <param name="party">The battle party applying the casualty.</param>
        /// <param name="seed">The troop descriptor of the casualty.</param>
        /// <param name="killed">Whether the native result is a death.</param>
        /// <returns>False only when a duplicate casualty of a tracked soldier is skipped.</returns>
        internal bool BeforeCasualty(MapEventParty party, UniqueTroopDescriptor seed, bool killed) {
            IndividualEquipmentCampaignBehavior? registry = Registry();
            if (party == null || registry == null || registry.HasFault || !_prepared) {
                return true;
            }
            PartyBase? owner = MobileParty.MainParty?.Party;
            if (party.Party != owner) {
                return true;
            }
            int soldierId = _ledger.SoldierIdForSeed(seed.UniqueSeed);
            if (soldierId == 0) {
                return true;
            }
            if (_ledger.Settled) {
                registry.NoteBattleFault("CasualtyAfterSettlement: a tracked casualty arrived after the battle settled.");
                return true;
            }
            if (!_ledger.CanRecordCasualty(soldierId, killed, out bool duplicate)) {
                if (duplicate) {
                    return false;
                }
                registry.NoteBattleFault("CasualtyInconsistent: soldier " + soldierId
                    + " casualty does not match a confirmed spawn.");
                return true;
            }
            if (party.GetTroopState(seed) != RosterTroopState.Active) {
                registry.NoteBattleFault("CasualtyState: a new casualty did not start from an active soldier.");
                return false;
            }
            return true;
        }

        /// <summary>Records a native casualty exactly once and moves the record state accordingly.</summary>
        /// <param name="party">The battle party that applied the casualty.</param>
        /// <param name="seed">The troop descriptor of the casualty.</param>
        /// <param name="killed">Whether the native result is a death.</param>
        internal void AfterCasualty(MapEventParty party, UniqueTroopDescriptor seed, bool killed) {
            IndividualEquipmentCampaignBehavior? registry = Registry();
            if (registry == null || !_prepared) {
                return;
            }
            int soldierId = _ledger.SoldierIdForSeed(seed.UniqueSeed);
            if (soldierId == 0) {
                return;
            }
            RosterTroopState expected = killed ? RosterTroopState.Killed : RosterTroopState.WoundedInThisBattle;
            if (party.GetTroopState(seed) != expected || !_ledger.RecordCasualty(soldierId, killed)) {
                registry.NoteBattleFault("CasualtyResult: the native casualty state did not match the tracked result.");
                return;
            }
            CharacterObject? troop = party.GetTroop(seed);
            if (troop != null) {
                if (killed) {
                    _deadCounts[troop.StringId] = _deadCounts.TryGetValue(troop.StringId, out int prior) ? prior + 1 : 1;
                }
                else {
                    _woundedCounts[troop.StringId] = _woundedCounts.TryGetValue(troop.StringId, out int prior) ? prior + 1 : 1;
                }
            }
            try {
                registry.ApplyBattleOutcome(soldierId,
                    killed ? IndividualSoldierState.DeadPendingLoot : IndividualSoldierState.Wounded, false);
            }
            catch (InvalidOperationException exception) {
                registry.NoteBattleFault("CasualtyRegistry: " + exception.Message);
            }
        }

        /// <summary>Diagnoses routing instead of treating it as death, healing, or an inventory return.</summary>
        /// <param name="party">The battle party routing the troop.</param>
        /// <param name="seed">The troop descriptor being routed.</param>
        internal void BeforeRoute(MapEventParty party, UniqueTroopDescriptor seed) {
            IndividualEquipmentCampaignBehavior? registry = Registry();
            if (registry == null || registry.HasFault || !_prepared || party == null) {
                return;
            }
            PartyBase? owner = MobileParty.MainParty?.Party;
            if (party.Party == owner && _ledger.SoldierIdForSeed(seed.UniqueSeed) != 0) {
                registry.NoteBattleFault("Routed: routing and retreat are outside the first-chain battle support. "
                    + "Load the original test save.");
            }
        }

        /// <summary>Suppresses template loot only for casualties of the fully tracked owning party.</summary>
        /// <param name="battle">The battle generating loot.</param>
        /// <param name="defeated">The defeated party whose casualties are looted.</param>
        /// <param name="casualty">The casualty troop type.</param>
        /// <returns>True when the native template loot of this casualty family must not generate.</returns>
        internal bool SuppressTemplateLoot(MapEvent battle, MapEventParty defeated, CharacterObject casualty) {
            IndividualEquipmentCampaignBehavior? registry = Registry();
            if (registry == null || !_prepared || battle != _battle || defeated == null || casualty == null) {
                return false;
            }
            PartyBase? owner = MobileParty.MainParty?.Party;
            if (defeated.Party != owner || !IsTrackedTroopId(casualty.StringId)) {
                return false;
            }
            int dead = _deadCounts.TryGetValue(casualty.StringId, out int deadCount) ? deadCount : 0;
            int nativeDead = CountOf(defeated.DiedInBattle, casualty);
            return dead == nativeDead && nativeDead > 0;
        }

        /// <summary>Settles the battle loot before native capture changes ownership.</summary>
        /// <param name="battle">The battle whose results are being committed.</param>
        internal void SettleBattle(MapEvent battle) {
            IndividualEquipmentCampaignBehavior? registry = Registry();
            if (registry == null || !_prepared || battle != _battle) {
                return;
            }
            if (_ledger.Settled) {
                return;
            }
            if (!battle.HasWinner || battle.EndedByRetreat) {
                registry.NoteBattleFault("Settlement: no supported final winner exists; no personal loot was delivered.");
                return;
            }
            PartyBase? owner = MobileParty.MainParty?.Party;
            MapEventSide winnerSide = battle.GetMapEventSide(battle.WinningSide);
            if (winnerSide.Parties.Count != 1) {
                registry.NoteBattleFault("Settlement: the winning side is no longer a single party.");
                return;
            }
            MapEventParty winner = winnerSide.Parties[0];
            bool playerWon = owner != null && winner.Party == owner;
            ItemRoster? recipient = winner.RosterToReceiveLootItems;
            IReadOnlyList<IndividualCapturedSlot> pool = _ledger.PendingLoot();
            if (pool.Count > 0) {
                if (recipient == null) {
                    registry.NoteBattleFault("Settlement: the winning party's loot inventory is unavailable.");
                    return;
                }
                var candidates = new List<LootCandidate>(pool.Count);
                for (int index = 0; index < pool.Count; index++) {
                    ItemObject? item = pool[index].Element.Item;
                    candidates.Add(new LootCandidate(index, item != null ? item.Value : 0));
                }
                int share = playerWon ? EquipmentBattleLootSelection.SurvivorSharePercent(LivingOfWinningSide(battle)) : 100;
                LootSelection selection = EquipmentBattleLootSelection.Select(candidates, share);
                var delivered = new HashSet<int>(selection.Selected);
                foreach (int index in selection.Selected) {
                    EquipmentElement element = pool[index].Element;
                    int before = CountOf(recipient, element);
                    recipient.AddToCounts(element, 1);
                    if (CountOf(recipient, element) != before + 1) {
                        registry.NoteBattleFault("Settlement: the loot inventory did not take one item of the batch; "
                            + "ownership is uncertain. Load the original test save.");
                        return;
                    }
                }
                for (int index = 0; index < pool.Count; index++) {
                    bool ok = delivered.Contains(index)
                        ? _ledger.MarkDelivered(pool[index].SoldierId, pool[index].SlotIndex)
                        : _ledger.MarkDiscarded(pool[index].SoldierId, pool[index].SlotIndex);
                    if (!ok) {
                        registry.NoteBattleFault("Settlement: a slot fate could not be committed.");
                        return;
                    }
                }
            }
            foreach (IndividualBinding binding in _ledger.Bindings) {
                IndividualCasualtyKind? casualty = _ledger.Casualty(binding.SoldierId);
                if (casualty != IndividualCasualtyKind.Killed) {
                    continue;
                }
                bool anyDelivered = _ledger.HasFate(binding.SoldierId, IndividualSlotFate.Delivered);
                try {
                    registry.ApplyBattleOutcome(binding.SoldierId,
                        anyDelivered ? IndividualSoldierState.Transferred : IndividualSoldierState.Discarded, true);
                }
                catch (InvalidOperationException exception) {
                    registry.NoteBattleFault("Settlement: " + exception.Message);
                }
            }
            if (!_ledger.Settle()) {
                registry.NoteBattleFault("Settlement: some captured slots have no accounted fate.");
                return;
            }
            registry.SetBattlePending(false);
        }

        /// <summary>Excludes accounted tracked bodies from copied wreckage sources, never from real rosters.</summary>
        /// <param name="wreckage">The wreckage whose private roster copies are filtered.</param>
        /// <param name="battle">The battle the wreckage was built from.</param>
        internal void FilterWreckage(BattleWreckage wreckage, MapEvent battle) {
            IndividualEquipmentCampaignBehavior? registry = Registry();
            if (wreckage == null || registry == null || battle != _battle || !_ledger.Settled) {
                return;
            }
            if (!RemoveType(wreckage.AttackerDiedInBattle) || !RemoveType(wreckage.DefenderDiedInBattle)
                || !RemoveWounded(wreckage.AttackerWoundedInBattle) || !RemoveWounded(wreckage.DefenderWoundedInBattle)) {
                registry.NoteBattleFault("Wreckage: the copied casualty rosters did not contain the tracked counts.");
            }
        }

        /// <summary>Reports the runtime battle state without changing data.</summary>
        /// <returns>A multi-line read-only report.</returns>
        internal string Describe() {
            var text = new StringBuilder($"prepared={_prepared}; settled={_ledger.Settled}; "
                + $"bindings={_ledger.Bindings.Count}\n");
            foreach (IndividualBinding binding in _ledger.Bindings) {
                text.AppendLine($"soldier {binding.SoldierId}: seed={binding.DescriptorSeed} "
                    + $"spawn={_ledger.SpawnState(binding.SoldierId)} casualty={_ledger.Casualty(binding.SoldierId)}");
            }
            return text.ToString();
        }

        /// <summary>Removes the accounted dead of tracked types from one wreckage roster copy.</summary>
        private bool RemoveType(TroopRoster? copy) {
            return RemoveCounts(copy, _deadCounts);
        }

        /// <summary>Removes the accounted wounded of tracked types from one wreckage roster copy.</summary>
        private bool RemoveWounded(TroopRoster? copy) {
            return RemoveCounts(copy, _woundedCounts);
        }

        /// <summary>Subtracts the accounted per-type counts from one private wreckage copy.</summary>
        private static bool RemoveCounts(TroopRoster? copy, Dictionary<string, int> counts) {
            if (copy == null || counts.Count == 0) {
                return true;
            }
            foreach (KeyValuePair<string, int> entry in counts) {
                CharacterObject? troop = FindTroop(entry.Key);
                if (troop == null) {
                    continue;
                }
                int available = CountOf(copy, troop);
                if (available < entry.Value) {
                    return false;
                }
                if (entry.Value > 0) {
                    copy.AddToCounts(troop, -entry.Value);
                }
            }
            return true;
        }

        /// <summary>Reconciles the party roster with the records and syncs full recoveries.</summary>
        /// <param name="registry">The registry behavior owning the records.</param>
        /// <param name="owner">The main party.</param>
        /// <param name="error">The ambiguity reason, empty when the roster reconciles.</param>
        /// <returns>True when the roster reconciles and the state was synced.</returns>
        private static bool ReconcileRoster(IndividualEquipmentCampaignBehavior registry, PartyBase owner,
            out string error) {
            error = "";
            foreach (IndividualSoldierRecord record in registry.Records.ToList()) {
                if (!IsTrackedTroopId(record.TroopId)) {
                    continue;
                }
                CharacterObject? troop = FindTroop(record.TroopId);
                int total = troop != null ? CountOf(owner.MemberRoster, troop) : 0;
                int wounded = troop != null ? WoundedOf(owner.MemberRoster, troop) : 0;
                if (wounded == 0 && record.State == IndividualSoldierState.Wounded) {
                    try {
                        registry.ApplyBattleOutcome(record.SoldierId, IndividualSoldierState.Healthy, false);
                    }
                    catch (InvalidOperationException) {
                        error = "record " + record.SoldierId + " disappeared during recovery sync.";
                        return false;
                    }
                }
            }
            foreach (string troopId in new[] { FirstChainProfile.SourceTroopId, FirstChainProfile.TargetTroopId }) {
                CharacterObject? troop = FindTroop(troopId);
                if (troop == null) {
                    continue;
                }
                int total = CountOf(owner.MemberRoster, troop);
                int wounded = WoundedOf(owner.MemberRoster, troop);
                int healthyRecords = 0;
                int woundedRecords = 0;
                foreach (IndividualSoldierRecord record in registry.Records) {
                    if (!string.Equals(record.TroopId, troopId, StringComparison.Ordinal)) {
                        continue;
                    }
                    if (record.State == IndividualSoldierState.Healthy) {
                        healthyRecords++;
                    }
                    else if (record.State == IndividualSoldierState.Wounded) {
                        woundedRecords++;
                    }
                }
                // The registry keeps a historical record of every hired soldier and cannot observe
                // departures (desertion, dismissal, and death outside a battle remove the roster
                // stack without a per-record event), so it may hold phantom records that exceed the
                // live roster. Only a roster larger than the records is a true loss of control; a
                // record surplus is the known phantom limitation and must not block the battle
                // (2026-12-22 in-game run: 22 records vs a 5-strong roster raised BattleAmbiguous
                // and the whole battle outcome was dropped).
                if (total > healthyRecords + woundedRecords) {
                    error = "the roster of " + troopId + " (" + total + ") exceeds its records ("
                        + healthyRecords + " healthy, " + woundedRecords + " wounded).";
                    return false;
                }
                if (wounded > 0 && wounded != woundedRecords) {
                    error = "partial recovery of " + troopId + " is ambiguous; wait for full recovery.";
                    return false;
                }
            }
            return true;
        }

        /// <summary>Builds the plain battle facts for the support decision.</summary>
        private static IndividualBattleFacts FactsFor(MapEvent battle) {
            bool attackerTracked = HasTrackedInSide(battle.AttackerSide);
            bool defenderTracked = HasTrackedInSide(battle.DefenderSide);
            return new IndividualBattleFacts(
                battle.IsFieldBattle,
                battle.IsNavalMapEvent,
                battle.IsPlayerMapEvent,
                battle.PlayerSide == BattleSideEnum.Attacker || battle.PlayerSide == BattleSideEnum.Defender,
                MobileParty.MainParty?.Party?.MapEvent == battle,
                false,
                battle.AttackerSide.Parties.Count,
                battle.DefenderSide.Parties.Count,
                attackerTracked || defenderTracked,
                false);
        }

        /// <summary>Checks whether any party of one side holds a tracked troop type.</summary>
        private static bool HasTrackedInSide(MapEventSide side) {
            foreach (MapEventParty party in side.Parties) {
                foreach (FlattenedTroopRosterElement entry in party.Troops) {
                    CharacterObject? troop = entry.Troop;
                    if (troop != null && IsTrackedTroopId(troop.StringId)) {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>Counts the wounded tracked entries of one battle party roster.</summary>
        private static int CountWoundedOfTracked(MapEventParty party) {
            int count = 0;
            foreach (FlattenedTroopRosterElement entry in party.Troops) {
                CharacterObject? troop = entry.Troop;
                if (troop != null && IsTrackedTroopId(troop.StringId) && entry.IsWounded) {
                    count++;
                }
            }
            return count;
        }

        /// <summary>Sums the living fighters of the winning side for the survivor share.</summary>
        private static long LivingOfWinningSide(MapEvent battle) {
            long living = 0;
            foreach (MapEventParty party in battle.GetMapEventSide(battle.WinningSide).Parties) {
                living += party.Party.MemberRoster.TotalManCount;
            }
            return living;
        }

        /// <summary>Reconciles the post-battle rosters with the record states.</summary>
        private void OnMapEventEnded(MapEvent battle) {
            IndividualEquipmentCampaignBehavior? registry = Registry();
            if (registry == null || battle != _battle) {
                return;
            }
            if (!_ledger.Settled) {
                registry.NoteBattleFault("BattleEnded: the battle ended without a settled personal loot result. "
                    + "Load the original test save.");
            }
            PartyBase? owner = MobileParty.MainParty?.Party;
            if (owner != null) {
                foreach (string troopId in new[] { FirstChainProfile.SourceTroopId, FirstChainProfile.TargetTroopId }) {
                    CharacterObject? troop = FindTroop(troopId);
                    if (troop == null) {
                        continue;
                    }
                    int total = CountOf(owner.MemberRoster, troop);
                    int expected = 0;
                    foreach (IndividualSoldierRecord record in registry.Records) {
                        if (string.Equals(record.TroopId, troopId, StringComparison.Ordinal)
                            && (record.State == IndividualSoldierState.Healthy
                                || record.State == IndividualSoldierState.Wounded)) {
                            expected++;
                        }
                    }
                    // The registry keeps a historical record of every hired soldier and cannot
                    // observe departures, so it may hold phantom records exceeding the live roster;
                    // only a roster larger than the records is a true loss of control. A record
                    // surplus is the known phantom limitation and must not fault the settlement.
                    if (total > expected) {
                        registry.NoteBattleFault("BattleEnded: post-battle ownership of " + troopId + " changed "
                            + "(roster " + total + ", records " + expected + "). Captivity and transfers are "
                            + "unsupported. Load the original test save.");
                    }
                }
            }
            _battle = null;
            _prepared = false;
            _ledger = new IndividualBattleCasualtyLedger();
            _agents.Clear();
            _deadCounts.Clear();
            _woundedCounts.Clear();
            registry.SetBattlePending(false);
        }

        /// <summary>Checks whether one troop string ID belongs to the tracked test branch.</summary>
        /// <param name="troopId">The troop string ID, or null.</param>
        /// <returns>True for the source and target troops of the first chain.</returns>
        internal static bool IsTrackedTroopId(string? troopId) {
            return TroopUpgradeBypassRules.IsTrackedTroop(troopId);
        }

        /// <summary>Reads one record by its persistent ID.</summary>
        private static IndividualSoldierRecord? FindRecord(IndividualEquipmentCampaignBehavior registry, int soldierId) {
            foreach (IndividualSoldierRecord record in registry.Records) {
                if (record.SoldierId == soldierId) {
                    return record;
                }
            }
            return null;
        }

        /// <summary>Finds one loaded troop by its stable string ID.</summary>
        private static CharacterObject? FindTroop(string troopId) {
            MBReadOnlyList<CharacterObject>? all = CharacterObject.All;
            if (all == null) {
                return null;
            }
            foreach (CharacterObject troop in all) {
                if (troop != null && string.Equals(troop.StringId, troopId, StringComparison.Ordinal)) {
                    return troop;
                }
            }
            return null;
        }

        /// <summary>Counts one troop type in a roster with a zero default.</summary>
        private static int CountOf(TroopRoster roster, CharacterObject troop) {
            int index = roster.FindIndexOfTroop(troop);
            return index >= 0 ? roster.GetElementNumber(index) : 0;
        }

        /// <summary>Counts one exact element stack in an item roster with a zero default.</summary>
        private static int CountOf(ItemRoster roster, EquipmentElement element) {
            return EquipmentPrototypeCampaignBehavior.Count(roster, element);
        }

        /// <summary>Counts the wounded of one troop type in a member roster.</summary>
        private static int WoundedOf(TroopRoster roster, CharacterObject troop) {
            int index = roster.FindIndexOfTroop(troop);
            return index >= 0 ? roster.GetElementWoundedNumber(index) : 0;
        }
    }
}