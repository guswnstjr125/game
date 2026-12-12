using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// 런타임 유물의 전투 동작 (`24` §1, `41` §2.3). 전투를 만들 때 ctx.Relics를 보고 TriggerBus 등에 붙는다.
    /// REL_BOSS_2F는 1단계에서 지급·표시만 한다 (D-69).
    /// </summary>
    public static class RelicEffects
    {
        public static readonly IReadOnlyList<string> Implemented = new[]
        {
            "REL_BLOOD_CHALICE", "REL_BOSS_1F", "REL_COM_001", "REL_COM_002", "REL_COM_003", "REL_UNC_001", "REL_UNC_002", "REL_UNC_003",
            "REL_CORRUPT_CHALICE", "REL_ABYSS_HEART", "REL_FORBIDDEN_CANDLE", "REL_CURSED_SKULL", "REL_BOSS_2F", "REL_BOSS_3F", "REL_BOSS_4F", "REL_BOSS_5F", "REL_RARE_001", "REL_RARE_002", "REL_RARE_003", "REL_LEG_001"
        };

        public const double GloveChance = 0.1;
        public const int CrystalShardDrawsPerTurn = 2;
        public const int SealMaxBonus = 3;
        public const int ClawMaxBonus = 5;

        public static void Attach(BattleContext ctx)
        {
            OfficialRelicEffects.Attach(ctx);
            var relics = new HashSet<string>(ctx.Relics);

            if (relics.Contains("REL_LEG_001"))
            {
                // FIX-014-02: 동기 상태 변경으로 Kill/Death 순서를 우회하지 않도록 Trigger 큐에 등록한다.
                ctx.Triggers.UnitDied += (c, dead, _) =>
                {
                    if (dead is RuntimeMonster && dead.Team == TeamType.Player)
                        c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "DeathCrownCharge",
                            x => x.PendingDeathCrownDamage = System.Math.Min(9, x.PendingDeathCrownDamage + 3)));
                };
            }

            const string immortalCandle = "REL_RARE_001";
            if (relics.Contains(immortalCandle))
            {
                // MonsterEffects가 먼저 등록되므로 대천사의 부활 시도가 먼저 실행된다.
                ctx.Triggers.UnitDied += (c, dead, isSacrifice) =>
                {
                    if (isSacrifice || !(dead is RuntimeMonster ally) || ally.Team != TeamType.Player
                        || ally.IsToken || ally.SourceCard == null) return;

                    c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "ImmortalCandleRevive", battle =>
                    {
                        if (battle.RelicUsedThisRun.TryGetValue(immortalCandle, out bool used) && used) return;
                        // 기존 충돌 콘텐츠 (RD08-P07, RD-17 정리 대상): HP 1 유지, 실행은 공통 부활 Main.
                        if (battle.TryReviveAlly(ally, 1))
                            battle.RelicUsedThisRun[immortalCandle] = true;
                    }));
                };
            }

            if (relics.Contains("REL_BOSS_3F"))
            {
                ctx.Triggers.AllySummoned += (_, monster) =>
                {
                    if (!monster.IsToken && monster.SourceCard?.FromFusion == true)
                        monster.ApplySummonHealthBonus(5);
                };
            }

            bool cursedSkull = relics.Contains("REL_CURSED_SKULL");
            bool despairShard = relics.Contains("REL_BOSS_5F");
            if (cursedSkull || despairShard)
            {
                int trackedTurn = -1;
                var sacrificedCards = new HashSet<RuntimeCard>();
                ctx.Triggers.UnitDied += (c, dead, isSacrifice) =>
                {
                    if (!(dead is RuntimeMonster monster) || dead.Team != TeamType.Player) return;
                    bool firstDeath = trackedTurn != c.Turn;
                    if (firstDeath)
                    {
                        trackedTurn = c.Turn;
                        sacrificedCards.Clear();
                    }
                    // 두 유물이 이번 턴에 희생한 카드 인스턴스를 함께 제외한다.
                    if (isSacrifice && monster.SourceCard != null) sacrificedCards.Add(monster.SourceCard);
                    if (cursedSkull)
                        c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Draw, "CursedSkullDraw",
                            x => x.Player.Deck.Draw(1, card => !sacrificedCards.Contains(card))));
                    if (despairShard)
                        c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Draw, "DespairShardDraw", x =>
                        {
                            if (firstDeath) x.Player.CurrentCrystal++;
                            x.Player.Deck.Draw(1, card => !sacrificedCards.Contains(card));
                        }));
                };
            }

            // 피의 잔(D-04)·굶주린 자의 뼈(D-15)의 턴 첫 희생 Crystal은 RD08-D06으로 제거한다. 유물 재설계는 RD-17.

            if (relics.Contains("REL_COM_001") && ctx.Player != null)
            {
                // 낡은 뼈조각: 비용을 내서 0보다 크다가 0이 된 순간 +1, 턴당 1회
                int usedTurn = -1;
                ctx.Player.CrystalSpent += (before, after) =>
                {
                    if (before > 0 && after == 0 && usedTurn != ctx.Turn)
                    {
                        usedTurn = ctx.Turn;
                        ctx.Player.CurrentCrystal += 1;
                    }
                };
            }

            if (relics.Contains("REL_COM_002"))
            {
                // 독이 든 가시: 적의 공격 피해 1건마다 공격자 Poison 1 (아군 몬스터·플레이어, 공격자가 살아 있을 때)
                ctx.Triggers.EnemyAttackHit += (c, attacker, target) =>
                {
                    if (attacker.IsDead) return;
                    c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "PoisonThorn", x =>
                    {
                        if (attacker.IsDead)
                        {
                            x.RecordInvalidTarget("PoisonThorn", attacker);
                            return;
                        }
                        attacker.Statuses.Apply(StatusType.Poison, 1, x);
                    }));
                };
            }

            if (relics.Contains("REL_COM_003"))
            {
                // 피 묻은 장갑: 아군 커맨드 공격 1회마다 전투 난수 1회로 10%, 대상이 살아 있으면 Vulnerable 1턴
                ctx.Triggers.AllyAttacked += (c, attacker, target, killed) =>
                {
                    bool hit = c.Random.Chance(GloveChance);
                    if (!hit || killed || target.IsDead) return;
                    c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "BloodGlove", x =>
                    {
                        if (!target.IsDead) target.Statuses.Apply(StatusType.Vulnerable, 1, x);
                    }));
                };
            }

            if (relics.Contains("REL_RARE_003") && ctx.Player != null)
            {
                int turn = -1, count = 0;
                ctx.Player.Deck.DrawnToHand += card =>
                {
                    if (!card.ExhaustOnUse) return;
                    if (turn != ctx.Turn)
                    {
                        turn = ctx.Turn;
                        count = 0;
                    }
                    if (count >= 2) return;
                    count++;
                    ctx.Player.CurrentCrystal++;
                };
            }

            if (relics.Contains("REL_UNC_001"))
            {
                // 부서진 크리스탈: 희생마다 Draw 1, 그 턴 처음 2번
                int turn = -1, count = 0;
                ctx.Triggers.UnitDied += (c, dead, isSacrifice) =>
                {
                    if (!isSacrifice || !(dead is RuntimeMonster)) return;
                    if (turn != c.Turn)
                    {
                        turn = c.Turn;
                        count = 0;
                    }
                    if (count >= CrystalShardDrawsPerTurn) return;
                    count++;
                    c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Draw, "BrokenCrystalDraw", x => x.Player.Deck.Draw(1)));
                };
            }

            if (relics.Contains("REL_UNC_002"))
            {
                // 재앙의 인장: 아군 몬스터 ATK + min(3, 살아 있는 Burn 적 수), 읽을 때마다 계산
                ctx.AttackBonuses.Add((c, m) => System.Math.Min(SealMaxBonus, c.Enemies.Count(e => !e.IsDead && e.Statuses.Has(StatusType.Burn))));
            }

            if (relics.Contains("REL_UNC_003"))
            {
                // 맹수의 발톱: 아군 몬스터의 커맨드 공격 피해로 처치하면 그 몬스터 ATK +1, 전투 동안, 몬스터당 최대 +5
                var gained = new Dictionary<RuntimeMonster, int>();
                ctx.Triggers.AllyAttacked += (c, attacker, target, killed) =>
                {
                    if (!killed) return;
                    gained.TryGetValue(attacker, out int n);
                    if (n >= ClawMaxBonus) return;
                    gained[attacker] = n + 1;
                    c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "BeastClaw", x =>
                    {
                        if (attacker.IsDead)
                        {
                            x.RecordInvalidTarget("BeastClaw", attacker);
                            return;
                        }
                        attacker.Attack.AdditiveModifier += 1;
                    }));
                };
            }
        }

        public static void OnPlayerTurnStart(BattleContext ctx)
        {
            if (ctx.Relics.Contains("REL_CORRUPT_CHALICE"))
            {
                var statuses = ctx.Player.Statuses;
                int strip = System.Math.Min(ctx.Player.CorruptChaliceBurn, statuses.Stacks(StatusType.Burn));
                if (strip > 0) statuses.ConsumeBurn(strip);
                ctx.Player.CorruptChaliceBurn = 0;
                int before = statuses.Stacks(StatusType.Burn);
                statuses.Apply(StatusType.Burn, 2, ctx);
                ctx.Player.CorruptChaliceBurn = statuses.Stacks(StatusType.Burn) - before;
                ctx.Player.CurrentCrystal += 1;
            }

            if (ctx.Relics.Contains("REL_BOSS_2F"))
            {
                var allies = new HashSet<RuntimeMonster>(ctx.Allies.Where(ally => !ally.IsDead));
                int turn = ctx.Turn;
                foreach (var ally in allies) ally.Statuses.Apply(StatusType.Burn, 1, ctx);

                // 부활로 능력치가 초기화되어도 임시 보너스를 기본 ATK에서 빼지 않는다.
                int AshHeartAttackBonus(BattleContext battle, RuntimeMonster ally) =>
                    battle.Turn == turn && !ally.IsDead && allies.Contains(ally) ? 2 : 0;

                ctx.AttackBonuses.Add(AshHeartAttackBonus);
                ctx.AfterTurnEndTicks(() => ctx.AttackBonuses.Remove(AshHeartAttackBonus));
            }
        }
    }
}
