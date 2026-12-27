using System.Collections.Generic;

namespace DarkLegion.Core
{
    /// <summary>
    /// 런 시작·해금 스냅샷 전달용 인메모리 DTO (LG-05: 레거시 meta.json 직렬화·MetaSaveJson·TutorialDone·정산 영수증 제거).
    /// 공식 프로필 영속화는 <see cref="OfficialProfileFileStore"/>(<c>official_profile_v3.json</c>),
    /// 공식 튜토리얼 상태는 <see cref="AppSettingsStore"/>(<c>settings.json</c>)가 단일 권위다.
    /// </summary>
    public sealed class MetaSaveDTO
    {
        public int SaveVersion = 1;
        public List<string> UnlockedClasses = new List<string>();
        public List<string> PermanentUnlocks = new List<string>();
        public int MetaSoul;
        public int MetaSigil;
        public List<string> UnlockedCards = new List<string>();
        public List<string> UnlockedRelics = new List<string>();
        public Dictionary<string, bool> AchievementFlags = new Dictionary<string, bool>();
        public string LastSettledRunId;
        public MetaStatsDTO Stats = new MetaStatsDTO();
        public static MetaSaveDTO New() => new MetaSaveDTO();
    }

    public sealed class MetaStatsDTO
    {
        public int[] FloorClearCount = new int[5];
        public int TotalSacrifice;
        public int TotalFusion;
        public int TotalExecuteKill;
        public int TotalBurnDamage;
        public int TotalPoisonDamage;
        public Dictionary<string, int> ClassWins = new Dictionary<string, int>();
        public string LastClass;
    }
}
