using System;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>공식 인카운터를 Core 전투 상태로 초기화한다.</summary>
    public static class OfficialCombatSession
    {
        public static BattleContext Create(OfficialCatalog catalog, string encounterId, int seed, BattleIdRegistry ids = null)
        {
            var combat = OfficialCombatCatalog.Create(catalog);
            var encounter = combat.Encounter(encounterId);
            var battle = new BattleContext(seed)
            {
                BattleFloor = encounter.Floor,
                BattleNodeKind = encounter.Kind switch
                {
                    OfficialEncounterKind.Boss => NodeKind.Boss,
                    OfficialEncounterKind.Elite => NodeKind.Elite,
                    _ => NodeKind.Battle
                }
            };
            if (ids != null) battle.AttachIdRegistry(ids);
            battle.OfficialCombat = new OfficialEnemyRuntime(combat, encounter);
            RuntimeEnemy CreateEnemy(string id) => battle.OfficialCombat.CreateEnemy(id);

            battle.InitializeEnemyFormation(encounter.EnemyIds.Select(CreateEnemy).ToArray());
            foreach (string id in encounter.QueueEnemyIds)
            {
                if (!battle.TryEnqueueReserveEnemy(CreateEnemy(id)))
                    throw new InvalidOperationException($"공식 인카운터 {encounterId}의 대기 적 {id}를 등록할 수 없습니다.");
            }
            return battle;
        }
    }
}
