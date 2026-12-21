using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace WarAndEconomy.Equipment {
    /// <summary>Stores a one-shot registry of two soldiers and their reserved swords.</summary>
    /// <remarks>Combat integration requires a separate explicit opt-in after preparation.</remarks>
    public sealed class EquipmentPrototypeCampaignBehavior : CampaignBehaviorBase {
        private const int CurrentSchema = 1;
        private const int Empty = 0;
        private const int Reserved = 1;
        private const int Returned = 2;
        private const int RecoveryRequired = 3;

        private int _schema = CurrentSchema;
        private int _phase;
        private PartyBase? _owner;
        private CharacterObject? _troop;
        private EquipmentElement _firstSword;
        private EquipmentElement _secondSword;
        private string _firstItemId = "";
        private string _firstModifierId = "";
        private string _secondItemId = "";
        private string _secondModifierId = "";
        private int _firstBaseline;
        private int _secondBaseline;
        private string _fault = "";
        private bool _isMutating;

        /// <summary>Registers no automatic campaign mutations for the preparation-only milestone.</summary>
        public override void RegisterEvents() { }

        /// <summary>Synchronizes fixed registry slots using already registered game types and primitive values.</summary>
        public override void SyncData(IDataStore dataStore) {
            int found = 0;
            Sync(dataStore, "schema", ref _schema, ref found);
            Sync(dataStore, "phase", ref _phase, ref found);
            Sync(dataStore, "owner", ref _owner, ref found);
            Sync(dataStore, "troop", ref _troop, ref found);
            Sync(dataStore, "soldier_1_sword", ref _firstSword, ref found);
            Sync(dataStore, "soldier_2_sword", ref _secondSword, ref found);
            Sync(dataStore, "first_item_id", ref _firstItemId, ref found);
            Sync(dataStore, "first_modifier_id", ref _firstModifierId, ref found);
            Sync(dataStore, "second_item_id", ref _secondItemId, ref found);
            Sync(dataStore, "second_modifier_id", ref _secondModifierId, ref found);
            Sync(dataStore, "first_inventory_baseline", ref _firstBaseline, ref found);
            Sync(dataStore, "second_inventory_baseline", ref _secondBaseline, ref found);
            Sync(dataStore, "fault", ref _fault, ref found);
            if (dataStore.IsLoading) {
                WarAndEconomy.Diagnostics.DebugMutationAccess.Reset();
                if ((found != 0 && found != 13) || _schema != CurrentSchema
                    || _phase < Empty || _phase > Returned
                    || (_phase != Empty && (!ReferencesAreValid() || _firstBaseline < 1 || _secondBaseline < 1))
                    || (_phase == Empty && (_owner != null || _troop != null
                        || _firstSword.Item != null || _secondSword.Item != null
                        || !string.IsNullOrEmpty(_firstItemId) || !string.IsNullOrEmpty(_secondItemId)
                        || !string.IsNullOrEmpty(_firstModifierId) || !string.IsNullOrEmpty(_secondModifierId)
                        || _firstBaseline != 0 || _secondBaseline != 0))) {
                    _phase = RecoveryRequired;
                    _fault = "Incomplete, unsupported, or interrupted prototype state. Load the original test save.";
                }
            }
        }

        /// <summary>Synchronizes a field and counts present keys to detect partially missing registry data.</summary>
        private static void Sync<T>(IDataStore dataStore, string key, ref T value, ref int found) {
            if (dataStore.SyncData(key, ref value)) {
                found++;
            }
        }

        /// <summary>Explicitly enables mutations for this campaign session; the flag is never saved.</summary>
        /// <remarks>Delegates to the shared debug gate so all MOD modes share one switch.</remarks>
        internal string SetDebug(bool enabled) {
            return WarAndEconomy.Diagnostics.DebugMutationAccess.Set(enabled);
        }

        /// <summary>Returns available exact sword keys and ordinary foot troop counts without changing data.</summary>
        internal string DescribeInventory() {
            MobileParty? party = MobileParty.MainParty;
            Campaign? campaign = Campaign.Current;
            if (party == null || campaign == null) {
                return "No active main party.";
            }
            IViewDataTracker? tracker = campaign.GetCampaignBehavior<IViewDataTracker>();
            if (tracker == null) {
                return "Inventory lock information is unavailable; preparation is disabled.";
            }
            IEnumerable<string>? lockIds = tracker.GetInventoryLocks();
            if (lockIds == null) {
                return "Inventory lock information is unavailable; preparation is disabled.";
            }
            var locks = new HashSet<string>(lockIds, StringComparer.Ordinal);
            var text = new StringBuilder("Exact inventory keys; combat requires wae.equipment_combat on.\nFoot troops:\n");
            foreach (TroopRosterElement entry in party.MemberRoster.GetTroopRoster()) {
                CharacterObject? troop = entry.Character;
                if (troop != null && !troop.IsHero && !troop.IsMounted) {
                    text.AppendLine($"{troop.StringId}: healthy={entry.Number - entry.WoundedNumber}, wounded={entry.WoundedNumber}");
                }
            }
            text.AppendLine("One-handed swords: item_id modifier_id count locked");
            foreach (ItemRosterElement entry in party.ItemRoster) {
                if (!IsEligible(entry.EquipmentElement)) {
                    continue;
                }
                SwordKey key = GetKey(entry.EquipmentElement);
                text.AppendLine($"{key.ItemId} {DisplayModifier(key.ModifierId)} {entry.Amount} {locks.Contains(key.ItemId + key.ModifierId)}");
            }
            return text.ToString();
        }

        /// <summary>Reserves two existing swords once; never creates soldiers, weapons, money, or experience.</summary>
        internal string Prepare(string troopId, SwordKey first, SwordKey second) {
            if (!CanMutate(out MobileParty? party, out string error) || party == null) {
                return error;
            }
            if (_phase != Empty || _schema != CurrentSchema) {
                return "This campaign already has a prototype scenario or unsupported data. Load the original test save.";
            }
            Campaign? campaign = Campaign.Current;
            if (campaign == null) {
                return "No active campaign.";
            }
            IViewDataTracker? tracker = campaign.GetCampaignBehavior<IViewDataTracker>();
            if (tracker == null) {
                return "Cannot verify inventory locks; no items were reserved.";
            }
            CharacterObject? selectedTroop = null;
            int healthy = 0;
            int wounded = 0;
            foreach (TroopRosterElement entry in party.MemberRoster.GetTroopRoster()) {
                CharacterObject? troop = entry.Character;
                if (troop != null && string.Equals(troop.StringId, troopId, StringComparison.Ordinal)) {
                    selectedTroop = troop;
                    healthy = entry.Number - entry.WoundedNumber;
                    wounded = entry.WoundedNumber;
                    break;
                }
            }
            IEnumerable<string>? lockIds = tracker.GetInventoryLocks();
            if (lockIds == null) {
                return "Cannot verify inventory locks; no items were reserved.";
            }
            var locks = new HashSet<string>(lockIds, StringComparer.Ordinal);
            ItemRosterElement[] entries = party.ItemRoster.ToArray();
            InventorySword[] snapshot = entries.Select(entry => {
                SwordKey key = GetKey(entry.EquipmentElement);
                return new InventorySword(key, entry.Amount, IsEligible(entry.EquipmentElement),
                    locks.Contains(key.ItemId + key.ModifierId));
            }).ToArray();
            bool supported = selectedTroop != null && !selectedTroop.IsHero && !selectedTroop.IsMounted;
            if (!EquipmentPreparation.TryPlan(false, supported, healthy, wounded, snapshot, first, second,
                out EquipmentPreparationPlan? plan, out error) || plan == null || selectedTroop == null) {
                return error;
            }
            _owner = party.Party;
            _troop = selectedTroop;
            _firstSword = entries.Single(entry => GetKey(entry.EquipmentElement) == first).EquipmentElement;
            _secondSword = entries.Single(entry => GetKey(entry.EquipmentElement) == second).EquipmentElement;
            _firstItemId = first.ItemId;
            _firstModifierId = first.ModifierId;
            _secondItemId = second.ItemId;
            _secondModifierId = second.ModifierId;
            _firstBaseline = plan.FirstCount;
            _secondBaseline = plan.SecondCount;
            _phase = RecoveryRequired;
            EquipmentTransferResult result = Transfer(party.ItemRoster, plan, -1, out error);
            if (result == EquipmentTransferResult.Success) {
                _phase = Reserved;
                return "Reserved one sword for prototype soldier 1 and one for soldier 2. Combat is NOT enabled.\n" + Describe();
            }
            if (result == EquipmentTransferResult.RecoveryRequired) {
                _fault = error;
            }
            else {
                ClearUncommittedReservation();
            }
            return error;
        }

        /// <summary>Returns only the two reserved instances once, leaving troops and unrelated inventory intact.</summary>
        internal string Release() {
            if (!CanMutate(out MobileParty? party, out string error) || party == null) {
                return error;
            }
            if (_phase != Reserved) {
                return "No releasable reservation. Repeated cleanup never returns extra items.";
            }
            EquipmentBattleCampaignBehavior? combat = EquipmentBattleCampaignBehavior.Current();
            if (combat != null && combat.HasCommitment) {
                return "Combat ownership is committed or uncertain. Cleanup cannot return combat equipment; load the original test save.";
            }
            if (!ReferencesAreValid() || _owner != party.Party) {
                return "Stored item/modifier or owner references do not match. No items returned; load the original test save.";
            }
            var plan = new EquipmentPreparationPlan(GetKey(_firstSword), GetKey(_secondSword),
                Count(party.ItemRoster, _firstSword), Count(party.ItemRoster, _secondSword));
            _phase = RecoveryRequired;
            EquipmentTransferResult result = Transfer(party.ItemRoster, plan, 1, out error);
            if (result == EquipmentTransferResult.Success) {
                _phase = Returned;
                return "Returned the two reserved swords, including their modifiers. This scenario cannot be prepared again.";
            }
            if (result == EquipmentTransferResult.RecoveryRequired) {
                _fault = error;
            }
            else {
                _phase = Reserved;
            }
            return error;
        }

        /// <summary>Reports stored ownership and snapshot balances; inventory changes are not automatically repaired.</summary>
        internal string Describe() {
            var text = new StringBuilder($"schema={_schema}; phase={_phase} (0=empty, 1=reserved, 2=returned, 3=recovery); debug={WarAndEconomy.Diagnostics.DebugMutationAccess.IsEnabled}\n");
            text.AppendLine("Fixed two-soldier prototype. Combat requires explicit opt-in; upgrades are not integrated.");
            if (_phase == Empty) {
                return text.Append("No prototype scenario.").ToString();
            }
            if (!string.IsNullOrEmpty(_fault)) {
                text.AppendLine(_fault);
            }
            CharacterObject? troop = _troop;
            PartyBase? owner = _owner;
            text.AppendLine("troop=" + (troop != null ? troop.StringId : "<missing>"));
            text.AppendLine("owner=" + (owner != null ? owner.Id.ToString() : "<missing>"));
            text.AppendLine($"soldier 1: {_firstItemId} {DisplayModifier(_firstModifierId)}");
            text.AppendLine($"soldier 2: {_secondItemId} {DisplayModifier(_secondModifierId)}");
            if (!ReferencesAreValid()) {
                return text.Append("ERROR: stored item/modifier references are missing or inconsistent. No automatic replacement.").ToString();
            }
            MobileParty? party = MobileParty.MainParty;
            if (party == null || party.Party != owner) {
                return text.Append("ERROR: main party does not match the reservation owner.").ToString();
            }
            if (_phase == RecoveryRequired) {
                return text.Append("Inventory ownership is uncertain. No balance or automatic return is claimed.").ToString();
            }
            int held = _phase == Reserved ? 1 : 0;
            EquipmentBattleCampaignBehavior? combat = EquipmentBattleCampaignBehavior.Current();
            int firstHeld = held, secondHeld = held;
            if (held != 0 && combat != null && combat.HasCommitment) {
                if (combat.HasFault) {
                    return text.Append("Combat ownership is uncertain. No balance or automatic return is claimed; load the original test save.").ToString();
                }
                firstHeld = combat.HeldCount(0);
                secondHeld = combat.HeldCount(1);
                text.AppendLine("After combat, transferred swords may be in the loot screen or another party; see the combat ledger below.");
            }
            long firstObserved = (long)Count(party.ItemRoster, _firstSword) + firstHeld;
            long secondObserved = (long)Count(party.ItemRoster, _secondSword) + secondHeld;
            text.AppendLine($"Sword 1: inventory+reserved={firstObserved}; setup baseline={_firstBaseline}");
            text.AppendLine($"Sword 2: inventory+reserved={secondObserved}; setup baseline={_secondBaseline}");
            text.AppendLine("Baselines are snapshots, not a proof of duplication: buying/selling also changes them.");
            if (troop != null) {
                int index = party.MemberRoster.FindIndexOfTroop(troop);
                bool rosterMatches = index >= 0 && party.MemberRoster.GetElementNumber(index) == 2
                    && party.MemberRoster.GetElementWoundedNumber(index) == 0;
                text.AppendLine("Two healthy original-type troops still present: " + rosterMatches);
            }
            return text.ToString();
        }

        /// <summary>True when this campaign already holds a legacy reservation, a returned pair, or a fault.</summary>
        internal bool HasCommitment => _phase != Empty || !string.IsNullOrEmpty(_fault);

        /// <summary>Checks debug mode and requires an idle campaign map to avoid temporary screen inventories.</summary>
        internal bool CanMutate(out MobileParty? party, out string error) {
            party = MobileParty.MainParty;
            error = "";
            Game? game = Game.Current;
            if (!WarAndEconomy.Diagnostics.DebugMutationAccess.IsEnabled || game == null || !game.CheatMode) {
                error = "Enable cheat mode and run wae.debug on explicitly first.";
            }
            else if (_isMutating) {
                error = "A prototype inventory transfer is already in progress.";
            }
            else if (Campaign.Current == null || party == null || party.MapEvent != null
                || Mission.Current != null || !(game.GameStateManager.ActiveState is MapState)) {
                error = "Use this command on the idle campaign map, outside battles, missions, inventory, and party screens.";
            }
            return error.Length == 0;
        }

        /// <summary>Uses exact stored equipment elements and blocks reentrant console mutations during inventory callbacks.</summary>
        private EquipmentTransferResult Transfer(ItemRoster inventory, EquipmentPreparationPlan plan, int delta, out string error) {
            _isMutating = true;
            try {
                return EquipmentTransfer.Apply(plan, delta,
                    key => Count(inventory, key == plan.First ? _firstSword : _secondSword),
                    (key, amount) => inventory.AddToCounts(key == plan.First ? _firstSword : _secondSword, amount),
                    out error);
            }
            finally {
                _isMutating = false;
            }
        }

        /// <summary>Checks references against the saved identity strings instead of substituting another item.</summary>
        private bool ReferencesAreValid() {
            return _firstSword.Item != null && _secondSword.Item != null
                && _owner != null && _troop != null
                && _firstItemId != _secondItemId
                && GetKey(_firstSword) == new SwordKey(_firstItemId, _firstModifierId)
                && GetKey(_secondSword) == new SwordKey(_secondItemId, _secondModifierId);
        }

        /// <summary>Clears references only after a refused or fully compensated preparation.</summary>
        private void ClearUncommittedReservation() {
            _phase = Empty;
            _owner = null;
            _troop = null;
            _firstSword = default;
            _secondSword = default;
            _firstItemId = _firstModifierId = _secondItemId = _secondModifierId = _fault = "";
            _firstBaseline = _secondBaseline = 0;
        }

        /// <summary>Counts an exact item/modifier pair without resolving another base-item stack.</summary>
        internal static int Count(ItemRoster inventory, EquipmentElement sword) {
            foreach (ItemRosterElement entry in inventory) {
                if (entry.EquipmentElement.IsEqualTo(sword)) {
                    return entry.Amount;
                }
            }
            return 0;
        }

        /// <summary>Exposes only a valid live reservation to the opt-in combat adapter.</summary>
        internal bool TryGetReservation(out PartyBase? owner, out CharacterObject? troop,
            out EquipmentElement first, out EquipmentElement second) {
            owner = _owner;
            troop = _troop;
            first = _firstSword;
            second = _secondSword;
            return _phase == Reserved && _schema == CurrentSchema && ReferencesAreValid();
        }

        /// <summary>Reads stable item and modifier IDs, keeping missing items visibly invalid.</summary>
        private static SwordKey GetKey(EquipmentElement element) {
            ItemObject? item = element.Item;
            ItemModifier? modifier = element.ItemModifier;
            return new SwordKey(item != null ? item.StringId : "", modifier != null ? modifier.StringId : "");
        }

        /// <summary>Restricts preparation to ordinary pickable one-handed swords.</summary>
        internal static bool IsEligible(EquipmentElement element) {
            ItemObject? item = element.Item;
            if (item == null || (item.ItemFlags & ItemFlags.CannotBePickedUp) != 0) {
                return false;
            }
            WeaponComponentData? weapon = item.PrimaryWeapon;
            return weapon != null && weapon.WeaponClass == WeaponClass.OneHandedSword;
        }

        /// <summary>Displays an unmodified item using the console's explicit no-modifier token.</summary>
        private static string DisplayModifier(string modifierId) {
            return string.IsNullOrEmpty(modifierId) ? "none" : modifierId;
        }
    }
}
