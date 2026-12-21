using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.SaveSystem;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>The persisted lifecycle state of one tracked soldier record.</summary>
    /// <remarks>
    /// Member names are part of the save contract: the engine stores enum values by member name
    /// (R6 В§3.1), so renaming a member breaks existing saves and needs a schema decision.
    /// </remarks>
    public enum IndividualSoldierState {
        Healthy = 0,
        Wounded = 1,
        DeadPendingLoot = 2,
        Transferred = 3,
        Discarded = 4,
        Uncertain = 5
    }

    /// <summary>The flat persisted record of the individual-equipment registry.</summary>
    /// <remarks>
    /// This struct is the single save carrier of the registry; the behavior stores its fields
    /// through <c>SyncData</c> and the definer registers it so the engine can serialize the
    /// container of soldier records referenced by <see cref="Records"/>.
    /// </remarks>
    public struct IndividualStateRecord {
        /// <summary>The save schema version; only <c>1</c> is supported.</summary>
        [SaveableField(1)]
        public int Schema;

        /// <summary>The control scenario ID; empty or null only while the profile is disabled.</summary>
        [SaveableField(2)]
        public string? ScenarioId;

        /// <summary>The next unused positive soldier ID.</summary>
        [SaveableField(3)]
        public int NextSoldierId;

        /// <summary>Set while a battle started by this registry has not settled yet.</summary>
        [SaveableField(4)]
        public bool BattlePending;

        /// <summary>The blocking fault text; empty while the registry is healthy.</summary>
        [SaveableField(5)]
        public string Fault;

        /// <summary>The persisted soldier records; an empty list is valid.</summary>
        [SaveableField(6)]
        public List<IndividualSoldierRecord> Records;

        /// <summary>The registry revision; every committed mutation advances it by one.</summary>
        [SaveableField(7)]
        public long Revision;
    }

    /// <summary>One exact worn item slot of a soldier record, with control identity strings.</summary>
    /// <remarks>
    /// The live <c>EquipmentElement</c> keeps the physical item and modifier; the string IDs are
    /// control values only and must never replace the element. An empty saved element or a
    /// missing modifier while the control IDs are non-empty is a load error, not a repair case.
    /// </remarks>
    public sealed class PersonalEquipmentSlot {
        /// <summary>Creates an empty slot.</summary>
        public PersonalEquipmentSlot() {
        }

        /// <summary>Creates one slot with its live element and control IDs.</summary>
        /// <param name="slotIndex">The zero-based equipment index in 0..11.</param>
        /// <param name="element">The worn element; its item may be null only for a genuinely empty slot.</param>
        /// <param name="itemId">The control item string ID, empty for an empty slot.</param>
        /// <param name="modifierId">The control modifier string ID, empty for no modifier.</param>
        public PersonalEquipmentSlot(int slotIndex, EquipmentElement element, string itemId, string modifierId) {
            SlotIndex = slotIndex;
            Element = element;
            ItemId = itemId;
            ModifierId = modifierId;
        }

        /// <summary>The zero-based equipment index this slot fills.</summary>
        [SaveableProperty(1)]
        public int SlotIndex { get; set; }

        /// <summary>The live worn element; the single physical ownership of the item.</summary>
        [SaveableProperty(2)]
        public EquipmentElement Element { get; set; }

        /// <summary>The control item string ID; empty only for a genuinely empty slot.</summary>
        [SaveableProperty(3)]
        public string ItemId { get; set; } = "";

        /// <summary>The control modifier string ID; empty for no modifier.</summary>
        [SaveableProperty(4)]
        public string ModifierId { get; set; } = "";
    }

    /// <summary>One persisted tracked soldier with its full personal kit slots.</summary>
    public sealed class IndividualSoldierRecord {
        /// <summary>Creates an empty record.</summary>
        public IndividualSoldierRecord() {
        }

        /// <summary>Creates one record with its identity and kit.</summary>
        /// <param name="soldierId">The persistent positive mod ID, never a roster or agent index.</param>
        /// <param name="troopId">The control string ID of the tracked troop type.</param>
        /// <param name="state">The persisted lifecycle state.</param>
        /// <param name="slots">The exact worn slots; an empty list is valid for an unequipped recruit.</param>
        /// <param name="lastMutationId">The ID of the last committed operation touching this record.</param>
        public IndividualSoldierRecord(int soldierId, string troopId, IndividualSoldierState state,
            List<PersonalEquipmentSlot> slots, long lastMutationId) {
            SoldierId = soldierId;
            TroopId = troopId;
            State = state;
            Slots = slots;
            LastMutationId = lastMutationId;
        }

        /// <summary>The persistent positive record ID.</summary>
        [SaveableProperty(1)]
        public int SoldierId { get; set; }

        /// <summary>The control string ID of the tracked troop type.</summary>
        [SaveableProperty(2)]
        public string TroopId { get; set; } = "";

        /// <summary>The persisted lifecycle state.</summary>
        [SaveableProperty(3)]
        public IndividualSoldierState State { get; set; }

        /// <summary>The exact worn slots in any order; duplicates are a load error.</summary>
        [SaveableProperty(4)]
        public List<PersonalEquipmentSlot> Slots { get; set; } = new();

        /// <summary>The ID of the last committed operation; guards against duplicate commits.</summary>
        [SaveableProperty(5)]
        public long LastMutationId { get; set; }
    }
}
