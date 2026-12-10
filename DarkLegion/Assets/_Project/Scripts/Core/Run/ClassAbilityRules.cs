namespace DarkLegion.Core
{
    public enum ClassAbility
    {
        Sacrifice,
        Fusion,
        Evolution,
        CombatHeal,
        Revive
    }

    /// <summary>효과 소유 클래스의 권한 (RP-06 F107·F108·F113, RD08-P01~P07).</summary>
    public static class ClassAbilityRules
    {
        public static bool Allows(string ownerClassId, ClassAbility ability)
        {
            switch (ability)
            {
                case ClassAbility.Sacrifice: return ownerClassId == "NEC" || ownerClassId == "NEU";
                case ClassAbility.Fusion: return ownerClassId == "ELE" || ownerClassId == "NEU";
                case ClassAbility.Evolution: return ownerClassId == "BEA" || ownerClassId == "NEU";
                case ClassAbility.CombatHeal: return ownerClassId == "HOL" || ownerClassId == "NEU";
                case ClassAbility.Revive: return ownerClassId == "HOL";
                default: return false;
            }
        }

        /// <summary>공용 조건부 플레이어 회복은 전용 능력 사건을 조건으로 삼을 수 없다 (RD08-P05).</summary>
        public static bool AllowsCommonConditionalPlayerRecovery(ClassAbility? requiredClassAbility) =>
            !requiredClassAbility.HasValue;
    }
}
