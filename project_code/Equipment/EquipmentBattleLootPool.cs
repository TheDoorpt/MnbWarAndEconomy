using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using GameEquipment = TaleWorlds.Core.Equipment;

namespace WarAndEconomy.Equipment {
    /// <summary>Identifies a scene participant within the supported one-party-per-side battle.</summary>
    internal readonly record struct LootBodyKey(BattleSideEnum Side, int Seed);

    /// <summary>Identifies a confirmed death and its optional persistent personal-sword slot.</summary>
    internal readonly record struct LootBody(LootBodyKey Key, int SoldierSlot = -1);

    /// <summary>Preserves one actual equipment instance and its optional personal-sword ownership.</summary>
    internal readonly record struct LootPoolItem(EquipmentElement Element, int SoldierSlot = -1);

    /// <summary>Snapshots actual spawn equipment and builds loot only for confirmed dead participants.</summary>
    /// <remarks>Runtime snapshots are discarded on load; interrupted scenes must not be resumed.</remarks>
    internal sealed class EquipmentBattleLootPool {
        private readonly Dictionary<LootBodyKey, GameEquipment> _equipment = new();

        /// <summary>Captures the first confirmed spawn of a participant without changing shared templates.</summary>
        /// <returns>False for a repeated spawn of an already captured participant.</returns>
        internal bool Capture(LootBodyKey key, GameEquipment equipment) {
            if ((key.Side != BattleSideEnum.Attacker && key.Side != BattleSideEnum.Defender) || key.Seed <= 0) {
                throw new InvalidOperationException("A loot participant requires a battle side and a positive descriptor.");
            }
            if (_equipment.ContainsKey(key)) {
                return false;
            }
            _equipment.Add(key, equipment.Clone());
            return true;
        }

        /// <summary>Forgets all scene-local snapshots before another battle or a campaign load.</summary>
        internal void Clear() => _equipment.Clear();

        /// <summary>Extracts each dead participant's captured slots once, retaining exact item modifiers.</summary>
        /// <param name="bodies">Confirmed deaths only; wounded and living participants must not be included.</param>
        /// <returns>The shared pool, including zero items when there are no eligible deaths.</returns>
        /// <exception cref="InvalidOperationException">A death is duplicated or has no confirmed spawn snapshot.</exception>
        internal IReadOnlyList<LootPoolItem> Build(IReadOnlyList<LootBody> bodies) {
            var result = new List<LootPoolItem>();
            var seen = new HashSet<LootBodyKey>();
            foreach (LootBody body in bodies) {
                if (!seen.Add(body.Key) || body.SoldierSlot < -1 || body.SoldierSlot > 1) {
                    throw new InvalidOperationException("Duplicated or invalid loot casualty.");
                }
                if (!_equipment.TryGetValue(body.Key, out GameEquipment? equipment) || equipment == null) {
                    throw new InvalidOperationException($"Missing actual equipment for casualty {body.Key}.");
                }
                // Enum aliases repeat slots, and NumEquipmentSetSlots is an exclusive upper bound.
                for (int index = 0; index < (int)EquipmentIndex.NumEquipmentSetSlots; index++) {
                    EquipmentElement element = equipment[index];
                    ItemObject? item = element.Item;
                    if (item == null || element.IsEmpty || (item.ItemFlags & ItemFlags.CannotBePickedUp) != 0) {
                        continue;
                    }
                    int soldierSlot = index == (int)EquipmentIndex.Weapon0 ? body.SoldierSlot : -1;
                    result.Add(new LootPoolItem(element, soldierSlot));
                }
            }
            return result;
        }
    }
}
