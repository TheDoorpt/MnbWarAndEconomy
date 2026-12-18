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
    /// <summary>Connects the two reserved swords to opt-in field battles and exact casualty loot.</summary>
    /// <remarks>This disposable-save prototype does not support allied parties, retreats, captivity, or simulated battles.</remarks>
    public sealed class EquipmentBattleCampaignBehavior : CampaignBehaviorBase {
        private int _schema = 1;
        private bool _enabled;
        private bool _committed;
        private PartyBase? _owner;
        private CharacterObject? _troop;
        private MapEvent? _battle;
        private string _fault = "";
        private readonly EquipmentBattleLedger _ledger = new();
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
            int playerLoot = snapshot.PlayerLootMask;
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
            Sync(dataStore, "player_loot_mask", ref playerLoot, ref found);
            Sync(dataStore, "fault", ref _fault, ref found);
            if (dataStore.IsLoading) {
                _mission = null;
                Array.Clear(_agents, 0, 2);
                _trace.Clear();
                if ((found != 0 && found != 15) || _schema != 1
                    || !_ledger.Restore(new(firstState, secondState, firstSeed, secondSeed, killed, wounded, settled, playerLoot))
                    || _fault == null
                    || ((_enabled || _committed) && (_owner == null || _troop == null))
                    || (!_enabled && (_owner != null || _troop != null))
                    || (_committed && (_battle == null || !_enabled))
                    || (!_committed && (_battle != null
                        || _ledger.Snapshot() != new EquipmentBattleSnapshot(0, 0, 0, 0, 0, 0, true, -1)))
                    || !settled) {
                    // A scene cannot be reconstructed from saved agent indices or descriptor values.
                    _fault = "Incomplete, unsupported, or interrupted combat data. Load the original test save.";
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

        /// <summary>Transfers killed soldiers' swords to the sole winning party before native capture removes rosters.</summary>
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
            // The whole dead pool spans both sides; the player's share applies only to their own swords
            // because enemy template loot stays with the shared battle rewards, not this prototype.
            bool playerWon = winner.Party == _owner;
            IReadOnlyList<int> selected;
            if (playerWon) {
                if (!TrySelectPlayerLoot(first, second, out selected)) {
                    return;
                }
            }
            else {
                selected = Enumerable.Range(0, 2).Where(slot => _ledger.State(slot) == EquipmentSoldierState.Killed).ToArray();
            }
            for (int slot = 0; slot < 2; slot++) {
                if (_ledger.State(slot) != EquipmentSoldierState.Killed) {
                    continue;
                }
                if (!selected.Contains(slot)) {
                    if (!_ledger.Discard(slot)) {
                        Fault("The loot remainder could not be recorded as discarded.");
                        return;
                    }
                    Trace($"Sword of soldier {slot + 1} left the pool without delivery (share remainder).");
                    continue;
                }
                EquipmentElement sword = slot == 0 ? first : second;
                if (!_ledger.Deliver(slot, () => EquipmentPrototypeCampaignBehavior.Count(recipient, sword),
                    delta => recipient.AddToCounts(sword, delta), out string error)) {
                    Fault(error);
                    return;
                }
                Trace($"Sword of soldier {slot + 1} transferred once to winner={winner.Party.Id}.");
            }
            if (playerWon) {
                _ledger.ResolvePlayerLoot(selected);
            }
            if (!_ledger.Settle()) {
                Fault("Unfinished personal loot transfer.");
                return;
            }
            Trace("Battle settled. " + DescribeSelection(playerWon, selected));
        }

        /// <summary>
        /// Computes the once-per-battle player share: a value-weighted random subset of the dead
        /// own swords whose total is closest to the configured share of the pool.
        /// </summary>
        /// <remarks>
        /// A resolved battle reloads the committed subset instead of re-drawing, so a changed MCM
        /// setting cannot re-roll an already settled loot result.
        /// </remarks>
        /// <param name="first">The first soldier's reserved sword.</param>
        /// <param name="second">The second soldier's reserved sword.</param>
        /// <param name="selected">The chosen original soldier slots, or an empty result on failure.</param>
        /// <returns>False on a calculation failure, preventing any delivery or discard.</returns>
        private bool TrySelectPlayerLoot(EquipmentElement first, EquipmentElement second, out IReadOnlyList<int> selected) {
            selected = Array.Empty<int>();
            if (_ledger.PlayerLootResolved) {
                selected = _ledger.PlayerLoot;
                return true;
            }
            var pool = new List<LootCandidate>();
            for (int slot = 0; slot < 2; slot++) {
                if (_ledger.State(slot) == EquipmentSoldierState.Killed) {
                    pool.Add(new LootCandidate(slot, GetValue(slot == 0 ? first : second)));
                }
            }
            if (pool.Count == 0) {
                return true;
            }
            int share = EquipmentSettingsAccess.ReadSharePercent();
            Func<int, int> draw = bound => MBRandom.RandomInt(bound);
            LootSelection selection;
            try {
                selection = EquipmentBattleLootSelection.Select(pool, share, draw);
            }
            catch (Exception exception) {
                Fault("Loot selection failed: " + exception.Message);
                return false;
            }
            Trace($"Loot share={share}%; pool values=[{string.Join(", ", pool.Select(c => c.Value.ToString()))}]; "
                + $"target={selection.TargetValue}; delivered=[{string.Join(", ", selection.Selected)}]; sum={selection.SumValue}.");
            selected = selection.Selected;
            return true;
        }

        /// <summary>Reads the base item value of a reserved sword; quality modifiers do not change it.</summary>
        private static int GetValue(EquipmentElement sword) {
            ItemObject? item = sword.Item;
            return item != null ? item.Value : 0;
        }

        /// <summary>Formats the committed loot selection for the bounded diagnostic trace.</summary>
        private static string DescribeSelection(bool playerWon, IReadOnlyList<int> selected) {
            string what = selected.Count == 0
                ? "no personal sword delivered"
                : $"personal sword slots [{string.Join(", ", selected)}] delivered";
            return playerWon
                ? $"Player won; {what}."
                : $"AI won; vanilla rule delivered every killed sword ({what}).";
        }

        /// <summary>Excludes tracked bodies only from copied wreckage loot sources, never from actual casualty rosters.</summary>
        internal void FilterWreckage(BattleWreckage wreckage, MapEvent battle) {
            if (!_committed || battle != _battle || _troop == null) {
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
            text.AppendLine($"player loot mask={_ledger.Snapshot().PlayerLootMask}; resolved={_ledger.PlayerLootResolved}");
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
