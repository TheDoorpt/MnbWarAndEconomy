using TaleWorlds.Core;
using WarAndEconomy.Equipment;
using Xunit;
using GameEquipment = TaleWorlds.Core.Equipment;

namespace WarAndEconomy.Tests {
    /// <summary>Checks actual managed equipment cloning without running a scene or the native engine.</summary>
    public class EquipmentBattleEquipmentTests {
        /// <summary>Keeps item and modifier references while leaving the source template and unrelated slots unchanged.</summary>
        [Fact]
        public void WithSword_PreservesModifierAndDoesNotMutateSource() {
            var original = new ItemObject("template_item");
            var personal = new ItemObject("personal_sword");
            var armor = new ItemObject("armor");
            var modifier = new ItemModifier();
            var source = new GameEquipment();
            source[EquipmentIndex.Weapon0] = new EquipmentElement(original);
            source[EquipmentIndex.Body] = new EquipmentElement(armor);
            var sword = new EquipmentElement(personal, modifier);
            GameEquipment result = EquipmentBattleEquipment.WithSword(source, sword);
            Assert.NotSame(source, result);
            Assert.Same(original, source[EquipmentIndex.Weapon0].Item);
            Assert.Same(personal, result[EquipmentIndex.Weapon0].Item);
            Assert.Same(modifier, result[EquipmentIndex.Weapon0].ItemModifier);
            Assert.Same(armor, result[EquipmentIndex.Body].Item);
            Assert.True(EquipmentBattleEquipment.HasSword(result, sword));
            Assert.False(EquipmentBattleEquipment.HasSword(result, new EquipmentElement(personal)));
        }
    }
}
