using TaleWorlds.Core;
using GameEquipment = TaleWorlds.Core.Equipment;

namespace WarAndEconomy.Equipment {
    /// <summary>Builds and verifies personal sword overrides without mutating troop templates.</summary>
    internal static class EquipmentBattleEquipment {
        /// <summary>Clones selected equipment, replaces slot zero, and removes other template one-handed swords.</summary>
        internal static GameEquipment WithSword(GameEquipment selected, EquipmentElement sword) {
            GameEquipment result = selected.Clone();
            for (int index = 0; index < 5; index++) {
                ItemObject? item = result[index].Item;
                if (item != null) {
                    WeaponComponentData? weapon = item.PrimaryWeapon;
                    if (weapon != null && weapon.WeaponClass == WeaponClass.OneHandedSword) {
                        result[index] = default;
                    }
                }
            }
            result[EquipmentIndex.Weapon0] = sword;
            return result;
        }

        /// <summary>Requires the exact item/modifier pair in slot zero and no additional one-handed sword.</summary>
        internal static bool HasSword(GameEquipment equipment, EquipmentElement sword) {
            if (!equipment[EquipmentIndex.Weapon0].IsEqualTo(sword)) {
                return false;
            }
            for (int index = 1; index < 5; index++) {
                ItemObject? item = equipment[index].Item;
                if (item != null) {
                    WeaponComponentData? weapon = item.PrimaryWeapon;
                    if (weapon != null && weapon.WeaponClass == WeaponClass.OneHandedSword) {
                        return false;
                    }
                }
            }
            return true;
        }
    }
}
