using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.SaveSystem;
using WarAndEconomy.Economy.FirstChain;
using WarAndEconomy.Equipment.Individual;

namespace WarAndEconomy.Save {
    /// <summary>Registers the first-chain save types on the dedicated WarAndEconomy type-ID base.</summary>
    /// <remarks>
    /// The engine creates one instance of every non-abstract <see cref="SaveableTypeDefiner"/>
    /// automatically (R6 В§2.2), so this class must stay concrete and keep its parameterless
    /// constructor. Local IDs follow the plan В§6.7 table; the base 612600 avoids every checked
    /// game and DLC range (R6 В§2.4). Never reuse an ID for a different type or an enum member.
    /// </remarks>
    public sealed class FirstChainSaveDefiner : SaveableTypeDefiner {
        /// <summary>The fixed absolute base of all WarAndEconomy save type IDs (R6 В§2.4).</summary>
        internal const int SaveBaseId = 612600;

        /// <summary>Creates the definer with the project's reserved base ID.</summary>
        public FirstChainSaveDefiner() : base(SaveBaseId) {
        }

        /// <summary>Registers the plain classes stored inside behavior sync records.</summary>
        /// <param name="context">The definition context supplied by the engine; never used directly.</param>
        /// <remarks>
        /// <c>null</c> is the engine's standard object resolver (R6 В§7); no custom resolution is
        /// required because every referenced game type is already registered by the game itself.
        /// </remarks>
        protected override void DefineClassTypes() {
            AddClassDefinition(typeof(IndividualSoldierRecord), 6, null);
            AddClassDefinition(typeof(PersonalEquipmentSlot), 7, null);
            AddClassDefinition(typeof(SmithyStockEntry), 8, null);
        }

        /// <summary>Registers the flat struct that carries the persisted registry state.</summary>
        /// <param name="context">The definition context supplied by the engine.</param>
        protected override void DefineStructTypes() {
            AddStructDefinition(typeof(IndividualStateRecord), 1, null);
            AddStructDefinition(typeof(SmithyStateRecord), 2, null);
            AddStructDefinition(typeof(SupplyStateRecord), 3, null);
        }

        /// <summary>Registers the soldier-state enum by its stable member names.</summary>
        /// <param name="context">The definition context supplied by the engine.</param>
        protected override void DefineEnumTypes() {
            AddEnumDefinition(typeof(IndividualSoldierState), 21, null);
            AddEnumDefinition(typeof(SmithyPhase), 22, null);
            AddEnumDefinition(typeof(SupplyPhase), 23, null);
        }

        /// <summary>Registers the flat containers used inside behavior records.</summary>
        /// <param name="context">The definition context supplied by the engine.</param>
        protected override void DefineContainerDefinitions() {
            ConstructContainerDefinition(typeof(List<IndividualSoldierRecord>));
            ConstructContainerDefinition(typeof(List<PersonalEquipmentSlot>));
            ConstructContainerDefinition(typeof(List<SmithyStockEntry>));
        }
    }
}
