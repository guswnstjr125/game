using System;
using DarkLegion.Core;
using UnityEngine;

namespace DarkLegion.UI
{
    /// <summary>
    /// 레거시 1층 노드 1 전투를 혼자 연다 (에디터 메뉴 "DarkLegion/1층 노드 1 전투"). 공식 화면은 쓰지 않는다.
    /// 예전에는 <see cref="BattleScreenView"/>가 스스로 만들었으나, 공식 화면 코드에 RunFlow 호출이 남지 않게 옮겼다 (#246).
    /// </summary>
    public sealed class FirstNecBattleStarter : MonoBehaviour
    {
        void Awake()
        {
            var view = gameObject.AddComponent<BattleScreenView>();
            try
            {
                var data = BattleScreenView.LoadData();
                view.Attach(BattleScreenSession.StartFirstNecBattle(GameDataLoader.Load(data), DateTime.UtcNow.Ticks, tutorialEnabled: true), data, null);
            }
            catch (Exception ex)
            {
                view.OpenError = ex.Message;
            }
        }
    }
}
