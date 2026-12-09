namespace DarkLegion.Core
{
    /// <summary>
    /// 지금 실행 중인 효과의 출처. 상태 변경 사건에 원천·행위자·카드를 싣는다 (`RD-10` §10).
    /// 큐에 넣을 때 붙들어 두었다가 실행할 때 되살리므로 지연 실행 효과도 같은 출처를 쓴다.
    /// </summary>
    internal sealed class StatusOrigin
    {
        public BattleEventSource Source;
        public RuntimeUnit Actor;
        public int? CardInstanceId;
    }
}
