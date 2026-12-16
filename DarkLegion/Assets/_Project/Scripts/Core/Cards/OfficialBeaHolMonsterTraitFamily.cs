using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>RD-18 §6.7·§6.9의 공식 BEA·HOL 특성을 IMP-090 묶기 경로에 제공한다.</summary>
    public sealed class OfficialBeaHolMonsterTraitFamily : IOfficialMonsterTraitFamily
    {
        internal const string Id = "IMP-091";
        public string WorkId => Id;

        public static IReadOnlyCollection<string> AssignedEffectIds { get; } = Array.AsReadOnly(
            "NM05 NM06 NM07 NM09 NM14 NM15 TP01 TP02 TP03.A TP03.B EV01 EV02 EV03 EV04 EV05 EV06 EV07.A EV07.B"
                .Split(' ').Select(code => "EFF.MON.BEA." + code)
                .Concat("NM06 NM07 NM08 NM09 NM10 NM11 NM12 NM13 NM14 NM15 TP01.A TP01.B TP02.A TP02.B TP03.A TP03.B"
                    .Split(' ').Select(code => "EFF.MON.HOL." + code)).ToArray());

        public IOfficialMonsterTraitExtension TryBind(DataRow effect, Func<string, string, DataRow> lookup)
        {
            string id = effect?.Str("id");
            if (!AssignedEffectIds.Contains(id)) return null;
            var errors = new List<DataValidationError>();
            MonsterTraitSchema.ValidateBeaEffectContract(id, effect, errors);
            MonsterTraitSchema.ValidateHolEffectContract(id, effect, errors);
            CompositeEffectSchema.Validate(id, effect, errors);
            if (errors.Count > 0)
                throw new OfficialCombatDataException(SchemaTableNames.EffectDef, id, "id", errors[0].ToString());
            return new Binding(OfficialMonsterTrait.FromBeaHolRow(effect));
        }

        internal sealed class Binding : IOfficialMonsterTraitExtension
        {
            internal OfficialMonsterTrait Trait { get; }
            public string EffectId => Trait.EffectId;
            internal Binding(OfficialMonsterTrait trait) => Trait = trait;
            public void Attach(BattleContext ctx, RuntimeMonster owner) => OfficialMonsterTraitRuntime.Attach(ctx, owner, Trait);
        }
    }
}
