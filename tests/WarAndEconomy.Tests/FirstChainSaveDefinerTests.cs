using System;
using System.Reflection;
using TaleWorlds.SaveSystem;
using WarAndEconomy.Equipment.Individual;
using WarAndEconomy.Save;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the save type contract of the P3 registry types without the native serializer.</summary>
    /// <remarks>
    /// The engine builds one definer instance per assembly automatically and resolves types by
    /// their registrations; a real round-trip belongs to the in-game acceptance (R6 В§7). These
    /// tests pin the local member IDs and the definer base so a refactor cannot silently drop a
    /// registration that would only fail at save time inside the game.
    /// </remarks>
    public class FirstChainSaveDefinerTests {
        /// <summary>Keeps the project base ID away from every checked game and DLC range.</summary>
        [Fact]
        public void Definer_BaseId_StaysInReservedRange() {
            Assert.Equal(612600, FirstChainSaveDefiner.SaveBaseId);
        }

        /// <summary>The definer stays concrete so the engine can instantiate it automatically.</summary>
        [Fact]
        public void Definer_IsConcreteWithParameterlessConstructor() {
            Type type = typeof(FirstChainSaveDefiner);
            Assert.False(type.IsAbstract);
            ConstructorInfo? constructor = type.GetConstructor(Type.EmptyTypes);
            Assert.NotNull(constructor);
            Assert.True(typeof(SaveableTypeDefiner).IsAssignableFrom(type));
        }

        /// <summary>Every persisted soldier record member keeps a stable local number.</summary>
        [Fact]
        public void SoldierRecord_Members_HaveStableLocalIds() {
            Assert.Equal((short)1, GetPropertyId(typeof(IndividualSoldierRecord), nameof(IndividualSoldierRecord.SoldierId)));
            Assert.Equal((short)2, GetPropertyId(typeof(IndividualSoldierRecord), nameof(IndividualSoldierRecord.TroopId)));
            Assert.Equal((short)3, GetPropertyId(typeof(IndividualSoldierRecord), nameof(IndividualSoldierRecord.State)));
            Assert.Equal((short)4, GetPropertyId(typeof(IndividualSoldierRecord), nameof(IndividualSoldierRecord.Slots)));
            Assert.Equal((short)5, GetPropertyId(typeof(IndividualSoldierRecord), nameof(IndividualSoldierRecord.LastMutationId)));
        }

        /// <summary>Every persisted slot member keeps a stable local number.</summary>
        [Fact]
        public void PersonalEquipmentSlot_Members_HaveStableLocalIds() {
            Assert.Equal((short)1, GetPropertyId(typeof(PersonalEquipmentSlot), nameof(PersonalEquipmentSlot.SlotIndex)));
            Assert.Equal((short)2, GetPropertyId(typeof(PersonalEquipmentSlot), nameof(PersonalEquipmentSlot.Element)));
            Assert.Equal((short)3, GetPropertyId(typeof(PersonalEquipmentSlot), nameof(PersonalEquipmentSlot.ItemId)));
            Assert.Equal((short)4, GetPropertyId(typeof(PersonalEquipmentSlot), nameof(PersonalEquipmentSlot.ModifierId)));
        }

        /// <summary>Every persisted registry field keeps a stable local number.</summary>
        [Fact]
        public void StateRecord_Fields_HaveStableLocalIds() {
            Assert.Equal((short)1, GetFieldId(typeof(IndividualStateRecord), nameof(IndividualStateRecord.Schema)));
            Assert.Equal((short)2, GetFieldId(typeof(IndividualStateRecord), nameof(IndividualStateRecord.ScenarioId)));
            Assert.Equal((short)3, GetFieldId(typeof(IndividualStateRecord), nameof(IndividualStateRecord.NextSoldierId)));
            Assert.Equal((short)4, GetFieldId(typeof(IndividualStateRecord), nameof(IndividualStateRecord.BattlePending)));
            Assert.Equal((short)5, GetFieldId(typeof(IndividualStateRecord), nameof(IndividualStateRecord.Fault)));
            Assert.Equal((short)6, GetFieldId(typeof(IndividualStateRecord), nameof(IndividualStateRecord.Records)));
            Assert.Equal((short)7, GetFieldId(typeof(IndividualStateRecord), nameof(IndividualStateRecord.Revision)));
        }

        /// <summary>Reads the local member ID from the saveable attribute of one property.</summary>
        private static short GetPropertyId(Type type, string memberName) {
            PropertyInfo? property = type.GetProperty(memberName);
            Assert.NotNull(property);
            SaveablePropertyAttribute? attribute = (SaveablePropertyAttribute?)Attribute.GetCustomAttribute(property,
                typeof(SaveablePropertyAttribute));
            Assert.NotNull(attribute);
            return attribute.LocalSaveId;
        }

        /// <summary>Reads the local member ID from the saveable attribute of one field.</summary>
        private static short GetFieldId(Type type, string memberName) {
            FieldInfo? field = type.GetField(memberName);
            Assert.NotNull(field);
            SaveableFieldAttribute? attribute = (SaveableFieldAttribute?)Attribute.GetCustomAttribute(field,
                typeof(SaveableFieldAttribute));
            Assert.NotNull(attribute);
            return attribute.LocalSaveId;
        }
    }
}
