namespace DarkLegion.Core
{
    /// <summary>
    /// 난이도 정의 ID (`RD-13` D01·D02, `RD-18` 부록 §7). MVP는 기본 난이도 `DIFF.NORMAL`(일반) 하나만 쓰며
    /// 적 수치 배율은 항등이다. 추가 난이도·선택·해금은 후속 범위다 (IMP-033B A-03, 2026-12-12 사용자 승인).
    /// </summary>
    public static class RunDifficulty
    {
        public const string NormalId = "DIFF.NORMAL";
        public const string NormalDisplayName = "일반";
    }
}
