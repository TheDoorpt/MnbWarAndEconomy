using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.BattleWreckages;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using GameEquipment = TaleWorlds.Core.Equipment;

namespace WarAndEconomy.Equipment {
    /// <summary>Connects the two reserved swords to opt-in field battles and a survivors-based loot share.</summary>
    /// <remarks>This disposable-save prototype does not support allied parties, retreats, captivity, or simulated battles.</remarks>
    public sealed class EquipmentBattleCampaignBehavior : CampaignBehaviorBase {
        private int _schema = 2;
        private bool _enabled;
        private bool _committed;
        private PartyBase? _owner;
        private CharacterObject? _troop;
        private MapEvent? _battle;
        private string _fault = "";
        private readonly EquipmentBattleLedger _ledger = new();
        private readonly EquipmentBattleLootPool _lootPool = new();
        private bool _nativeLootReplaced;
        private readonly Agent?[] _agents = new Agent?[2];
        private readonly Queue<string> _trace = new();
        private Mission? _mission;

        internal bool HasCommitment => _enabled || _committed || !string.IsNullOrEmpty(_fault);
        internal bool HasFault => !string.IsNullOrEmpty(_fault);

        /// <summary>Resolves the current campaign behavior without keeping stale references across loads.</summary>
        internal static EquipmentBattleCampaignBehavior? Current() {
            Campaign? campaign = Campaign.Current;
            return campaign != null ? campaign.GetCampaignBehavior<EquipmentBattleCampaignBehavior>() : null;
        }

        /// <summary>Checks completion after the native result and wreckage event handlers have run.</summary>
        public override void RegisterEvents() {
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
        }

        /// <summary>Stores an independent save contract so preparation schema 1 remains compatible.</summary>
        public override void SyncData(IDataStore dataStore) {
            EquipmentBattleSnapshot snapshot = _ledger.Snapshot();
            int firstState = snapshot.FirstState, secondState = snapshot.SecondState;
            int firstSeed = snapshot.FirstSeed, secondSeed = snapshot.SecondSeed;
            int killed = snapshot.KilledMask, wounded = snapshot.WoundedMask;
            int lootShare = snapshot.LootShareMask;
            bool settled = snapshot.Settled;
            int found = 0;
            Sync(dataStore, "schema", ref _schema, ref found);
            Sync(dataStore, "enabled", ref _enabled, ref found);
            Sync(dataStore, "committed", ref _committed, ref found);
            Sync(dataStore, "owner", ref _owner, ref found);
            Sync(dataStore, "troop", ref _troop, ref found);
            Sync(dataStore, "battle", ref _battle, ref found);
            Sync(dataStore, "first_state", ref firstState, ref found);
            Sync(dataStore, "second_state", ref secondState, ref found);
            Sync(dataStore, "first_seed", ref firstSeed, ref found);
            Sync(dataStore, "second_seed", ref secondSeed, ref found);
            Sync(dataStore, "killed_mask", ref killed, ref found);
            Sync(dataStore, "wounded_mask", ref wounded, ref found);
            Sync(dataStore, "settled", ref settled, ref found);
            if (dataStore.SyncData("loot_share_mask", ref lootShare)
                || (dataStore.IsLoading && _schema == 1 && dataStore.SyncData("player_loot_mask", ref lootShare))) {
                found++;
            }
            if (!dataStore.IsLoading || _schema == 2) {
                Sync(dataStore, "native_loot_replaced", ref _nativeLootReplaced, ref found);
            }
            else {
                _nativeLootReplaced = false;
            }
            Sync(dataStore, "fault", ref _fault, ref found);
            if (dataStore.IsLoading) {
                _mission = null;
                Array.Clear(_agents, 0, 2);
                _trace.Clear();
                _lootPool.Clear();
                int expectedKeys = _schema == 1 ? 15 : 16;
                if ((found != 0 && found != expectedKeys) || (_schema != 1 && _schema != 2)
                    || !_ledger.Restore(new(firstState, secondState, firstSeed, secondSeed, killed, wounded, settled, lootShare))
                    || _fault == null
                    || ((_enabled || _committed) && (_owner == null || _troop == null))
                    || (!_enabled && (_owner != null || _troop != null))
                    || (_committed && (_battle == null || !_enabled))
                    || (!_committed && (_battle != null
                        || _ledger.Snapshot() != new EquipmentBattleSnapshot(0, 0, 0, 0, 0, 0, true, -1)))
                    || (_nativeLootReplaced && (!_committed || !settled))
                    || !settled) {
                    // A scene cannot be reconstructed from saved agent indices or descriptor values.
                    _fault = "Incomplete, unsupported, or interrupted combat data. Load the original test save.";
                }
                else {
                    _schema = 2;
                }
            }
        }

        /// <summary>Counts present save keys without inventing defaults for partially missing records.</summary>
        private static void Sync<T>(IDataStore store, string key, ref T value, ref int found) {
            if (store.SyncData(key, ref value)) {
                found++;
            }
        }

        /// <summary>Explicitly enables combat only after reservation and all preparation mutation gates pass.</summary>
        internal string Enable() {
            EquipmentPrototypeCampaignBehavior? preparation = Preparation();
            if (preparation == null) {
                return "No active preparation behavior.";
            }
            if (!preparation.CanMutate(out MobileParty? party, out string error)) {
                return error;
            }
            if (_enabled || _committed || !string.IsNullOrEmpty(_fault)) {
                return "Combat is already enabled or requires recovery. Load the original test save to start over.";
            }
            if (party == null || !preparation.TryGetReservation(out PartyBase? owner, out CharacterObject? troop,
                out _, out _) || owner == null || troop == null || owner != party.Party) {
                return "Prepare two swords first; no valid reservation for the main party was found.";
            }
            GetRosterCounts(owner, troop, out int total, out int wounded);
            if (total != 2 || wounded != 0) {
                return "Enabling combat requires the original two healthy soldiers.";
            }
            _owner = owner;
            _troop = troop;
            _enabled = true;
            Trace("Combat explicitly enabled. Cleanup is now blocked; finish testing by loading the original save.");
            return Describe();
        }

        /// <summary>Maps the finalized healthy battle roster before initial spawning or reinforcement spawning.</summary>
        internal bool PrepareBattle(MapEvent battle) {
            if (!_enabled || !string.IsNullOrEmpty(_fault)) {
                return false;
            }
            PartyBase? owner = _owner;
            CharacterObject? troop = _troop;
            if (owner == null || troop == null || owner.MapEvent != battle) {
                return false;
            }
            if (!IsSupported(battle) || !TrySwords(out _, out _)) {
                Fault("Only a non-naval field battle with one party on each side and valid reserved swords is supported.");
                return false;
            }
            if (_battle != battle && !_ledger.Settled) {
                Fault("The previous battle has no settled loot result.");
                return false;
            }
            MapEventParty? battleParty = battle.GetMapEventSide(battle.PlayerSide).Parties.FirstOrDefault(entry => entry.Party == owner);
            if (battleParty == null) {
                Fault("The main party is absent from the player battle side.");
                return false;
            }
            GetRosterCounts(owner, troop, out int total, out int wounded);
            int[] seeds = battleParty.Troops.Where(entry => entry.Troop == troop
                && !entry.IsKilled && !entry.IsWounded && !entry.IsRouted).Select(entry => entry.Descriptor.UniqueSeed).ToArray();
            if (_battle == battle && _ledger.Settled) {
                Fault("A settled battle attempted to spawn more tracked soldiers.");
                return false;
            }
            if (!_ledger.Begin(seeds, total, wounded, out string error)) {
                Fault(error);
                return false;
            }
            if (_battle != battle) {
                _battle = battle;
                _committed = true;
                _mission = null;
                _lootPool.Clear();
                _nativeLootReplaced = false;
                Array.Clear(_agents, 0, 2);
                Trace($"Bound battle descriptors: soldier 1={_ledger.Seed(0)}, soldier 2={_ledger.Seed(1)}.");
            }
            return true;
        }

        /// <summary>Supplies cloned personal equipment before the native agent initializes its spawn equipment.</summary>
        internal bool BeforeSpawn(Mission mission, AgentBuildData data, ref GameEquipment? equipment,
            ref ItemObject? banner, ref Agent? result, out int slot) {
            slot = -1;
            if (!_enabled || !string.IsNullOrEmpty(_fault)
                || data.AgentOrigin is not PartyGroupAgentOrigin origin) {
                return true;
            }
            PartyBase? originParty = origin.Party;
            if (originParty == null || originParty != _owner || origin.Troop != _troop) {
                return true;
            }
            MapEvent? battle = originParty.MapEvent;
            if (battle == null) {
                Fault("The tracked origin has no active map event.");
                return true;
            }
            if (!PrepareForSpawn(battle)) {
                return true;
            }
            if ((_mission != null && _mission != mission) || data.AgentNoWeapons || data.AgentCivilianEquipment
                || data.AgentBannerItem != null || data.AgentOverridenSpawnMissionEquipment != null || equipment != null) {
                Fault("Unsupported repeated scene, banner bearer, civilian/no-weapons mode, or explicit mission equipment.");
                return true;
            }
            int candidate = _ledger.Find(origin.TroopDesc.UniqueSeed);
            if (candidate < 0 || !TrySwords(out EquipmentElement first, out EquipmentElement second)) {
                Fault("No unique personal sword is bound to the spawning descriptor.");
                return true;
            }
            Agent? existing = _agents[candidate];
            if (existing != null) {
                result = existing;
                Trace($"Duplicate spawn ignored for soldier {candidate + 1}; existing agent={existing.Index}.");
                return false;
            }
            if (!_ledger.ReserveSpawn(candidate)) {
                Fault("A tracked descriptor requested an overlapping or invalid spawn.");
                return true;
            }
            slot = candidate;
            _mission = mission;
            GameEquipment selected = mission.DecideAgentSpawnEquipment(data, out ItemObject selectedBanner).Clone();
            if (selected[EquipmentIndex.Horse].Item != null || selectedBanner != null) {
                _ledger.CancelSpawn(slot);
                slot = -1;
                Fault("Mounted or banner-bearing equipment is outside this foot-soldier prototype.");
                return true;
            }
            equipment = EquipmentBattleEquipment.WithSword(selected, candidate == 0 ? first : second);
            banner = selectedBanner;
            Trace($"Spawning soldier {candidate + 1}; descriptor={origin.TroopDesc.UniqueSeed}; reinforcement={data.AgentIsReinforcement}.");
            return true;
        }

        /// <summary>Checks stable battle membership without rebuilding bindings after a casualty.</summary>
        private bool PrepareForSpawn(MapEvent battle) {
            if (!string.IsNullOrEmpty(_fault)) {
                return false;
            }
            if (_battle != battle) {
                return PrepareBattle(battle);
            }
            if (!IsSupported(battle) || _ledger.Settled) {
                Fault("The battle changed scope or was already settled before a reinforcement spawn.");
                return false;
            }
            return true;
        }

        /// <summary>Commits the binding only when the actual engine agent contains exactly the selected sword.</summary>
        internal void AfterSpawn(int slot, Agent? agent) {
            if (slot < 0) {
                return;
            }
            GameEquipment? actual = agent != null ? agent.SpawnEquipment : null;
            if (agent == null || actual == null || !TrySwords(out EquipmentElement first, out EquipmentElement second)
                || !EquipmentBattleEquipment.HasSword(actual, slot == 0 ? first : second)
                || !_ledger.ConfirmSpawn(slot)) {
                _ledger.CancelSpawn(slot);
                Fault("The spawned agent did not confirm the expected personal sword.");
                return;
            }
            _agents[slot] = agent;
            Trace($"Confirmed soldier {slot + 1}; agent={agent.Index}; descriptor={_ledger.Seed(slot)}.");
        }

        /// <summary>Snapshots each side's actual chosen equipment after native spawn initialization succeeds.</summary>
        internal void CaptureSpawn(Mission mission, AgentBuildData data, Agent? agent) {
            MapEvent? battle = _battle;
            if (!_enabled || !string.IsNullOrEmpty(_fault) || battle == null || _ledger.Settled
                || data.AgentOrigin is not PartyGroupAgentOrigin origin) {
                return;
            }
            PartyBase? party = origin.Party;
            if (party == null || party.MapEvent != battle) {
                return;
            }
            if (agent == null || (_mission != null && _mission != mission)) {
                Fault("Missing spawned participant or repeated scene; actual loot equipment is unavailable.");
                return;
            }
            BattleSideEnum side;
            if (battle.AttackerSide.Parties.Any(entry => entry.Party == party)) {
                side = BattleSideEnum.Attacker;
            }
            else if (battle.DefenderSide.Parties.Any(entry => entry.Party == party)) {
                side = BattleSideEnum.Defender;
            }
            else {
                return;
            }
            GameEquipment? equipment = agent.SpawnEquipment;
            if (equipment == null) {
                Fault("The spawned participant has no actual equipment snapshot.");
                return;
            }
            try {
                _lootPool.Capture(new LootBodyKey(side, origin.TroopDesc.UniqueSeed), equipment);
                _mission = mission;
            }
            catch (Exception exception) {
                Fault("Cannot capture actual loot equipment: " + exception.Message);
            }
        }

        /// <summary>Marks an engine exception as uncertain rather than claiming the partially built scene was rolled back.</summary>
        internal void SpawnFailed(int slot, Exception exception) {
            if (slot >= 0) {
                _ledger.CancelSpawn(slot);
                Fault("Agent creation failed: " + exception.Message);
            }
        }

        /// <summary>Rejects duplicate native casualty application and validates tracked origins before a new loss.</summary>
        internal bool BeforeCasualty(MapEventParty party, UniqueTroopDescriptor seed, bool killed, out int slot) {
            slot = -1;
            if (!_enabled || !string.IsNullOrEmpty(_fault) || party.Party != _owner || party.GetTroop(seed) != _troop) {
                return true;
            }
            int candidate = _ledger.Find(seed.UniqueSeed);
            if (party.Party.MapEvent != _battle || candidate < 0
                || !_ledger.CanRecordCasualty(candidate, killed, out bool duplicate)) {
                Fault("Untracked, simulated, routed, or conflicting casualty. Restore the original test save.");
                return true;
            }
            if (duplicate) {
                Trace($"Duplicate casualty ignored for soldier {candidate + 1}; killed={killed}.");
                return false;
            }
            if (party.GetTroopState(seed) != RosterTroopState.Active) {
                Fault("A new casualty did not start from an active native soldier.");
                return false;
            }
            slot = candidate;
            return true;
        }

        /// <summary>Diagnoses routing instead of treating it as death, healing, or an inventory return.</summary>
        internal void BeforeRoute(MapEventParty party, UniqueTroopDescriptor seed) {
            if (_enabled && !string.IsNullOrEmpty(_fault)) {
                return;
            }
            if (_enabled && party.Party == _owner && party.GetTroop(seed) == _troop) {
                Fault("Routing and retreat are outside this prototype. Do not use cleanup; restore the original test save.");
            }
        }

        /// <summary>Records only a casualty that the original game method actually applied.</summary>
        internal void AfterCasualty(MapEventParty party, UniqueTroopDescriptor seed, bool killed, int slot) {
            if (slot < 0) {
                return;
            }
            RosterTroopState expected = killed ? RosterTroopState.Killed : RosterTroopState.WoundedInThisBattle;
            if (party.GetTroopState(seed) != expected || !_ledger.RecordCasualty(slot, killed)) {
                Fault("Native casualty state did not match the tracked result.");
                return;
            }
            Trace($"Soldier {slot + 1} is {(killed ? "killed; sword pending winner" : "wounded; sword retained")}.");
        }

        /// <summary>Suppresses template loot only for casualties belonging to the two fully tracked soldiers.</summary>
        internal bool SuppressTemplateLoot(MapEvent battle, MapEventParty defeated, CharacterObject character) =>
            _committed && battle == _battle && defeated.Party == _owner && character == _troop
            && CasualtiesMatch(defeated);

        /// <summary>Transfers the shared dead pool to the winning party before native capture removes rosters.</summary>
        internal void SettleBattle(MapEvent battle) {
            if (!_enabled || !string.IsNullOrEmpty(_fault)) {
                return;
            }
            PartyBase? owner = _owner;
            if (battle != _battle) {
                if (owner != null && owner.MapEvent == battle) {
                    Fault("No tracked field-battle scene was prepared. Simulated battles are unsupported.");
                }
                return;
            }
            if (_ledger.Settled) {
                return;
            }
            if (!IsSupported(battle) || !battle.HasWinner || battle.EndedByRetreat
                || !TrySwords(out EquipmentElement first, out EquipmentElement second)) {
                Fault("No supported final winner exists; no personal loot was delivered.");
                return;
            }
            MapEventParty? own = battle.GetMapEventSide(battle.PlayerSide).Parties.FirstOrDefault(entry => entry.Party == _owner);
            if (own == null || !CasualtiesMatch(own)) {
                Fault("Native casualties do not match the individual ledger; no personal loot was delivered.");
                return;
            }
            CharacterObject? troop = _troop;
            if (owner == null || troop == null) {
                Fault("The tracked owning party or troop is missing.");
                return;
            }
            GetRosterCounts(owner, troop, out int total, out int wounded);
            if (total != _ledger.LivingCount || wounded != _ledger.WoundedCount) {
                Fault("Living native soldiers do not match the individual ledger before loot delivery.");
                return;
            }
            MapEventParty winner = battle.GetMapEventSide(battle.WinningSide).Parties[0];
            if (winner.Party == _owner && PlayerEncounter.Current == null) {
                Fault("The player encounter loot inventory is unavailable.");
                return;
            }
            ItemRoster? recipient = winner.RosterToReceiveLootItems;
            if (recipient == null) {
                Fault("The winning party's loot inventory is unavailable.");
                return;
            }
            bool playerWon = winner.Party == _owner;

            IReadOnlyList<LootPoolItem> pool;
            LootSelection selection;
            try {
                // AI winners keep native casualty rewards; only the two reserved swords need a custom transfer.
                pool = playerWon ? BuildSharedLoot(battle) : BuildPersonalLoot(first, second);
                for (int slot = 0; slot < 2; slot++) {
                    if (_ledger.State(slot) == EquipmentSoldierState.Killed) {
                        LootPoolItem[] matches = pool.Where(item => item.SoldierSlot == slot).ToArray();
                        if (matches.Length != 1 || !matches[0].Element.IsEqualTo(slot == 0 ? first : second)) {
                            throw new InvalidOperationException("The actual dead participant's personal sword does not match its reservation.");
                        }
                    }
                }
                int share = playerWon ? ComputeSurvivorSharePercent(battle) : 100;
                LootCandidate[] candidates = pool.Select((item, index) => new LootCandidate(index, GetValue(item.Element))).ToArray();
                selection = EquipmentBattleLootSelection.Select(candidates, share);
                Trace($"Survivor share={share}%; pool count={pool.Count}; target={selection.TargetValue}; "
                    + $"delivered count={selection.Selected.Count}; sum={selection.SumValue}.");
            }
            catch (Exception exception) {
                Fault("Actual loot collection or selection failed before delivery: " + exception.Message);
                return;
            }

            EquipmentTransferResult transfer = EquipmentBattleLootDelivery.Apply(_ledger, pool, selection.Selected,
                element => EquipmentPrototypeCampaignBehavior.Count(recipient, element),
                (element, delta) => recipient.AddToCounts(element, delta), out string error);
            if (transfer != EquipmentTransferResult.Success) {
                Fault(error);
                return;
            }
            _nativeLootReplaced = playerWon;
            foreach (int index in selection.Selected.Take(20)) {
                EquipmentElement element = pool[index].Element;
                ItemObject? item = element.Item;
                ItemModifier? modifier = element.ItemModifier;
                if (item != null) {
                    Trace($"Delivered pool index={index}; item={item.StringId}; "
                        + $"modifier={(modifier != null ? modifier.StringId : "none")}; personal slot={pool[index].SoldierSlot}.");
                }
            }
            if (selection.Selected.Count > 20) {
                Trace("Only the first 20 delivered instances are listed; the full batch was verified.");
            }
            Trace($"Battle settled; winner={winner.Party.Id}; native casualty loot replaced={_nativeLootReplaced}; "
                + $"personal sword slots=[{string.Join(", ", _ledger.LootShare)}].");
        }

        /// <summary>Builds only the persistent personal swords for an AI winner, preserving native rewards for other casualties.</summary>
        private IReadOnlyList<LootPoolItem> BuildPersonalLoot(EquipmentElement first, EquipmentElement second) {
            var pool = new List<LootPoolItem>();
            for (int slot = 0; slot < 2; slot++) {
                if (_ledger.State(slot) == EquipmentSoldierState.Killed) {
                    pool.Add(new LootPoolItem(slot == 0 ? first : second, slot));
                }
            }
            return pool;
        }

        /// <summary>Matches every grouped death to a unique descriptor and its previously captured actual equipment.</summary>
        private IReadOnlyList<LootPoolItem> BuildSharedLoot(MapEvent battle) {
            var bodies = new List<LootBody>();
            foreach (MapEventSide side in new[] { battle.AttackerSide, battle.DefenderSide }) {
                BattleSideEnum sideId = side == battle.AttackerSide ? BattleSideEnum.Attacker : BattleSideEnum.Defender;
                foreach (MapEventParty party in side.Parties) {
                    var dead = party.Troops.Where(entry => entry.IsKilled).ToArray();
                    if (dead.Length != party.DiedInBattle.TotalManCount) {
                        throw new InvalidOperationException("Grouped deaths no longer match the individual battle roster.");
                    }
                    foreach (var group in dead.GroupBy(entry => entry.Troop)) {
                        CharacterObject? troop = group.Key;
                        if (troop == null || GetCount(party.DiedInBattle, troop) != group.Count()) {
                            throw new InvalidOperationException("A dead troop group no longer matches the individual battle roster.");
                        }
                    }
                    foreach (var body in dead) {
                        int seed = body.Descriptor.UniqueSeed;
                        int slot = party.Party == _owner && body.Troop == _troop ? _ledger.Find(seed) : -1;
                        bodies.Add(new LootBody(new LootBodyKey(sideId, seed), slot));
                    }
                }
            }
            return _lootPool.Build(bodies);
        }

        /// <summary>
        /// Computes the player's loot share as the reciprocal of the number of living fighters
        /// on the winning side after the battle, as a whole percent clamped to 1..100.
        /// </summary>
        /// <remarks>
        /// The share is 1/N where N is the count of living and wounded fighters of the winning
        /// side after the battle, including the hero, companions, and recruited soldiers. The
        /// hero never dies (only wounded), so a side that loses every tracked soldier still
        /// yields 100% when only the hero remains. Dead troops are already removed from
        /// <c>MemberRoster</c> at settlement time, so N is read from the post-battle roster.
        /// </remarks>
        /// <param name="battle">The settled battle.</param>
        /// <returns>A whole percent in 1..100; never zero, so a lone cheap sword is still delivered.</returns>
        private static int ComputeSurvivorSharePercent(MapEvent battle) {
            BattleSideEnum winning = battle.WinningSide;
            long living = 0;
            foreach (MapEventParty party in battle.GetMapEventSide(winning).Parties) {
                living += party.Party.MemberRoster.TotalManCount;
            }
            return EquipmentBattleLootSelection.SurvivorSharePercent(living);
        }

        /// <summary>Reads the base item value of a captured instance; quality modifiers do not change it.</summary>
        private static int GetValue(EquipmentElement element) {
            ItemObject? item = element.Item;
            return item != null ? item.Value : 0;
        }

        /// <summary>
        /// Determines whether native template loot generation should be suppressed for this battle.
        /// </summary>
        /// <remarks>
        /// The mod collects all equipment from dead soldiers into a shared pool and delivers it
        /// through SettleBattle. Native LootDefeatedPartyCasualties would generate additional
        /// random template loot from the same corpses, causing double delivery. This method
        /// returns true when the mod has committed to the shared pool for this battle.
        /// </remarks>
        /// <param name="battle">The battle whose native loot generation is being considered.</param>
        /// <returns>True when the mod should suppress native template loot for this battle.</returns>
        internal bool ShouldSuppressNativeLoot(MapEvent battle) =>
            _committed && battle == _battle && _nativeLootReplaced && _ledger.Settled;

        /// <summary>Excludes accounted bodies from copied wreckage sources, never from the battle's actual casualty rosters.</summary>
        internal void FilterWreckage(BattleWreckage wreckage, MapEvent battle) {
            if (!_committed || battle != _battle || _troop == null) {
                return;
            }
            if (_nativeLootReplaced) {
                if (!ExcludeWreckageRoster(wreckage.AttackerDiedInBattle)
                    || !ExcludeWreckageRoster(wreckage.DefenderDiedInBattle)
                    || !ExcludeWreckageRoster(wreckage.AttackerWoundedInBattle)
                    || !ExcludeWreckageRoster(wreckage.DefenderWoundedInBattle)) {
                    Fault("Cannot exclude the replaced shared loot from wreckage copies.");
                }
                return;
            }
            MapEventParty? own = battle.GetMapEventSide(battle.PlayerSide).Parties.FirstOrDefault(entry => entry.Party == _owner);
            if (own == null || !CasualtiesMatch(own)) {
                Fault("Cannot identify tracked casualties in wreckage copies.");
                return;
            }
            TroopRoster? dead = battle.PlayerSide == BattleSideEnum.Attacker ? wreckage.AttackerDiedInBattle : wreckage.DefenderDiedInBattle;
            TroopRoster? wounded = battle.PlayerSide == BattleSideEnum.Attacker ? wreckage.AttackerWoundedInBattle : wreckage.DefenderWoundedInBattle;
            if (dead == null || wounded == null || !RemoveCopiedCasualties(dead, _troop, _ledger.KilledCount)
                || !RemoveCopiedCasualties(wounded, _troop, _ledger.WoundedInBattleCount)) {
                Fault("Wreckage casualty copies did not contain the expected tracked counts.");
                return;
            }
            Trace("Tracked killed and wounded bodies excluded from copied wreckage loot sources.");
        }

        /// <summary>Removes all shared-pool and wounded bodies from one private wreckage copy.</summary>
        /// <remarks>Wounded equipment remains with its owner; discarded dead equipment cannot be recovered later.</remarks>
        private static bool ExcludeWreckageRoster(TroopRoster? copy) {
            if (copy == null) {
                return false;
            }
            for (int index = copy.Count - 1; index >= 0; index--) {
                TroopRosterElement entry = copy.GetElementCopyAtIndex(index);
                CharacterObject? troop = entry.Character;
                if (troop == null || !RemoveCopiedCasualties(copy, troop, entry.Number)) {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Reports persistent states, current bindings, and the bounded runtime diagnostic trace.</summary>
        internal string Describe() {
            var text = new StringBuilder($"combat_enabled={_enabled}; committed={_committed}; settled={_ledger.Settled}\n");
            if (!string.IsNullOrEmpty(_fault)) {
                text.AppendLine("COMBAT ERROR: " + _fault);
            }
            for (int slot = 0; slot < 2; slot++) {
                Agent? agent = _agents[slot];
                text.AppendLine($"soldier {slot + 1}: state={_ledger.State(slot)}; descriptor={_ledger.Seed(slot)}; agent={(agent != null ? agent.Index.ToString() : "none")}");
            }
            text.AppendLine($"tracked deaths={_ledger.KilledCount}; tracked wounds={_ledger.WoundedInBattleCount}");
            text.AppendLine($"loot share mask={_ledger.Snapshot().LootShareMask}; resolved={_ledger.LootResolved}");
            text.AppendLine($"native casualty loot replaced={_nativeLootReplaced}");
            PartyBase? owner = _owner;
            CharacterObject? troop = _troop;
            if (owner != null && troop != null) {
                GetRosterCounts(owner, troop, out int total, out int wounded);
                text.AppendLine($"native living={total}; native wounded={wounded}; ledger living={_ledger.LivingCount}; ledger wounded={_ledger.WoundedCount}");
                if (!_ledger.CanReconcile(total, wounded, out string error)) {
                    text.AppendLine("ROSTER WARNING: " + error);
                }
            }
            text.AppendLine("No campaign-wide equipment or allied loot distribution. Restore the original save to end combat testing.");
            foreach (string entry in _trace) {
                text.AppendLine(entry);
            }
            return text.ToString();
        }

        /// <summary>Returns how many of a tracked sword's instances still belong to the prototype ledger.</summary>
        internal int HeldCount(int slot) =>
            _ledger.State(slot) == EquipmentSoldierState.Transferred
            || _ledger.State(slot) == EquipmentSoldierState.Discarded ? 0 : 1;

        /// <summary>Stops integration on unsupported completion without automatically returning uncertain items.</summary>
        private void OnMapEventEnded(MapEvent battle) {
            if (_battle != battle) {
                return;
            }
            if (!_ledger.Settled) {
                Fault("The battle ended without a supported, completed personal loot result.");
            }
            PartyBase? owner = _owner;
            CharacterObject? troop = _troop;
            if (owner != null && troop != null) {
                GetRosterCounts(owner, troop, out int total, out int wounded);
                if (total != _ledger.LivingCount || wounded < 0 || wounded > _ledger.WoundedCount) {
                    Fault("Post-battle troop ownership changed. Captivity and transfers are unsupported.");
                }
            }
            Array.Clear(_agents, 0, 2);
            _mission = null;
            _lootPool.Clear();
        }

        /// <summary>Checks the intentionally narrow field-battle and sole-recipient scope.</summary>
        private static bool IsSupported(MapEvent battle) =>
            battle.IsFieldBattle && !battle.IsNavalMapEvent && battle.IsPlayerMapEvent
            && (battle.PlayerSide == BattleSideEnum.Attacker || battle.PlayerSide == BattleSideEnum.Defender)
            && battle.AttackerSide.Parties.Count == 1 && battle.DefenderSide.Parties.Count == 1;

        /// <summary>Compares individual casualty masks with the exact owning party's grouped casualties.</summary>
        private bool CasualtiesMatch(MapEventParty party) {
            CharacterObject? troop = _troop;
            return troop != null && GetCount(party.DiedInBattle, troop) == _ledger.KilledCount
                && GetCount(party.WoundedInBattle, troop) == _ledger.WoundedInBattleCount;
        }

        /// <summary>Reads the original reservation rather than creating replacements for missing references.</summary>
        private bool TrySwords(out EquipmentElement first, out EquipmentElement second) {
            first = default;
            second = default;
            EquipmentPrototypeCampaignBehavior? preparation = Preparation();
            return preparation != null && preparation.TryGetReservation(out PartyBase? owner, out CharacterObject? troop,
                out first, out second) && owner == _owner && troop == _troop
                && EquipmentPrototypeCampaignBehavior.IsEligible(first) && EquipmentPrototypeCampaignBehavior.IsEligible(second);
        }

        /// <summary>Resolves the existing preparation behavior.</summary>
        private static EquipmentPrototypeCampaignBehavior? Preparation() {
            Campaign? campaign = Campaign.Current;
            return campaign != null ? campaign.GetCampaignBehavior<EquipmentPrototypeCampaignBehavior>() : null;
        }

        /// <summary>Reads the count of one exact troop type without relying on an absent roster index.</summary>
        private static int GetCount(TroopRoster roster, CharacterObject troop) {
            int index = roster.FindIndexOfTroop(troop);
            return index >= 0 ? roster.GetElementNumber(index) : 0;
        }

        /// <summary>Reads living and wounded group counts for roster reconciliation.</summary>
        private static void GetRosterCounts(PartyBase owner, CharacterObject troop, out int total, out int wounded) {
            int index = owner.MemberRoster.FindIndexOfTroop(troop);
            total = index >= 0 ? owner.MemberRoster.GetElementNumber(index) : 0;
            wounded = index >= 0 ? owner.MemberRoster.GetElementWoundedNumber(index) : 0;
        }

        /// <summary>Subtracts only identified bodies from a private wreckage copy.</summary>
        private static bool RemoveCopiedCasualties(TroopRoster copy, CharacterObject troop, int count) {
            if (count < 0 || GetCount(copy, troop) < count) {
                return false;
            }
            if (count > 0) {
                int index = copy.FindIndexOfTroop(troop);
                int wounded = Math.Min(count, copy.GetElementWoundedNumber(index));
                copy.AddToCounts(troop, -count, woundedCount: -wounded);
            }
            return true;
        }

        /// <summary>Records a visible first failure and permanently disables automatic combat operations for this save.</summary>
        internal void Fault(string error) {
            if (string.IsNullOrEmpty(_fault)) {
                _fault = error;
                Trace("ERROR: " + error);
                InformationManager.DisplayMessage(new InformationMessage("WarAndEconomy: " + error + " Load the original test save."));
            }
        }

        /// <summary>Keeps a bounded event trace without scanning inventories every frame.</summary>
        private void Trace(string message) {
            if (_trace.Count == 80) {
                _trace.Dequeue();
            }
            _trace.Enqueue(message);
        }
    }
}
