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
            var battle = Create(combat, combat.Encounter(encounterId), seed, ids);
            var topIds = new System.Collections.Generic.List<string>();
            foreach (var pool in catalog.Schema.RowsOf(SchemaTableNames.PoolDef))
            {
                string pid = pool.Str("id");
                if (pid == null || !pid.StartsWith("POOL.TOP.", StringComparison.Ordinal)) continue;
                var entries = OfficialRows.List(pool, "entries");
                if (entries == null) continue;
                foreach (object item in entries)
                    if (item is string cid && !string.IsNullOrWhiteSpace(cid)) topIds.Add(cid);
            }
            battle.SetOfficialTopCardIds(topIds);
            return battle;
        }

        /// <summary>변환된 공식 카탈로그와 인카운터로 전투를 만든다. 테스트 전용 합성 인카운터도 이 경로를 쓴다.</summary>
        internal static BattleContext Create(OfficialCombatCatalog combat, OfficialEncounterDef encounter, int seed, BattleIdRegistry ids = null)
        {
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

            var formation = encounter.EnemyIds.Select(CreateEnemy).ToArray();
            battle.InitializeEnemyFormation(formation);
            // 레거시 편성은 보스전 하수인 배치 실패를 무시하고 칸이 넘친 활성 적을 대기열로 보낸다.
            // 공식 경로는 `enemyIds` 전원이 활성 배치되어야 하며, 아니면 부분 초기화 전투를 돌려주지 않는다 (PM-FIX-01 FIX-06).
            var unplaced = formation.FirstOrDefault(e => !battle.Enemies.Contains(e));
            if (unplaced != null)
                throw new InvalidOperationException($"공식 인카운터 {encounter.Id}의 초기 활성 적 {unplaced.DataId}를 배치할 수 없습니다.");
            foreach (string id in encounter.QueueEnemyIds)
            {
                if (!battle.TryEnqueueReserveEnemy(CreateEnemy(id)))
                    throw new InvalidOperationException($"공식 인카운터 {encounter.Id}의 대기 적 {id}를 등록할 수 없습니다.");
            }
            return battle;
        }
    }
}
