using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// 1단계 스킬·액션 12장과 몬스터 카드 사용 시 효과 (`10` §3·§4, `08` Cards_Effect, `01` D-20·D-24·D-42·D-63).
    /// 효과는 EffectAction으로 큐에 넣는다. 수치는 CardDefinition.Params에서 읽는다 (Excel이 정본).
    /// </summary>
    public static class CardEffects
    {
        private static readonly Dictionary<string, CardHandler> Handlers = new Dictionary<string, CardHandler>
        {
            ["CUR_001"] = new CardHandler { Target = CardTarget.None, Enqueue = (c, p) => { } },
            ["ELE_SKL_002"] = Effect(CardTarget.None, (c, p) =>
            {
                foreach (var ally in c.Allies.Where(a => !a.IsDead))
                    ally.Statuses.Apply(StatusType.Shield, Amount(p, "Shield"), c);
                void BurnAttacker(BattleContext x, RuntimeEnemy enemy, RuntimeUnit target)
                {
                    if (!(target is RuntimeMonster) || enemy.IsDead) return;
                    int stacks = Amount(p, "OnHitBurn");
                    x.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "BurnAttacker", b =>
                    {
                        if (enemy.IsDead)
                        {
                            b.RecordInvalidTarget("BurnAttacker", enemy);
                            return;
                        }
                        enemy.Statuses.Apply(StatusType.Burn, stacks, b, StatusSource.Of(b.Player, p.Def.Id));
                    }));
                }
                c.Triggers.EnemyAttackHit += BurnAttacker;
                c.AfterTurnEndTicks(() => c.Triggers.EnemyAttackHit -= BurnAttacker);
            }),
            ["ELE_SKL_004"] = Effect(CardTarget.SelectedAlly, (c, p) =>
            {
                BuffAttack(c, p.Target, Amount(p, "AtkBuff"));
                c.BeforeTurnEndTicks(() =>
                {
                    if (!p.Target.IsDead) p.Target.Statuses.Apply(StatusType.Burn, Amount(p, "EndTurnBurn"), c, StatusSource.Of(c.Player, p.Def.Id));
                });
            }),
            ["ELE_ACT_003"] = Effect(CardTarget.None, (c, p) =>
            {
                foreach (var enemy in c.Enemies.Where(e => e.IsTargetable))
                    enemy.Statuses.Apply(StatusType.Burn, Amount(p, "Burn"), c, StatusSource.Of(c.Player, p.Def.Id));
                c.AfterTurnEndTicks(() =>
                {
                    foreach (var enemy in c.Enemies.Where(e => e.IsTargetable))
                    {
                        enemy.Statuses.ConsumeBurn(Amount(p, "EndTurnBurnConsume"));
                    }
                });
            }),
            ["BEA_SKL_003"] = Effect(CardTarget.SelectedAlly, (c, p) =>
            {
                BuffAttack(c, p.Target, Amount(p, "AtkBuff"));
                c.Player.Deck.Draw(Amount(p, "Draw"));
            }),
            ["BEA_SKL_004"] = Effect(CardTarget.None, (c, p) =>
            {
                int bonus = Amount(p, "OnKillBonusDamage");
                void OnKill(BattleContext x, RuntimeMonster attacker, RuntimeUnit target, bool killed)
                {
                    if (!killed || x.Cards.Get(attacker.DataId)?.Class != "BEA") return;
                    // FIX-013-03: DeathAction 이후 Trigger 큐에서 생존 적만 선택한다(방금 사망한 대상 오선택 방지).
                    x.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "PredatorPackOnKill", b =>
                    {
                        var enemies = b.Enemies.Where(e => e.IsTargetable).ToList();
                        if (enemies.Count > 0) Damage(b, enemies[b.Random.Next(0, enemies.Count)], bonus);
                    }));
                }
                c.Triggers.AllyAttacked += OnKill;
                c.AfterTurnEndTicks(() => c.Triggers.AllyAttacked -= OnKill);
            }),
            ["BEA_ACT_002"] = Effect(CardTarget.None, (c, p) =>
            {
                foreach (var ally in c.Allies.Where(a => !a.IsDead && c.Cards.Get(a.DataId)?.Class == "BEA"))
                    c.Queue.EnqueueMain(Fx("ChargeAttack", x =>
                    {
                        var enemy = TurnFlow.DefaultAllyTarget(x);
                        // 부활 라운드·융합 결과 배치 라운드에는 추가 공격도 하지 않는다 (RD08-Z05, RD05-N01, RD-09 L02).
                        if (!ally.IsDead && !ally.IsInNoAttackRound(x.Turn) && ally.Statuses.CanDirectAttack && enemy != null)
                            new DamageAction { Source = ally, Target = enemy, IsAttack = true,
                                BaseDamage = x.EffectiveAttack(ally) + Amount(p, "ExtraAttackDamage") }.Execute(x);
                    }));
            }),
            ["HOL_ACT_001"] = new CardHandler
            {
                Target = CardTarget.SelectedEnemy,
                Enqueue = (c, p) =>
                {
                    var target = p.Target;
                    var targetId = target.EntityId;
                    Damage(c, target, Amount(p, "Damage"), cardId: p.Def.Id);
                    c.Queue.EnqueueMain(Fx("JudgmentStrike", x =>
                    {
                        if (!targetId.Equals(target.EntityId) || !x.IsValidLiveUnit(target, requireTargetable: true))
                        {
                            x.RecordInvalidTarget("JudgmentStrike", target, expectedTargetId: targetId);
                            return;
                        }
                        if (CanExecuteNormally(x, target, Amount(p, "ExecuteThreshold"))) Execute(x, x.Player, target);
                    }));
                }
            },
            ["HOL_ACT_002"] = new CardHandler
            {
                Target = CardTarget.SelectedEnemy,
                Validate = (c, p) => !c.FinalJudgmentUsed && CanExecute(p.Target, Amount(p, "ExecuteThreshold"), allowBoss: true),
                Enqueue = (c, p) =>
                {
                    c.FinalJudgmentUsed = true;
                    Execute(c, c.Player, p.Target, cardId: p.Def.Id);
                }
            },
            ["HOL_ACT_003"] = Effect(CardTarget.None, (c, p) =>
            {
                foreach (var ally in c.Allies.Where(a => !a.IsDead && c.Cards.Get(a.DataId)?.Class == "HOL"))
                {
                    BuffAttack(c, ally, Amount(p, "AtkBuff"));
                    int bonus = Amount(p, "ExecuteBonus");
                    ally.ExecuteThresholdBonus += bonus;
                    c.AfterTurnEndTicks(() => ally.ExecuteThresholdBonus -= bonus);
                }
            }),
            ["HOL_ACT_004"] = Effect(CardTarget.None, (c, p) =>
            {
                foreach (var ally in c.Allies.Where(a => !a.IsDead))
                {
                    c.Heal(ally, Amount(p, "Heal"), HealSrc(p));
                    Cleanse(ally, int.MaxValue);
                    bool wasInvincible = ally.Flags.Invincible;
                    ally.Flags.Invincible = true;
                    if (!wasInvincible) c.AfterTurnEndTicks(() => ally.Flags.Invincible = false);
                }
            }, ClassAbility.CombatHeal),
            ["ELE_SKL_003"] = new CardHandler
            {
                Target = CardTarget.SelectedEnemy,
                Validate = (c, p) => IsLivingAlly(c, p.SelectedAttackerOrAlly),
                Enqueue = (c, p) => c.Queue.EnqueueMain(Fx("AbsorbBurn", x =>
                {
                    int burn = p.Target.Statuses.Stacks(StatusType.Burn);
                    p.Target.Statuses.Remove(StatusType.Burn);
                    BuffAttack(x, p.SelectedAttackerOrAlly, burn);
                }))
            },
            ["BEA_ACT_004"] = new CardHandler
            {
                Target = CardTarget.SelectedEnemy,
                Validate = (c, p) => IsLivingAlly(c, p.SelectedAttackerOrAlly) && p.SelectedAttackerOrAlly.Statuses.CanDirectAttack,
                Enqueue = (c, p) =>
                {
                    var attacker = p.SelectedAttackerOrAlly;
                    c.Queue.EnqueueMain(new DamageAction { Source = attacker, Target = p.Target,
                        BaseDamage = c.EffectiveAttack(attacker), IsAttack = true, Multiplier = p.P("AttackMultiplier") });
                    c.Queue.EnqueueMain(Fx("PredationHeal", x =>
                    {
                        if (p.Target.IsDead) x.Heal(attacker, attacker.MaxHP.FinalValue, HealSrc(p));
                    }));
                }
            },
            ["HOL_MON_002"] = Effect(CardTarget.SelectedFriendly, (c, p) => Cleanse(p.Target, 1)),
            ["ELE_SKL_001"] = Effect(CardTarget.SelectedEnemy, (c, p) => p.Target.Statuses.Apply(StatusType.Burn, Amount(p, "Burn"), c, StatusSource.Of(c.Player, p.Def.Id))),
            ["ELE_ACT_001"] = new CardHandler
            {
                Target = CardTarget.SelectedEnemy,
                Enqueue = (c, p) =>
                {
                    var position = c.Field.PositionOf(p.Target);
                    Damage(c, p.Target, Amount(p, "Damage"), cardId: p.Def.Id);
                    c.Queue.EnqueueMain(Fx("ChainBlast", x =>
                    {
                        if (!p.Target.IsDead || !position.HasValue) return;
                        int splash = Amount(p, "OnKillSplash");
                        var splashHits = x.Enemies
                            .Where(e => e.IsTargetable && x.Field.PositionOf(e).HasValue
                                && System.Math.Abs((int)x.Field.PositionOf(e).Value - (int)position.Value) == 1)
                            .OrderBy(e => e.EntityId.HasValue ? e.EntityId.Value.Sequence : int.MaxValue)
                            .Select(e => new DamageGroupHit
                            {
                                Source = x.Player,
                                Target = e,
                                BaseDamage = splash,
                                IsArea = true,
                                EventSource = BattleEventSource.Area
                            })
                            .ToList();
                        if (splashHits.Count > 0) x.Queue.EnqueueMain(new DamageGroupAction(splashHits));
                    }));
                }
            },
            ["ELE_ACT_002"] = new CardHandler
            {
                Enqueue = (c, p) =>
                {
                    // FIX-014-01: 적 전체 광역 피해를 단일 DamageGroupAction 묶음(등장 순서)으로 처리 (`RD05-W01~W04`, `T5-25`).
                    int baseDmg = Amount(p, "Damage");
                    int burnBonus = Amount(p, "BurnedBonus");
                    string cardId = p.Def.Id;
                    c.Queue.EnqueueMain(DamageGroupAction.CreateArea(
                        source: c.Player,
                        targetTeam: TeamType.Enemy,
                        baseDamage: baseDmg,
                        includePlayer: false,
                        eventSource: BattleEventSource.Area,
                        attributionCardId: cardId,
                        perTargetDamage: (_, e) => baseDmg + (e.Statuses.Has(StatusType.Burn) ? burnBonus : 0)));
                }
            },
            ["ELE_ACT_004"] = Effect(CardTarget.None, (c, p) =>
            {
                // FIX-014-01: 적 전체 Burn 점화 피해를 단일 피해 묶음으로 적용한 뒤 생존 적에 Burn을 재부여한다.
                var targets = c.Enemies.Where(e => e.IsTargetable)
                    .OrderBy(e => e.EntityId.HasValue ? e.EntityId.Value.Sequence : int.MaxValue)
                    .ToList();
                var hits = new List<DamageGroupHit>();
                foreach (var e in targets)
                {
                    int burn = e.Statuses.Stacks(StatusType.Burn);
                    if (burn > 0)
                    {
                        hits.Add(new DamageGroupHit
                        {
                            Source = c.Player,
                            Target = e,
                            BaseDamage = burn,
                            IsStatusTick = true,
                            IsArea = true,
                            EventSource = BattleEventSource.Area,
                            AttributionCardId = p.Def.Id
                        });
                    }
                }
                if (hits.Count > 0) c.Queue.EnqueueMain(new DamageGroupAction(hits));
                int reapply = Amount(p, "IgniteAllBurnThenApplyBurn");
                c.Queue.EnqueueMain(Fx("ReapplyBurn", x =>
                {
                    foreach (var e in targets)
                    {
                        if (!e.IsDead)
                        {
                            e.Statuses.Remove(StatusType.Burn);
                            e.Statuses.Apply(StatusType.Burn, reapply, x, StatusSource.Of(x.Player, p.Def.Id));
                        }
                    }
                }));
            }),
            ["BEA_SKL_001"] = Effect(CardTarget.None, (c, p) =>
            {
                foreach (var e in c.Enemies.Where(e => e.IsTargetable))
                {
                    e.Statuses.Apply(StatusType.Weak, Amount(p, "Weak"), c);
                    e.Statuses.Apply(StatusType.Vulnerable, Amount(p, "Vulnerable"), c);
                }
            }),
            ["BEA_SKL_002"] = new CardHandler
            {
                Target = CardTarget.SelectedEnemy,
                Enqueue = (c, p) =>
                {
                    foreach (var ally in c.Allies.Where(a => !a.IsDead && c.Cards.Get(a.DataId)?.Class == "BEA"))
                        Damage(c, p.Target, Amount(p, "DamagePerAlly"), cardId: p.Def.Id);
                }
            },
            ["BEA_ACT_001"] = DamageAndStatus(StatusType.Vulnerable, "Vulnerable"),
            ["BEA_ACT_003"] = Effect(CardTarget.SelectedAlly, (c, p) =>
                // AttackCountSet = 이번 턴 총 공격 가능 수 T → X = T − 1 − M (`RD05` §5)
                ((RuntimeMonster)p.Target).BonusAttacksThisTurn =
                    System.Math.Max(0, Amount(p, "AttackCountSet") - 1 - ((RuntimeMonster)p.Target).InherentMultiAttackBonus)),
            ["HOL_SKL_001"] = Effect(CardTarget.SelectedAlly, (c, p) =>
            {
                c.Heal(p.Target, Amount(p, "Heal"), HealSrc(p));
                Cleanse(p.Target, Amount(p, "Cleanse"));
            }, ClassAbility.CombatHeal),
            ["HOL_SKL_002"] = Effect(CardTarget.None, (c, p) =>
            {
                foreach (var ally in c.Allies.Where(a => !a.IsDead))
                    ally.Statuses.Apply(StatusType.Shield, Amount(p, "Shield"), c);
            }),
            ["HOL_SKL_003"] = DamageAndStatus(StatusType.Weak, "Weak"),
            ["HOL_SKL_004"] = new CardHandler
            {
                // 부활의 기도: 버린 더미의 사망 표식 카드 1장 부활. 부활 HP = 최대 HP (`RD08-Z04`, §15 #13 REPLACE: 기존 50% 폐기).
                // 부활 Main은 CardPlayer가 ReviveTargets로 등록한다.
                RequiredClassAbility = ClassAbility.Revive,
                Target = CardTarget.GraveyardAlly,
                ReviveMax = 1
            },
            // ---- 스킬 ----
            ["NEC_SKL_001"] = new CardHandler
            {
                // 영혼 추출: 지정 아군이 이번 턴 죽으면(희생 포함) Draw (D-42)
                Target = CardTarget.SelectedAlly,
                Enqueue = (c, p) => c.Queue.EnqueueMain(Fx("SoulExtract", x => x.WatchDeathDraw(p.Target, (int)p.P("DeathThisTurnDraw", 2))))
            },
            ["NEC_SKL_002"] = new CardHandler
            {
                // 어둠의 방벽: 아군 전체 Shield 3, Front 아군 +2
                Enqueue = (c, p) => c.Queue.EnqueueMain(Fx("DarkBarrier", x =>
                {
                    foreach (var a in x.Allies.Where(a => !a.IsDead))
                    {
                        a.Statuses.Apply(StatusType.Shield, (int)p.P("Shield", 3), x);
                        if (x.Field.PositionOf(a) == SlotPosition.Front) a.Statuses.Apply(StatusType.Shield, (int)p.P("FrontBonus", 2), x);
                    }
                }))
            },
            ["NEC_SKL_003"] = new CardHandler
            {
                // 부패의 손길: Poison 3, Weak 2턴
                Target = CardTarget.SelectedEnemy,
                Enqueue = (c, p) => c.Queue.EnqueueMain(Fx("DecayTouch", x =>
                {
                    p.Target.Statuses.Apply(StatusType.Poison, (int)p.P("Poison", 3), x, StatusSource.Of(x.Player, p.Def.Id));
                    p.Target.Statuses.Apply(StatusType.Weak, (int)p.P("Weak", 2), x);
                }))
            },
            ["NEC_SKL_004"] = new CardHandler
            {
                // 묘지 도굴: 버린 더미의 Monster 카드 1장을 손패로
                Pick = CardPick.DiscardMonster,
                Validate = (c, p) => p.ChosenCard != null && p.ChosenCard.Zone == CardZone.DiscardPile && !p.ChosenCard.TopDirectUsedInBattle && IsMonster(c, p.ChosenCard),
                Enqueue = (c, p) => c.Queue.EnqueueMain(Fx("GraveRob", x => x.Player.Deck.ReturnToHand(p.ChosenCard)))
            },
            ["NEU_SKL_001"] = new CardHandler
            {
                // 신속한 지휘: 인접한 빈 칸으로 옮기고 이번 턴 추가 행동 1회 (`09` §4)
                Target = CardTarget.SelectedAlly,
                Validate = (c, p) => p.Position.HasValue && c.Field.CanMoveAlly(p.Target, p.Position.Value),
                Enqueue = (c, p) => c.Queue.EnqueueMain(Fx("QuickCommand", x =>
                {
                    x.Field.MoveAlly(p.Target, p.Position.Value);
                    ((RuntimeMonster)p.Target).BonusAttacksThisTurn += (int)p.P("ExtraAction", 1);
                }))
            },
            ["NEU_SKL_002"] = new CardHandler
            {
                // 재정비: 손패를 모두 버리고 그 수만큼 드로우
                Enqueue = (c, p) => c.Queue.EnqueueMain(Fx("Reorganize", x =>
                {
                    int n = x.Player.Deck.DiscardHand();
                    x.Player.Deck.Draw(n);
                }))
            },
            // ---- 액션 ----
            ["NEC_ACT_001"] = new CardHandler
            {
                RequiredClassAbility = ClassAbility.Sacrifice,
                // 피의 의식: 지정 아군 희생 + Crystal 보너스 1 (강화 2), Exhaust (D-20·D-24).
                // 희생은 카드 JU의 희생 Main이 한다. Crystal은 카드 개별 보상이며 공통 희생 Crystal은 없다 (RD08-D06).
                Target = CardTarget.SelectedAlly,
                SacrificeMin = 1,
                SacrificeMax = 1,
                Validate = (c, p) => !((RuntimeMonster)p.Target).IsSoulbound,
                Enqueue = (c, p) =>
                {
                    if (p.ActualSacrifices > 0)
                        c.Queue.EnqueueMain(Fx("BloodRiteBonus", x => x.Player.CurrentCrystal += (int)p.P("CrystalBonus", 1)));
                }
            },
            ["NEC_ACT_002"] = new CardHandler
            {
                // 망자의 군대: 해골 토큰 3 (HP4/ATK2/DEF0, 강화 HP6). 빈 칸만큼만 (D-63)
                Enqueue = (c, p) => MonsterFactory.QueueSkeletons(c, (int)p.P("Tokens", 3),
                    (int)p.P("TokenHp", 4), (int)p.P("TokenAtk", 2))
            },
            ["NEC_ACT_003"] = new CardHandler
            {
                // 죽음의 소용돌이: 아군 몬스터마다 자기 현재 HP(강화 ×1.2)만큼 정면의 적에게 카드 피해. 정면이 비면 적 앞줄.
                // 피해를 모두 더하면 "합산 HP"다 (`17` "해당 몬스터 전방의 적", `10` §4 Sum, D-63)
                Enqueue = (c, p) =>
                {
                    double mult = p.P("DamageMult", 1.0);
                    foreach (var a in c.Allies.Where(a => !a.IsDead).ToList())
                    {
                        var pos = c.Field.PositionOf(a);
                        var target = (pos.HasValue ? c.Field.At(TeamType.Enemy, pos.Value) : null) ?? c.Field.FrontLine(TeamType.Enemy);
                        if (target == null || target.IsDead) continue;
                        c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = target, BaseDamage = (int)System.Math.Floor(a.CurrentHP * mult) });
                    }
                }
            },
            ["NEC_ACT_004"] = new CardHandler
            {
                // 생명력 흡수: 피해 15(강화 19), 준 피해의 50%만큼 HP가 가장 낮은 아군 몬스터 회복
                Target = CardTarget.SelectedEnemy,
                Enqueue = (c, p) =>
                {
                    var hit = new DamageAction { Source = c.Player, Target = p.Target, BaseDamage = (int)p.P("Damage", 15) };
                    c.Queue.EnqueueMain(hit);
                    c.Queue.EnqueueMain(Fx("LifeDrainHeal", x =>
                    {
                        var low = x.Allies.Where(a => !a.IsDead).OrderBy(a => a.CurrentHP).ThenBy(a => (int?)x.Field.PositionOf(a) ?? 9).FirstOrDefault();
                        if (low != null) x.Heal(low, (int)System.Math.Floor(hit.LastDealt * p.P("HealRatio", 0.5)), HealSrc(p));
                    }));
                }
            },
            ["NEU_ACT_001"] = new CardHandler
            {
                // 기회 포착: 2장(강화 3) 드로우한 뒤 손패 1장을 골라 버린다. 방금 뽑은 카드도 고를 수 있다 (D-63). Ethereal
                OpensLegacyChoice = true,
                Enqueue = (c, p) => c.Queue.EnqueueMain(Fx("Opportunity", x =>
                {
                    x.Player.Deck.Draw((int)p.P("Draw", 2));
                    x.RequestDiscard((int)p.P("Discard", 1));
                }))
            },
            ["NEU_ACT_002"] = new CardHandler
            {
                // 연금술: 손패의 Monster 카드 1장을 소멸시키고 그 비용 × 2 Crystal
                Pick = CardPick.HandMonster,
                Validate = (c, p) => p.ChosenCard != null && p.ChosenCard.Zone == CardZone.Hand && IsMonster(c, p.ChosenCard),
                Enqueue = (c, p) => c.Queue.EnqueueMain(Fx("Alchemy", x =>
                {
                    int gain = p.ChosenCard.Cost * (int)p.P("Multiplier", 2);
                    x.Player.Deck.ExhaustFromHand(p.ChosenCard);
                    x.Player.CurrentCrystal += gain;
                }))
            },
            // ---- 몬스터 카드의 사용 시 효과 (`09` Monster_Effects) ----
            ["NEC_MON_007"] = new CardHandler
            {
                RequiredClassAbility = ClassAbility.Sacrifice,
                // 피의 사제: 아군 1마리를 고르면 희생하고 Draw 2 (고르지 않아도 된다, D-61). 선택 희생 [0, 1] (RD08-S09)
                Target = CardTarget.OptionalAlly,
                SacrificeMin = 0,
                SacrificeMax = 1,
                Enqueue = (c, p) =>
                {
                    if (p.ActualSacrifices > 0)
                    {
                        c.Queue.EnqueueMain(Fx("BloodPriestDraw", x => x.Player.Deck.Draw((int)p.P("Value", 2)))); // Monster_Effects Value (D-71)
                    }
                }
            },
            // ---- 저주 (`08` Curse_Cards, D-45·D-75) ----
            ["CUR_003"] = new CardHandler
            {
                // 타락한 의지: 아군 몬스터 1마리 Weak 2턴. 아군이 없으면 쓸 수 없다. Exhaust
                Target = CardTarget.SelectedAlly,
                Enqueue = (c, p) => c.Queue.EnqueueMain(Fx("CorruptWill", x => p.Target.Statuses.Apply(StatusType.Weak, (int)p.P("Duration", 2), x)))
            },
            ["NEU_MON_002"] = new CardHandler
            {
                // 모방 슬라임: 옆 칸 아군 하나의 기본 HP/ATK/DEF로 바뀐다. 둘이면 대상으로 골라야 한다, 없으면 효과 없음 (D-61·D-70)
                Target = CardTarget.AdjacentAlly,
                Validate = (c, p) =>
                {
                    var near = c.Field.AdjacentAllies(p.Position.Value);
                    return p.Target != null ? near.Contains(p.Target) : near.Count <= 1;
                },
                Enqueue = (c, p) =>
                {
                    var source = (p.Target as RuntimeMonster) ?? c.Field.AdjacentAllies(p.Position.Value).FirstOrDefault();
                    var self = p.Summoned;
                    if (source == null) return;
                    c.Queue.EnqueueMain(Fx("MimicCopy", x =>
                    {
                        if (source.IsDead || self.IsDead) return;
                        // 기본 스탯만 (강화 반영, 보정치 제외). 레벨·Soulbound·희생 Crystal은 그대로 (D-70)
                        self.MaxHP.BaseValue = source.MaxHP.BaseValue;
                        self.Attack.BaseValue = source.Attack.BaseValue;
                        self.Defense.BaseValue = source.Defense.BaseValue;
                        self.CurrentHP = self.MaxHP.FinalValue;
                    }));
                }
            },
        };

        public static CardHandler For(string cardId) => cardId != null && Handlers.TryGetValue(cardId, out var h) ? h : null;

        /// <summary>
        /// 정의의 카드 동작. 공식 카드(IMP-088)·공식 Composite 카드(IMP-082)는 정의가 가진 동작이며 레거시로 대체하지 않는다.
        /// 그 밖은 ID별 기존 동작.
        /// </summary>
        public static CardHandler For(CardDefinition def) =>
            def?.Official != null ? def.Official.Handler : def?.OfficialComposite?.Handler ?? For(def?.Id);

        internal static bool CanExecuteNormally(BattleContext ctx, RuntimeUnit target, int baseThreshold, int bonus = 0)
        {
            if (baseThreshold <= 0) return false;
            if (ctx.Relics.Contains("REL_BOSS_4F")) bonus += 5;
            return CanExecute(target, System.Math.Min(45, baseThreshold + bonus));
        }

        internal static bool CanExecute(RuntimeUnit target, int threshold, bool allowBoss = false) =>
            !target.IsDead && target.IsTargetable && !target.Flags.Invincible
            && (allowBoss || !(target is RuntimeEnemy enemy && enemy.IsBoss))
            && target.CurrentHP * 100 <= target.MaxHP.FinalValue * threshold;

        internal static void Execute(BattleContext c, RuntimeUnit source, RuntimeUnit target, bool isAttack = false, AttackSequence attackSequence = null, string cardId = null) =>
            c.Queue.EnqueueMain(new DamageAction { Source = source, Target = target, BaseDamage = target.CurrentHP,
                IsStatusTick = true, IgnoreShield = true, IsAttack = isAttack, IsExecute = true, AttackSequence = attackSequence, AttributionCardId = cardId });

        private static bool IsLivingAlly(BattleContext c, RuntimeMonster monster) =>
            monster != null && monster.IsTargetable && c.Allies.Contains(monster);

        private static void BuffAttack(BattleContext c, RuntimeUnit target, int amount)
        {
            target.Attack.AdditiveModifier += amount;
            c.AfterTurnEndTicks(() => target.Attack.AdditiveModifier -= amount);
        }

        private static int Amount(CardPlay play, string key) => (int)play.P(key);

        /// <summary>회복 사건의 원천 = 효과 소유자 (`RD-08` §13.2, RD08-H05).</summary>
        internal static string HealSrc(CardPlay p) => p?.Card != null ? "Card:" + p.Card.CardId + "#" + p.Card.InstanceId : null;
        internal static string HealSrc(RuntimeUnit owner) => owner == null ? null
            : (owner.Team == TeamType.Enemy ? "Enemy:" : "Monster:") + owner.DataId + (owner.EntityId.HasValue ? "@" + owner.EntityId.Value.Sequence : "");

        private static CardHandler Effect(CardTarget target, System.Action<BattleContext, CardPlay> run,
            ClassAbility? requiredClassAbility = null) => new CardHandler
        {
            Target = target,
            RequiredClassAbility = requiredClassAbility,
            Enqueue = (c, p) => c.Queue.EnqueueMain(Fx(p.Def.Id, x => run(x, p)))
        };

        private static void Damage(BattleContext c, RuntimeUnit target, int amount, bool fixedDamage = false, string cardId = null) =>
            c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = target, BaseDamage = amount, IsStatusTick = fixedDamage, AttributionCardId = cardId });

        private static CardHandler DamageAndStatus(StatusType status, string key) => new CardHandler
        {
            Target = CardTarget.SelectedEnemy,
            Enqueue = (c, p) =>
            {
                Damage(c, p.Target, Amount(p, "Damage"), cardId: p.Def.Id);
                c.Queue.EnqueueMain(Fx(p.Def.Id, x =>
                {
                    if (!p.Target.IsDead) p.Target.Statuses.Apply(status, Amount(p, key), x, StatusSource.Of(x.Player, p.Def.Id));
                }));
            }
        };

        internal static void Cleanse(RuntimeUnit target, int count)
        {
            var harmful = new[] { StatusType.Burn, StatusType.Poison, StatusType.Weak, StatusType.Vulnerable, StatusType.Bind, StatusType.Stun };
            foreach (var type in harmful.Where(target.Statuses.Has).OrderByDescending(target.Statuses.Stacks).Take(count).ToArray())
                target.Statuses.Remove(type);
        }

        private static bool IsMonster(BattleContext c, RuntimeCard card) => c.Cards.Get(card.CardId)?.Type == CardType.Monster;

        private static EffectAction Fx(string label, System.Action<BattleContext> run) => new EffectAction(BattleActionType.Trigger, label, run);
    }

    /// <summary>
    /// 드로우 시 저주 (`08` Curse_Cards Trigger OnDraw, D-75). 드로우 기록 뒤 Trigger 큐에 넣는다.
    /// CUR_002: 플레이어 Burn Value1. CUR_004: HP 손실 Value1 — 피해가 아니라 Shield·DEF 무시, 0이면 패배.
    /// </summary>
    public static class CurseEffects
    {
        /// <summary>동작이 구현된 저주 (핸들러 검사, `38` §5). CUR_003은 사용 효과라 CardEffects에 있다.</summary>
        public static readonly IReadOnlyList<string> Implemented = new[] { "CUR_002", "CUR_003", "CUR_004" };

        public static void OnDrawn(BattleContext c, RuntimeCard card)
        {
            var def = c.Cards?.Get(card.CardId);
            if (def == null || def.Type != CardType.Curse) return;
            // 공식 저주(IMP-088): 공식 행의 OnDraw 계약만 쓴다. 레거시 Value1 해석은 레거시 정의에만 남긴다.
            if (def.Official != null)
            {
                OfficialCardRuntime.OnDrawn(c, card, def.Official);
                return;
            }
            int value = (int)def.Param("Value1", false);
            switch (card.CardId)
            {
                case "CUR_002":
                    c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "CurseBrand", x => x.Player.Statuses.Apply(StatusType.Burn, value, x)));
                    break;
                case "CUR_004":
                    c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "BloodPrice", x =>
                    {
                        int before = x.Player.CurrentHP;
                        x.Player.CurrentHP = before - value;
                        x.NotePlayerDirectDamage(System.Math.Max(0, before - System.Math.Max(0, x.Player.CurrentHP)));
                    }));
                    break;
            }
        }
    }

    /// <summary>
    /// 몬스터의 소환·사망·아군 사망·공격 시 효과와 피해 감소 (`09` Monster_Effects, 1단계분, D-61·D-70).
    /// TriggerBus를 구독하고 효과를 Trigger 큐에 넣는다. 카드를 낼 때 고르는 효과(피의 사제·모방 슬라임)는 CardEffects에 있다.
    /// </summary>
    public static class MonsterEffects
    {
        /// <summary>
        /// 이 클래스가 동작을 가진 몬스터 카드 (`38` §5 핸들러 검사용, HandlerRegistry). 아래 switch에 카드를 더하면 여기에도 더한다.
        /// 카드를 낼 때 고르는 효과(피의 사제·모방 슬라임)는 CardEffects, 데이터만으로 도는 효과(희생 Crystal·융합 클래스)는 로더 (D-71).
        /// </summary>
        private static readonly HashSet<string> Handled = new HashSet<string>
        {
            "NEC_MON_002", "NEC_MON_003", "NEC_MON_004", "NEC_MON_005", "NEC_MON_009", "NEC_MON_010", "NEC_MON_013", "NEC_MON_014",
            "NEU_MON_004", "NEU_MON_007", "NEU_MON_008",
            "NEC_MON_011", "NEC_MON_012", "NEC_MON_015",
            "ELE_MON_001", "ELE_MON_002", "ELE_MON_003", "ELE_MON_005", "ELE_MON_007", "ELE_MON_009",
            "ELE_MON_010", "ELE_MON_011", "ELE_MON_012", "ELE_MON_013",
            "BEA_MON_001", "BEA_MON_002", "BEA_MON_004", "BEA_MON_005", "BEA_MON_006", "BEA_MON_007",
            "BEA_MON_008", "BEA_MON_009", "BEA_MON_010", "BEA_MON_011", "BEA_MON_012", "BEA_MON_013",
            "ELE_MON_008", "HOL_MON_001", "HOL_MON_003", "HOL_MON_005", "HOL_MON_006", "HOL_MON_007",
            "HOL_MON_008", "HOL_MON_009", "HOL_MON_010", "HOL_MON_011", "HOL_MON_012", "HOL_MON_013"
        };

        public static bool Handles(string cardId) => cardId != null && Handled.Contains(cardId);

        public static void Attach(BattleContext ctx)
        {
            ctx.Triggers.AllySummoned += OnSummoned;
            ctx.Triggers.UnitDied += OnDied;
            ctx.Triggers.AllyAttacked += OnAllyAttacked;
            ctx.Triggers.EnemyAttackHit += OnEnemyAttackHit;
        }

        /// <summary>
        /// 아군 몬스터가 받는 피해의 고정 감소 (D-61·D-70). 수정 골렘이 Front 칸에 살아 있으면 아군 몬스터 전체(자기 포함) −Value.
        /// 플레이어·적은 0. 틱에는 DamageAction이 이 값을 쓰지 않는다.
        /// </summary>
        public static int DamageReductionFor(BattleContext c, RuntimeUnit target)
        {
            if (!(target is RuntimeMonster) || !c.Allies.Contains((RuntimeMonster)target)) return 0;
            int total = 0;
            if (c.Field.At(TeamType.Player, SlotPosition.Front) is RuntimeMonster front && !front.IsDead && front.DataId == "NEU_MON_007")
            {
                total += Value(c, front, 1);
            }
            if (target.DataId == "ELE_MON_007" && c.Field.PositionOf(target) == SlotPosition.Front)
                total += MonsterAmount(c, (RuntimeMonster)target, "Aura/DamageReduction");
            if (c.Field.At(TeamType.Player, SlotPosition.Front) is RuntimeMonster holy && !holy.IsDead && holy.DataId == "HOL_MON_005")
                total += MonsterAmount(c, holy, "Aura/DamageReduction");
            return total;
        }

        internal static bool HasTaunt(BattleContext c, RuntimeMonster m) => m.Statuses.Has(StatusType.Taunt)
            || c.Cards?.Get(m.DataId)?.DefensiveTaunt == true
            || m.DataId == "BEA_MON_012"
            || (m.DataId == "BEA_MON_010" && c.Field.PositionOf(m) == SlotPosition.Front);

        internal static void ResetExtraActions(BattleContext c, RuntimeMonster m)
        {
            // 고유 다회 공격 M만 재확정. X·U는 BeginTurn에서 이미 0 (`RD05-N05`).
            if (m.DataId == "BEA_MON_007")
            {
                int total = MonsterAmount(c, m, "AttackCount/ExtraAttack");
                m.InherentMultiAttackBonus = System.Math.Max(0, total - 1);
            }
        }

        internal static void OnPlayerTurnStart(BattleContext c)
        {
            foreach (var m in c.Allies.Where(a => !a.IsDead).ToArray())
            {
                if (m.DataId == "BEA_MON_007")
                    ResetExtraActions(c, m);
                if (m.DataId == "HOL_MON_003")
                {
                    var lowest = c.Allies.Where(a => !a.IsDead).OrderBy(a => a.CurrentHP)
                        .ThenBy(a => c.Field.PositionOf(a)).First();
                    c.Heal(lowest, MonsterAmount(c, m, "OnTurnStart/Heal"), CardEffects.HealSrc(m));
                }
                if (m.DataId == "HOL_MON_008")
                    ShieldAllies(c, MonsterAmount(c, m, "OnTurnStart/GainShield"));
            }
        }

        internal static void BeforeStatusTicks(BattleContext c)
        {
            foreach (var m in c.Allies.Where(a => !a.IsDead && a.DataId == "NEC_MON_011"))
                StatusAllEnemies(c, StatusType.Poison, MonsterAmount(c, m, "OnTurnEnd/ApplyStatus:Poison"), m);
        }

        internal static void OnEnemyBurnApplied(BattleContext c)
        {
            foreach (var ally in c.Allies.Where(a => !a.IsDead && a.DataId == "ELE_MON_008"))
            {
                int gain = System.Math.Min(5 - ally.GrowthStacks, MonsterAmount(c, ally, "OnEnemyStatusApplied:Burn/ModifyAtk"));
                if (gain <= 0) continue;
                ally.GrowthStacks += gain;
                ally.Attack.AdditiveModifier += gain;
            }
        }

        internal static void Attack(BattleContext c, RuntimeMonster ally, RuntimeUnit target, AttackSequence attackSequence)
        {
            bool isAreaAttack = ally.DataId == "HOL_MON_011";
            if (isAreaAttack)
            {
                // FIX-014-01: HOL_MON_011 광역 공격을 등장 순서 단일 피해 묶음(DamageGroupAction)으로 처리 (`RD05-W02~W04`).
                var areaTargets = c.Enemies.Where(e => e.IsTargetable)
                    .OrderBy(e => e.EntityId.HasValue ? e.EntityId.Value.Sequence : int.MaxValue)
                    .Cast<RuntimeUnit>()
                    .ToList();
                if (c.Field.Boss != null && c.Field.Boss.IsTargetable && !areaTargets.Contains(c.Field.Boss))
                    areaTargets.Add(c.Field.Boss);
                int threshold = MonsterAmount(c, ally, "AttackModifier/Execute");
                var hits = new List<DamageGroupHit>(areaTargets.Count);
                foreach (var victim in areaTargets)
                {
                    if (CardEffects.CanExecuteNormally(c, victim, threshold, ally.ExecuteThresholdBonus))
                    {
                        hits.Add(new DamageGroupHit
                        {
                            Source = ally,
                            Target = victim,
                            BaseDamage = victim.CurrentHP,
                            IsStatusTick = true,
                            IgnoreShield = true,
                            IsAttack = true,
                            IsArea = true,
                            IsExecute = true,
                            AttackSequence = attackSequence,
                            EventSource = BattleEventSource.Area
                        });
                    }
                    else
                    {
                        hits.Add(new DamageGroupHit
                        {
                            Source = ally,
                            Target = victim,
                            IsAttack = true,
                            IsArea = true,
                            EventSource = BattleEventSource.Area,
                            AttackSequence = attackSequence,
                            BaseDamage = c.EffectiveAttack(ally),
                            Multiplier = AttackMultiplier(c, ally, victim),
                            IgnoreShield = false
                        });
                    }
                }
                if (hits.Count > 0) c.Queue.EnqueueMain(new DamageGroupAction(hits));
                return;
            }

            int singleThreshold = MonsterAmount(c, ally, "AttackModifier/Execute");
            if (CardEffects.CanExecuteNormally(c, target, singleThreshold, ally.ExecuteThresholdBonus))
                CardEffects.Execute(c, ally, target, isAttack: true, attackSequence: attackSequence);
            else
                c.Queue.EnqueueMain(DirectAttack(c, ally, target, attackSequence));
        }

        /// <summary>아군 직접 공격 1회의 피해. 실제 공격과 예상 피해가 같은 값을 쓴다.</summary>
        internal static DamageAction DirectAttack(BattleContext c, RuntimeMonster ally, RuntimeUnit target, AttackSequence attackSequence) =>
            new DamageAction
            {
                Source = ally, Target = target, IsAttack = true,
                IsDirectAttack = true,
                IsArea = false,
                EventSource = BattleEventSource.DirectAttack,
                AttackSequence = attackSequence,
                BaseDamage = c.EffectiveAttack(ally),
                Multiplier = AttackMultiplier(c, ally, target), IgnoreShield = ally.DataId == "HOL_MON_010"
            };

        private static double AttackMultiplier(BattleContext c, RuntimeMonster ally, RuntimeUnit target) =>
            ally.DataId == "ELE_MON_011" && target.Statuses.Has(StatusType.Burn)
                ? MonsterParameter(c, ally, "AttackModifier/DamageMultiplier") : 1;

        private static void OnEnemyAttackHit(BattleContext c, RuntimeEnemy enemy, RuntimeUnit target)
        {
            if (!(target is RuntimeMonster m) || enemy.IsDead) return;
            switch (m.DataId)
            {
                case "ELE_MON_005":
                case "ELE_MON_012":
                    Trigger(c, m, "BurnAttacker", x =>
                    {
                        if (enemy.IsDead)
                        {
                            x.RecordInvalidTarget("BurnAttacker", enemy);
                            return;
                        }
                        enemy.Statuses.Apply(StatusType.Burn,
                            MonsterAmount(x, m, "OnDamagedByAttack/ApplyStatus:Burn"), x, StatusSource.Of(m, m.DataId));
                    });
                    break;
                case "BEA_MON_005":
                case "BEA_MON_012":
                    c.Queue.EnqueueTrigger(new DamageAction
                    {
                        Source = m,
                        Target = enemy,
                        BaseDamage = MonsterAmount(c, m, "OnDamagedByAttack/Reflect"),
                        IsReflect = true,
                        EventSource = BattleEventSource.Reflect,
                        QualificationSource = m,
                        ExecutionQualification = _ => !m.IsDead
                    });
                    break;
                case "BEA_MON_009":
                    Trigger(c, m, "ModifyAtk", x =>
                    {
                        int gain = System.Math.Min(6 - m.GrowthStacks, MonsterAmount(x, m, "OnDamagedByAttack/ModifyAtk"));
                        if (gain > 0)
                        {
                            m.GrowthStacks += gain;
                            m.Attack.AdditiveModifier += gain;
                        }
                    });
                    break;
            }
        }

        private static void ShieldAllies(BattleContext c, int amount)
        {
            foreach (var ally in c.Allies.Where(a => !a.IsDead)) ally.Statuses.Apply(StatusType.Shield, amount, c);
        }

        private static void StatusAllEnemies(BattleContext c, StatusType status, int amount, RuntimeMonster source)
        {
            foreach (var enemy in c.Enemies.Where(a => a.IsTargetable)) enemy.Statuses.Apply(status, amount, c, StatusSource.Of(source, source?.DataId));
        }

        private static double MonsterParameter(BattleContext c, RuntimeMonster m, string key) =>
            c.Cards?.Get(m.DataId) is CardDefinition def && def.MonsterEffectValues.TryGetValue(key, out double value) ? value : 0;

        private static int MonsterAmount(BattleContext c, RuntimeMonster m, string key) => (int)MonsterParameter(c, m, key);

        /// <summary>커맨드 공격 1회마다 (D-70). 공격 피해가 처리된 뒤 실행된다.</summary>
        private static void OnAllyAttacked(BattleContext c, RuntimeMonster m, RuntimeUnit target, bool killed)
        {
            switch (m.DataId)
            {
                case "ELE_MON_002":
                case "BEA_MON_002":
                case "BEA_MON_004":
                case "BEA_MON_008":
                case "BEA_MON_013":
                    var status = m.DataId == "ELE_MON_002" ? StatusType.Burn
                        : m.DataId == "BEA_MON_002" ? StatusType.Vulnerable : StatusType.Poison;
                    Trigger(c, m, "MonsterAttackStatus", x =>
                    {
                        if (target.IsDead)
                        {
                            x.RecordInvalidTarget("MonsterAttackStatus", target);
                            return;
                        }
                        target.Statuses.Apply(status, MonsterAmount(x, m, "OnAttack/ApplyStatus:" + status), x, StatusSource.Of(m, m.DataId));
                    });
                    break;
                case "NEC_MON_004": // 역병 쥐: 공격 대상 Poison 1
                case "NEC_MON_014": // 저주 기사: 공격 대상 Poison 1
                    int poison = Value(c, m, 1);
                    Trigger(c, m, "AttackPoison", x =>
                    {
                        if (target.IsDead)
                        {
                            x.RecordInvalidTarget("AttackPoison", target);
                            return;
                        }
                        target.Statuses.Apply(StatusType.Poison, poison, x, StatusSource.Of(m, m.DataId)); // 이 공격으로 죽은 대상에는 걸지 않는다
                    });
                    break;
                case "NEC_MON_013": // 식인 구울: 자신 HP 2 회복
                    int heal = Value(c, m, 2);
                    Trigger(c, m, "CannibalHeal", x => x.Heal(m, heal, CardEffects.HealSrc(m)));
                    break;
            }
        }

        /// <summary>
        /// 아군 레거시 처치 효과 (`NEC_MON_010` 부패한 기사).
        /// DeathAction의 Kill 단계에서 등록해 `Kill → Death → Other` 순서·동일 피해 그룹 예외(`U05-14 A`)·
        /// 이후 묶음 사망 실행 취소(`U05-16 A`)·반격 처치(`T5-18`)를 모두 준수한다.
        /// </summary>
        internal static void EnqueueLegacyKillEffects(
            BattleContext c,
            DeathRecord victimDeath,
            RuntimeUnit victim,
            RuntimeUnit killer,
            bool killerDiedInSameBundle)
        {
            if (!(killer is RuntimeMonster m) || !(victim is RuntimeEnemy)) return;
            if (m.DataId != "NEC_MON_010") return;
            int gain = Value(c, m, 1);
            c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "RottenKnightKill",
                x => x.Player.NextTurnCrystal += gain)
            {
                QualificationSource = m,
                ExecutionQualification = x => !m.IsDead
                    || (killerDiedInSameBundle && m.EntityId.HasValue
                        && x.TryGetActiveJuDeathRecord(m.EntityId.Value, out var kd)
                        && kd.DamageGroupId == victimDeath.DamageGroupId)
            });
        }

        private static void OnSummoned(BattleContext c, RuntimeMonster m)
        {
            switch (m.DataId)
            {
                case "NEC_MON_011":
                case "NEC_MON_015":
                    Trigger(c, "SummonWeak", x => StatusAllEnemies(x, StatusType.Weak, MonsterAmount(x, m, "OnSummon/ApplyStatus:Weak"), m));
                    break;
                case "NEC_MON_012":
                    Trigger(c, "SummonSkeletons", x => MonsterFactory.QueueSkeletons(x,
                        MonsterAmount(x, m, "OnSummon/SummonToken:Skeleton"), 4, 2));
                    break;
                case "ELE_MON_001":
                case "ELE_MON_013":
                case "BEA_MON_006":
                    Trigger(c, "SummonRandomStatus", x =>
                    {
                        var enemies = x.Enemies.Where(e => e.IsTargetable).ToList();
                        if (enemies.Count == 0) return;
                        var e = enemies[x.Random.Next(0, enemies.Count)];
                        if (m.DataId == "BEA_MON_006")
                        {
                            e.Statuses.Apply(StatusType.Poison, MonsterAmount(x, m, "OnSummon/ApplyStatus:Poison+Vulnerable/0"), x, StatusSource.Of(m, m.DataId));
                            e.Statuses.Apply(StatusType.Vulnerable, MonsterAmount(x, m, "OnSummon/ApplyStatus:Poison+Vulnerable/1"), x);
                        }
                        else e.Statuses.Apply(StatusType.Burn, MonsterAmount(x, m, "OnSummon/ApplyStatus:Burn"), x, StatusSource.Of(m, m.DataId));
                    });
                    break;
                case "ELE_MON_009":
                case "ELE_MON_011":
                    Trigger(c, "SummonBurn", x => StatusAllEnemies(x, StatusType.Burn, MonsterAmount(x, m, "OnSummon/ApplyStatus:Burn"), m));
                    break;
                case "BEA_MON_008":
                    Trigger(c, "SummonPoison", x => StatusAllEnemies(x, StatusType.Poison, MonsterAmount(x, m, "OnSummon/ApplyStatus:Poison"), m));
                    break;
                case "BEA_MON_007":
                    ResetExtraActions(c, m);
                    break;
                case "BEA_MON_001":
                    for (int i = 0; i < MonsterAmount(c, m, "OnSummon/Attack"); i++)
                        Trigger(c, "SummonAttack", x =>
                        {
                            var target = x.Field.FrontLine(TeamType.Enemy);
                            if (!m.IsDead && target != null)
                                new DamageAction { Source = m, Target = target, BaseDamage = x.EffectiveAttack(m) }.Execute(x);
                        });
                    break;
                case "BEA_MON_011":
                    Trigger(c, "SummonPack", x =>
                    {
                        foreach (var ally in x.Allies.Where(a => !a.IsDead && x.Cards.Get(a.DataId)?.Class == "BEA"))
                            ally.Attack.AdditiveModifier += MonsterAmount(x, m, "OnSummon/ModifyAtk");
                    });
                    break;
                case "HOL_MON_006":
                    Trigger(c, "SummonShield", x => ShieldAllies(x, MonsterAmount(x, m, "OnSummon/GainShield")));
                    break;
                case "HOL_MON_013":
                    Trigger(c, "SelfShield", x => m.Statuses.Apply(StatusType.Shield, MonsterAmount(x, m, "OnSummon/GainShield"), x));
                    break;
                case "HOL_MON_012":
                    Trigger(c, "ArchangelSummon", x =>
                    {
                        foreach (var ally in x.Allies.Where(a => !a.IsDead).ToArray())
                        {
                            CardEffects.Cleanse(ally, int.MaxValue);
                            x.Heal(ally, MonsterAmount(x, m, "OnSummon/CleanseAll+Heal"), CardEffects.HealSrc(m));
                        }
                    });
                    break;
                case "HOL_MON_009":
                    Trigger(c, "SummonCleanse", x =>
                    {
                        foreach (var ally in x.Allies.Where(a => !a.IsDead))
                        {
                            CardEffects.Cleanse(ally, int.MaxValue);
                            x.Heal(ally, MonsterAmount(x, m, "OnSummon/CleanseAll+Heal"), CardEffects.HealSrc(m));
                        }
                    });
                    break;
                case "NEC_MON_003": // 소환 시 무작위 적 1명에게 Poison 1 (값은 Monster_Effects → Params "Value")
                    int poison = Value(c, m, 1);
                    Trigger(c, "CursedSkeleton", x =>
                    {
                        var enemies = x.Enemies.Where(e => e.IsTargetable).ToList();
                        if (enemies.Count > 0) enemies[x.Random.Next(0, enemies.Count)].Statuses.Apply(StatusType.Poison, poison, x, StatusSource.Of(m, m.DataId));
                    });
                    break;
                case "NEC_MON_009":
                    // RD07-E03: 소멸 영역은 효과의 후보가 아니다. 신규 카드 효과는 RD-15를 따른다.
                    break;
                case "NEU_MON_004": // 소환 시 Draw 1
                case "NEU_MON_008":
                    Trigger(c, "SummonDraw", x => x.Player.Deck.Draw(1));
                    break;
            }
        }

        /// <summary>
        /// 사망 개체 자신의 레거시 사망 효과 (`ELE_MON_003`, `ELE_MON_010`, `NEC_MON_002`).
        /// FIX-014-02: DeathAction의 Death 단계에서 등록해 `Kill → Death → Other` 실행 순서를 보장한다.
        /// </summary>
        internal static void EnqueueLegacyDeathEffects(BattleContext c, DeathRecord record, RuntimeUnit dead)
        {
            if (!(dead is RuntimeMonster dm)) return;
            if (dm.DataId == "ELE_MON_003")
            {
                // RD05-X02 / T5-31: 칸에서 빠진 뒤에도 사망 직전 슬롯(DeathRecord/LastDeathPosition)을 읽는다.
                var position = record?.SlotAtDeath
                    ?? c.Field.PositionOf(dm)
                    ?? (dm.EntityId.HasValue ? c.FindActiveJuDeathRecord(dm.EntityId.Value)?.SlotAtDeath : null)
                    ?? dm.LastDeathPosition;
                Trigger(c, "DeathBurn", x =>
                {
                    if (!position.HasValue) return;
                    foreach (var enemy in x.Enemies.Where(e => e.IsTargetable && x.Field.PositionOf(e).HasValue
                        && System.Math.Abs((int)x.Field.PositionOf(e).Value - (int)position.Value) <= 1))
                        enemy.Statuses.Apply(StatusType.Burn, MonsterAmount(x, dm, "OnDeath/ApplyStatus:Burn"), x, StatusSource.Of(dm, dm.DataId));
                });
            }
            if (dm.DataId == "ELE_MON_010")
            {
                Trigger(c, "DeathIgnite", x =>
                {
                    var enemy = x.Enemies.Where(e => e.IsTargetable && e.Statuses.Has(StatusType.Burn))
                        .OrderByDescending(e => e.Statuses.Stacks(StatusType.Burn)).ThenBy(e => x.Field.PositionOf(e)).FirstOrDefault();
                    if (enemy == null) return;
                    int burn = enemy.Statuses.Stacks(StatusType.Burn);
                    x.Queue.EnqueueMain(new DamageAction
                    {
                        Source = dm, Target = enemy, BaseDamage = burn,
                        IsStatusTick = true, EventSource = BattleEventSource.Trigger
                    });
                    x.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "RemoveIgnitedBurn", _ => enemy.Statuses.Remove(StatusType.Burn)));
                });
            }
            if (dm.DataId == "NEC_MON_002") // 죽을 때 무작위 아군 1명 HP 3 회복
            {
                int heal = Value(c, dm, 3);
                Trigger(c, "HungryGhoulDeath", x =>
                {
                    var others = x.Allies.Where(a => a != dm && !a.IsDead).ToList();
                    if (others.Count > 0) x.Heal(others[x.Random.Next(0, others.Count)], heal, CardEffects.HealSrc(dm));
                });
            }
        }

        /// <summary>
        /// 대천사 부활 1회는 원본 카드 인스턴스 기준이다 (RD-08 §12.2 A-08: 사망·재소환·부활로 한도를 초기화하지 않는다).
        /// 부활은 새 개체이므로(RD08-Z03) 개체 표시와 함께 전투 안의 카드 기록을 본다.
        /// </summary>
        private static bool ArchangelUsed(BattleContext c, RuntimeMonster angel) =>
            angel.ArchangelRevivalUsed || (angel.SourceCard != null && c.ArchangelRevivalUsedCards.Contains(angel.SourceCard.InstanceId));

        private static void OnDied(BattleContext c, RuntimeUnit dead, bool isSacrifice)
        {
            if (!(dead is RuntimeMonster dm)) return;
            if (!isSacrifice && !dm.IsToken)
            {
                var angels = new List<RuntimeMonster>();
                if (dm.DataId == "HOL_MON_012" && !ArchangelUsed(c, dm)) angels.Add(dm);
                foreach (var a in c.Allies.Where(a => a != dm && a.DataId == "HOL_MON_012" && !a.IsDead && !ArchangelUsed(c, a))
                    .OrderBy(a => a.EntityId.HasValue ? a.EntityId.Value.Sequence : int.MaxValue))
                {
                    angels.Add(a);
                }
                foreach (var angel in angels)
                {
                    var capturedAngel = angel;
                    Trigger(c, "ArchangelRevive", x =>
                    {
                        if (ArchangelUsed(x, capturedAngel) || !x.CanReviveAlly(dm)) return;
                        // 기존 충돌 콘텐츠 (RD-08 §15 #14, RD-15 정리 대상): HP 5 유지, 실행은 공통 부활 Main.
                        if (x.TryReviveAlly(dm, 5))
                        {
                            capturedAngel.ArchangelRevivalUsed = true;
                            if (capturedAngel.SourceCard != null) x.ArchangelRevivalUsedCards.Add(capturedAngel.SourceCard.InstanceId);
                        }
                    });
                }
            }
            // RaiseUnitDiedWithRecord 경로에서는 Death 단계에서 이미 등록했으므로 중복 등록하지 않는다 (레거시 RaiseUnitDied 직접 호출 호환).
            if (!c.SuppressLegacyDeathInUnitDied)
            {
                EnqueueLegacyDeathEffects(c, record: null, dead: dm);
            }
            // RD05-X07 / RD05-X11: 다른 아군 사망 감시 효과는 등장 순서로 등록하고 출처 생존 자격을 확인한다.
            foreach (var ally in c.Allies.Where(a => a != dm && !a.IsDead)
                .OrderBy(a => a.EntityId.HasValue ? a.EntityId.Value.Sequence : int.MaxValue).ToList())
            {
                var capturedAlly = ally;
                if (capturedAlly.DataId == "NEC_MON_012")
                    Trigger(c, capturedAlly, "AllyDeathHeal", x => x.Heal(capturedAlly, MonsterAmount(x, capturedAlly, "OnAllyDeath/Heal"), CardEffects.HealSrc(capturedAlly)));
                if (capturedAlly.DataId == "NEC_MON_005") // 아군 사망마다 ATK +1, 최대 +4 (희생·토큰 포함, D-61)
                {
                    Trigger(c, capturedAlly, "WraithRage", x =>
                    {
                        if (capturedAlly.GrowthStacks < 4)
                        {
                            capturedAlly.GrowthStacks++;
                            capturedAlly.Attack.AdditiveModifier += 1;
                        }
                    });
                }
            }
        }

        /// <summary>몬스터 효과 수치: 카드 정의 Params "Value"(임포터가 Monster_Effects Value에서 채움), 없으면 기본값.</summary>
        private static int Value(BattleContext c, RuntimeMonster m, int fallback)
        {
            return (int)(c.Cards?.Get(m.DataId)?.Param("Value", m.SourceCard != null && m.SourceCard.Upgraded, fallback) ?? fallback);
        }

        private static void Trigger(BattleContext c, string label, System.Action<BattleContext> run)
        {
            c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, label, run)
            {
                Origin = c.CurrentOrigin ?? new StatusOrigin { Source = BattleEventSource.Trigger }
            });
        }

        private static void Trigger(BattleContext c, RuntimeUnit source, string label, System.Action<BattleContext> run)
        {
            c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, label, run)
            {
                QualificationSource = source,
                Origin = new StatusOrigin { Source = BattleEventSource.Trigger, Actor = source },
                ExecutionQualification = source == null ? (System.Func<BattleContext, bool>)null : _ => !source.IsDead
            });
        }
    }
}
