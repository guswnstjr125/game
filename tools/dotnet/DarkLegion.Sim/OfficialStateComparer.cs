using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 결정적 상태 동등성 비교 결과 (PM-F07).
    /// 보고·식별용 요약 해시(<see cref="SummaryHashA"/>/<see cref="SummaryHashB"/>)와
    /// 구조화 필드별 동등성 비교(<see cref="IsEquivalent"/>·<see cref="Differences"/>)를 엄격히 분리한다.
    /// </summary>
    public sealed class OfficialStateComparisonResult
    {
        public bool IsEquivalent { get; }
        public IReadOnlyList<string> Differences { get; }
        public string SummaryHashA { get; }
        public string SummaryHashB { get; }

        public OfficialStateComparisonResult(
            bool isEquivalent,
            IEnumerable<string> differences,
            string summaryHashA,
            string summaryHashB)
        {
            IsEquivalent = isEquivalent;
            Differences = OfficialSimFreeze.List(differences);
            SummaryHashA = summaryHashA ?? string.Empty;
            SummaryHashB = summaryHashB ?? string.Empty;
        }
    }

    /// <summary>
    /// 전투 중 결과에 영향을 주는 전체 Core 상태의 결정적 정규화 스냅샷 (PM-F07).
    /// Core 규칙이나 DTO를 변경하지 않고 시뮬레이터 계층에서 읽기 전용으로 캡처한다.
    /// </summary>
    public sealed class OfficialBattleStateSnapshot
    {
        public IReadOnlyList<KeyValuePair<string, string>> Sections { get; }
        public string CanonicalText { get; }
        /// <summary>보고·식별용 요약 SHA-256 해시.</summary>
        public string SummaryHash { get; }

        internal OfficialBattleStateSnapshot(IReadOnlyList<KeyValuePair<string, string>> sections, string canonicalText, string summaryHash)
        {
            Sections = OfficialSimFreeze.List(sections);
            CanonicalText = canonicalText ?? string.Empty;
            SummaryHash = summaryHash ?? string.Empty;
        }
    }

    /// <summary>
    /// 공식 런 저장(v4) 직렬화(<see cref="OfficialRunSave.Capture"/>·<see cref="OfficialRunSave.ToJson"/>)를 재사용하고
    /// 미저장 진행 대기 상태(상점 치명 제거 대기, 이벤트 치명/카드 선택 대기, 특수 전투 보상 대기)까지 포함한 결정적 런 상태 스냅샷 (PM-F07).
    /// </summary>
    public sealed class OfficialRunStateSnapshot
    {
        public IReadOnlyList<KeyValuePair<string, string>> Sections { get; }
        public string OfficialSaveJson { get; }
        public string CanonicalText { get; }
        /// <summary>보고·식별용 요약 SHA-256 해시.</summary>
        public string SummaryHash { get; }

        internal OfficialRunStateSnapshot(
            IReadOnlyList<KeyValuePair<string, string>> sections,
            string officialSaveJson,
            string canonicalText,
            string summaryHash)
        {
            Sections = OfficialSimFreeze.List(sections);
            OfficialSaveJson = officialSaveJson ?? string.Empty;
            CanonicalText = canonicalText ?? string.Empty;
            SummaryHash = summaryHash ?? string.Empty;
        }
    }

    /// <summary>
    /// 공식 Core 전투·런 상태의 결정적 스냅샷 캡처 및 구조화 동등성 비교기 (PM-F07).
    /// <list type="bullet">
    /// <item>요약 해시(<c>SummaryHash</c>)는 보고·식별 용도로만 제공하며, 실제 상태 동등성 판정은 섹션·필드별 전체 비교로 수행한다.</item>
    /// <item>런 상태는 공식 <see cref="OfficialRunSave.Capture"/> / <see cref="OfficialRunSave.ToJson"/>을 우선 재사용한다.</item>
    /// <item>전투 상태는 HP·MaxHP·Shield(일반/적페이즈 구획)·Crystal·NextTurnCrystal·ATK/DEF/MaxHP 수정자·기간형 버프·상태 스택/지속/유예·공격 가능/남은 공격·덱 4더미 순서 및 카드 런타임 상태·설치 함정·유물 사용/예약·적 대기열/웨이브 실제 구성·활성 선택·RNG 상태·큐 상태를 모두 포함한다.</item>
    /// </list>
    /// </summary>
    public static class OfficialStateComparer
    {
        // Core 읽기 전용 내부/비공개 필드 캐시 (Core 코드 수정 없이 읽기 전용으로만 조회)
        private static readonly FieldInfo StatusNormalShieldField =
            typeof(StatusContainer).GetField("_normalShield", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo StatusEnemyPhaseShieldField =
            typeof(StatusContainer).GetField("_enemyPhaseShield", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo StatusSkipNextExpiryField =
            typeof(StatusContainer).GetField("_skipNextExpiry", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo StatusAttackBuffsField =
            typeof(StatusContainer).GetField("_attackBuffs", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo StatusDefenseBuffsField =
            typeof(StatusContainer).GetField("_defenseBuffs", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo BattleReserveQueueField =
            typeof(BattleContext).GetField("_enemyReserveQueue", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo BattlePendingWavesField =
            typeof(BattleContext).GetField("_pendingWaves", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo BattlePendingChoiceField =
            typeof(BattleContext).GetField("_pendingChoice", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo BattleOfficialRelicsField =
            typeof(BattleContext).GetField("<OfficialRelics>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? typeof(BattleContext).GetField("_officialRelics", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly PropertyInfo BattleOfficialRelicsProp =
            typeof(BattleContext).GetProperty("OfficialRelics", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        private static readonly FieldInfo PlayerCorruptChaliceBurnField =
            typeof(RuntimePlayer).GetField("CorruptChaliceBurn", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo EnemyCounterDamageField =
            typeof(RuntimeEnemy).GetField("<CounterDamage>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo EnemyTempDefenseField =
            typeof(RuntimeEnemy).GetField("_temporaryDefense", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo EnemyDefenseTurnsField =
            typeof(RuntimeEnemy).GetField("_defenseTurns", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo FieldAllyReservationsField =
            typeof(BattleField).GetField("_allyReservations", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo FieldEnemyReservedOrderField =
            typeof(BattleField).GetField("_reservedEnemySlotOrder", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly StatusType[] AllStatusTypes =
            Enum.GetValues(typeof(StatusType)).Cast<StatusType>().OrderBy(s => (int)s).ToArray();

        /// <summary>전투 <see cref="BattleContext"/>의 결정적 전체 상태를 읽기 전용으로 캡처한다 (RNG/상태 소비 0).</summary>
        public static OfficialBattleStateSnapshot CaptureBattle(BattleContext ctx)
        {
            if (ctx == null)
            {
                var empty = new[] { new KeyValuePair<string, string>("Battle", "NULL") };
                return new OfficialBattleStateSnapshot(empty, "Battle=NULL", ComputeSha256("Battle=NULL"));
            }

            var sections = new List<KeyValuePair<string, string>>();
            var rng = ctx.Random.CaptureState();

            sections.Add(new KeyValuePair<string, string>("Meta", string.Join(";",
                "Turn=" + Inv(ctx.Turn),
                "State=" + ctx.State,
                "Outcome=" + ctx.Outcome,
                "Floor=" + Inv(ctx.BattleFloor),
                "Kind=" + ctx.BattleNodeKind,
                "Abandoned=" + Bool(ctx.IsAbandoned),
                "Emergency=" + Bool(ctx.Queue.EmergencyStopped),
                "QueuePending=" + Bool(ctx.Queue.HasPendingActions),
                "PendingDiscards=" + Inv(ctx.PendingDiscards))));

            sections.Add(new KeyValuePair<string, string>("Choice", FormatChoice(ctx)));

            sections.Add(new KeyValuePair<string, string>("Rng", string.Join(";",
                "Seed=" + Inv(rng.Seed),
                "S0=" + rng.S0.ToString(CultureInfo.InvariantCulture),
                "S1=" + rng.S1.ToString(CultureInfo.InvariantCulture),
                "S2=" + rng.S2.ToString(CultureInfo.InvariantCulture),
                "S3=" + rng.S3.ToString(CultureInfo.InvariantCulture),
                "Consumed=" + Inv(rng.ConsumedCount))));

            sections.Add(new KeyValuePair<string, string>("PlayerResources", ctx.Player == null
                ? "NULL"
                : string.Join(";",
                    "Crystal=" + Inv(ctx.Player.CurrentCrystal),
                    "NextTurnCrystal=" + Inv(ctx.Player.NextTurnCrystal),
                    "FusionCharge=" + Inv(ctx.Player.FusionCharge),
                    "FreeFusion=" + Bool(ctx.Player.FreeFusionAvailable),
                    "CorruptChaliceBurn=" + Inv(ReadIntField(PlayerCorruptChaliceBurnField, ctx.Player)))));

            sections.Add(new KeyValuePair<string, string>("PlayerUnit", ctx.Player == null ? "NULL" : FormatUnit(ctx, ctx.Player)));
            sections.Add(new KeyValuePair<string, string>("Allies", string.Join("|", ctx.Allies.Select(a => FormatUnit(ctx, a)))));
            sections.Add(new KeyValuePair<string, string>("Enemies", string.Join("|", ctx.Enemies.Select(e => FormatUnit(ctx, e)))));
            sections.Add(new KeyValuePair<string, string>("Boss", ctx.Field?.Boss == null ? "NONE" : FormatUnit(ctx, ctx.Field.Boss)));
            sections.Add(new KeyValuePair<string, string>("FieldReservations", FormatFieldReservations(ctx.Field)));
            sections.Add(new KeyValuePair<string, string>("EnemyReserves", FormatEnemyReserves(ctx)));

            var deck = ctx.Player?.Deck;
            sections.Add(new KeyValuePair<string, string>("Deck.Hand", deck == null ? "NULL" : FormatCards(deck.Hand)));
            sections.Add(new KeyValuePair<string, string>("Deck.Draw", deck == null ? "NULL" : FormatCards(deck.DrawPile)));
            sections.Add(new KeyValuePair<string, string>("Deck.Discard", deck == null ? "NULL" : FormatCards(deck.DiscardPile)));
            sections.Add(new KeyValuePair<string, string>("Deck.Exhaust", deck == null ? "NULL" : FormatCards(deck.ExhaustPile)));

            sections.Add(new KeyValuePair<string, string>("Traps", FormatTraps(ctx)));
            sections.Add(new KeyValuePair<string, string>("Relics", FormatRelics(ctx)));
            sections.Add(new KeyValuePair<string, string>("PendingFloorDebuffs", FormatPendingFloorDebuffs(ctx)));

            string canonical = string.Join("\n", sections.Select(kv => kv.Key + "=" + kv.Value));
            return new OfficialBattleStateSnapshot(sections, canonical, ComputeSha256(canonical));
        }

        /// <summary>
        /// 런 상태 <see cref="RunState"/>의 결정적 전체 상태를 캡처한다 (PM-F07).
        /// 공식 <see cref="OfficialRunSave.Capture"/> / <see cref="OfficialRunSave.ToJson"/>을 재사용하고,
        /// 미저장 확인 대기 상태(상점 치명 제거, 이벤트 치명/카드 대기, 특수 전투 보상)까지 함께 기록한다.
        /// </summary>
        public static OfficialRunStateSnapshot CaptureRun(
            RunState run,
            OfficialRunSavePhase savePhase,
            OfficialSimOutcome outcome,
            string endReason,
            int pendingEventLethalGeneration = 0,
            IReadOnlyList<string> pendingSpecialCards = null,
            IReadOnlyList<string> pendingEventCardChoices = null)
        {
            if (run == null)
            {
                var empty = new[]
                {
                    new KeyValuePair<string, string>("Run", "NULL"),
                    new KeyValuePair<string, string>("Outcome", outcome + ":" + (endReason ?? ""))
                };
                string text = string.Join("\n", empty.Select(kv => kv.Key + "=" + kv.Value));
                return new OfficialRunStateSnapshot(empty, string.Empty, text, ComputeSha256(text));
            }

            var dto = OfficialRunSave.Capture(run, savePhase);
            // 비결정적 실행 시간 메타데이터만 0으로 정규화(헤드리스 시뮬레이터에서는 0이지만 명시적으로 고정)
            if (dto.Statistics != null) dto.Statistics.ActivePlayMilliseconds = 0;
            if (dto.Settlement != null) dto.Settlement.ActivePlayMilliseconds = 0;

            string saveJson = OfficialRunSave.ToJson(dto);

            // 미저장 인메모리 비전투 대기 상태(치명 확인 대기·특수 전투 카드 대기·이벤트 카드 선택 대기)
            string pendingShopLethal = "NONE";
            if (!string.IsNullOrEmpty(run.CurrentNodeId)
                && run.TryGetOfficialShopVisit(run.CurrentNodeId, out var visit)
                && visit != null
                && visit.HasPendingLethalRemoval)
            {
                pendingShopLethal = string.Join(";",
                    "Gen=" + Inv(visit.PendingRemovalGeneration),
                    "CardInstanceId=" + (visit.PendingRemovalCardInstanceId.HasValue ? Inv(visit.PendingRemovalCardInstanceId.Value) : "null"),
                    "CardId=" + (visit.PendingRemovalCardId ?? ""));
            }

            var sections = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("SimOutcome", outcome.ToString()),
                new KeyValuePair<string, string>("SimEndReason", endReason ?? string.Empty),
                new KeyValuePair<string, string>("SavePhase", savePhase.ToString()),
                new KeyValuePair<string, string>("PendingShopLethal", pendingShopLethal),
                new KeyValuePair<string, string>("PendingEventLethalGen", Inv(pendingEventLethalGeneration)),
                new KeyValuePair<string, string>("PendingEventCardChoices", pendingEventCardChoices == null ? "" : string.Join(",", pendingEventCardChoices)),
                new KeyValuePair<string, string>("PendingSpecialCards", pendingSpecialCards == null ? "" : string.Join(",", pendingSpecialCards)),
                new KeyValuePair<string, string>("OfficialRunSaveV4Json", saveJson)
            };

            string canonical = string.Join("\n", sections.Select(kv => kv.Key + "=" + kv.Value));
            return new OfficialRunStateSnapshot(sections, saveJson, canonical, ComputeSha256(canonical));
        }

        /// <summary>두 전투 스냅샷의 모든 섹션을 구조적으로 비교하여 불일치 항목 전체를 반환한다.</summary>
        public static OfficialStateComparisonResult CompareBattle(OfficialBattleStateSnapshot a, OfficialBattleStateSnapshot b)
        {
            if (a == null && b == null) return new OfficialStateComparisonResult(true, Array.Empty<string>(), string.Empty, string.Empty);
            if (a == null || b == null) return new OfficialStateComparisonResult(false, new[] { "SnapshotNullMismatch" }, a?.SummaryHash, b?.SummaryHash);
            return CompareSections(a.Sections, b.Sections, a.SummaryHash, b.SummaryHash);
        }

        /// <summary>두 런 스냅샷의 모든 섹션을 구조적으로 비교하여 불일치 항목 전체를 반환한다.</summary>
        public static OfficialStateComparisonResult CompareRun(OfficialRunStateSnapshot a, OfficialRunStateSnapshot b)
        {
            if (a == null && b == null) return new OfficialStateComparisonResult(true, Array.Empty<string>(), string.Empty, string.Empty);
            if (a == null || b == null) return new OfficialStateComparisonResult(false, new[] { "SnapshotNullMismatch" }, a?.SummaryHash, b?.SummaryHash);
            return CompareSections(a.Sections, b.Sections, a.SummaryHash, b.SummaryHash);
        }

        private static OfficialStateComparisonResult CompareSections(
            IReadOnlyList<KeyValuePair<string, string>> a,
            IReadOnlyList<KeyValuePair<string, string>> b,
            string hashA,
            string hashB)
        {
            var diffs = new List<string>();
            int max = Math.Max(a.Count, b.Count);
            for (int i = 0; i < max; i++)
            {
                if (i >= a.Count)
                {
                    diffs.Add("MissingInA:" + b[i].Key);
                    continue;
                }
                if (i >= b.Count)
                {
                    diffs.Add("MissingInB:" + a[i].Key);
                    continue;
                }
                if (!string.Equals(a[i].Key, b[i].Key, StringComparison.Ordinal))
                {
                    diffs.Add("SectionOrderMismatch:" + a[i].Key + " vs " + b[i].Key);
                    continue;
                }
                if (!string.Equals(a[i].Value, b[i].Value, StringComparison.Ordinal))
                {
                    string previewA = Truncate(a[i].Value, 160);
                    string previewB = Truncate(b[i].Value, 160);
                    diffs.Add($"{a[i].Key}: A=[{previewA}] != B=[{previewB}]");
                }
            }
            return new OfficialStateComparisonResult(diffs.Count == 0, diffs, hashA, hashB);
        }

        private static string FormatChoice(BattleContext ctx)
        {
            var active = ctx.ActiveChoice;
            bool hasPendingDelegate = BattlePendingChoiceField != null && BattlePendingChoiceField.GetValue(ctx) != null;
            if (active == null)
                return "Active=0;PendingDelegate=" + Bool(hasPendingDelegate);
            return string.Join(";",
                "Active=1",
                "Seq=" + Inv(active.Id.Sequence),
                "Type=" + active.GetType().FullName,
                "PendingDelegate=" + Bool(hasPendingDelegate));
        }

        private static string FormatUnit(BattleContext ctx, RuntimeUnit u)
        {
            var slot = ctx.Field != null ? ctx.Field.PositionOf(u) : null;
            int normalShield = ReadIntField(StatusNormalShieldField, u.Statuses);
            int enemyPhaseShield = ReadIntField(StatusEnemyPhaseShieldField, u.Statuses);

            var parts = new List<string>
            {
                "Id=" + u.UnitId,
                "Data=" + u.DataId,
                "Team=" + u.Team,
                "Slot=" + (slot.HasValue ? slot.Value.ToString() : "None"),
                "HP=" + Inv(u.CurrentHP),
                "MaxHP=" + FormatStat(u.MaxHP),
                "Atk=" + FormatStat(u.Attack),
                "Def=" + FormatStat(u.Defense),
                "EffDef=" + Inv(u.EffectiveDefense),
                "PosDef=" + Inv(u.PositionDefBonus),
                "Shield=" + Inv(u.Shield) + "(" + Inv(normalShield) + "+" + Inv(enemyPhaseShield) + ")",
                "Dead=" + Bool(u.IsDead),
                "Spawn=" + Inv(u.SpawnRound),
                "Flags=" + FormatFlags(u.Flags),
                "Tags=" + string.Join(",", u.Tags),
                "Statuses=" + FormatStatuses(u.Statuses)
            };

            if (u is RuntimeMonster m)
            {
                parts.Add("Monster=" + string.Join(",",
                    "Token=" + Bool(m.IsToken),
                    "Fusion=" + Bool(m.IsFusionResult),
                    "Lvl=" + Inv(m.Level),
                    "RemAtk=" + Inv(m.RemainingAttacks),
                    "CanAtk=" + Bool(m.CanBasicAttack(ctx.Turn)),
                    "InhMulti=" + Inv(m.InherentMultiAttackBonus),
                    "BonusAtk=" + Inv(m.BonusAttacksThisTurn),
                    "ConsumedAtk=" + Inv(m.AttacksConsumedThisTurn),
                    "ImmAtk=" + Bool(m.HasImmediateAttack),
                    "RevRound=" + (m.RevivedRound.HasValue ? Inv(m.RevivedRound.Value) : "null"),
                    "Growth=" + Inv(m.GrowthStacks),
                    "EvoStage=" + Inv(m.EvolutionStage),
                    "EvoProg=" + Inv(m.EvolutionProgress),
                    "EvoAct=" + Bool(m.EvolutionActivated),
                    "HasEvo=" + Bool(m.HasEvolved),
                    "Elem=" + (m.ElementEnhancement.HasValue ? m.ElementEnhancement.Value.ToString() : "null"),
                    "ElemRound=" + (m.ElementTransformedRound.HasValue ? Inv(m.ElementTransformedRound.Value) : "null"),
                    "ArchRev=" + Bool(m.ArchangelRevivalUsed),
                    "SrcCard=" + (m.SourceCard != null ? Inv(m.SourceCard.InstanceId) : "null")));
            }
            else if (u is RuntimeEnemy e)
            {
                parts.Add("Enemy=" + string.Join(",",
                    "Boss=" + Bool(e.IsBoss),
                    "ExecAura=" + Inv(e.ExecuteAuraTurns),
                    "Counter=" + Inv(ReadIntField(EnemyCounterDamageField, e)),
                    "TmpDef=" + Inv(ReadIntField(EnemyTempDefenseField, e)),
                    "DefTurns=" + Inv(ReadIntField(EnemyDefenseTurnsField, e))));
            }

            return string.Join(";", parts);
        }

        private static string FormatStat(RuntimeStat s) =>
            string.Format(
                CultureInfo.InvariantCulture,
                "{0}/{1}/{2:R}/{3}",
                s.BaseValue,
                s.AdditiveModifier,
                s.MultiplicativeModifier,
                s.FinalValue);

        private static string FormatFlags(RuntimeBattleFlags f) =>
            string.Concat(
                Bool(f.Invincible),
                Bool(f.Untargetable),
                Bool(f.Silenced),
                Bool(f.Frozen),
                Bool(f.CannotHeal),
                Bool(f.CannotDraw));

        private static string FormatStatuses(StatusContainer statuses)
        {
            var skipSet = StatusSkipNextExpiryField?.GetValue(statuses) as HashSet<StatusType>;
            var entries = new List<string>();
            foreach (var type in AllStatusTypes)
            {
                int val = statuses.Stacks(type);
                int life = statuses.LifetimeKey(type);
                bool skip = skipSet != null && skipSet.Contains(type);
                if (val != 0 || life != 0 || skip)
                    entries.Add($"{type}:{Inv(val)}#{Inv(life)}:{Bool(skip)}");
            }
            string atkBuffs = FormatTimedBuffs(StatusAttackBuffsField?.GetValue(statuses) as IEnumerable);
            string defBuffs = FormatTimedBuffs(StatusDefenseBuffsField?.GetValue(statuses) as IEnumerable);
            return "[" + string.Join(",", entries) + "]"
                + "/AtkBuffs(" + Inv(statuses.TimedAttackBonus) + ")=" + atkBuffs
                + "/DefBuffs(" + Inv(statuses.TimedDefenseBonus) + ")=" + defBuffs;
        }

        private static string FormatTimedBuffs(IEnumerable list)
        {
            if (list == null) return "[]";
            var items = new List<string>();
            foreach (var item in list)
            {
                if (item == null) continue;
                var t = item.GetType();
                string defId = t.GetField("DefinitionId")?.GetValue(item) as string ?? "";
                int amt = (int)(t.GetField("Amount")?.GetValue(item) ?? 0);
                int rounds = (int)(t.GetField("Rounds")?.GetValue(item) ?? 0);
                bool skip = (bool)(t.GetField("SkipNextExpiry")?.GetValue(item) ?? false);
                int key = (int)(t.GetField("Key")?.GetValue(item) ?? 0);
                items.Add($"{defId}#{Inv(key)}:{Inv(amt)}x{Inv(rounds)}:{Bool(skip)}");
            }
            return "[" + string.Join(",", items) + "]";
        }

        private static string FormatCards(IReadOnlyList<RuntimeCard> cards)
        {
            if (cards == null) return "";
            return string.Join("|", cards.Select(c => string.Join(":",
                Inv(c.InstanceId),
                c.CardId,
                c.OriginalCardId,
                Inv(c.Cost),
                Inv(c.CombatCostDiscount),
                Bool(c.TopDirectUsedInBattle),
                Bool(c.IsEthereal),
                Bool(c.ExhaustOnUse),
                Bool(c.HasEcho),
                c.EchoOriginalInstanceId.HasValue ? Inv(c.EchoOriginalInstanceId.Value) : "-",
                Bool(c.FromFusion),
                Bool(c.IsFromRunDeck),
                Bool(c.IsBattleFusionResult),
                c.Zone.ToString(),
                c.DeathMark != null ? c.DeathMark.ToString() : "-")));
        }

        private static string FormatTraps(BattleContext ctx)
        {
            if (ctx.Traps == null) return "NULL";
            return string.Join("|", ctx.Traps.Installed.Select(t => string.Join(":",
                Inv(t.InstallSeq),
                Inv(t.Card.InstanceId),
                t.Card.CardId,
                Inv(t.InstalledRound),
                t.Definition.EffectId,
                t.Definition.Condition.ToString(),
                t.Definition.ConditionStatus.HasValue ? t.Definition.ConditionStatus.Value.ToString() : "-",
                t.Definition.Scope ?? "",
                t.Definition.ExpireRounds.HasValue ? Inv(t.Definition.ExpireRounds.Value) : "-",
                t.RoundsLeft(ctx.Turn).HasValue ? Inv(t.RoundsLeft(ctx.Turn).Value) : "-")));
        }

        private static string FormatRelics(BattleContext ctx)
        {
            object state = BattleOfficialRelicsProp != null
                ? BattleOfficialRelicsProp.GetValue(ctx)
                : BattleOfficialRelicsField?.GetValue(ctx);
            string baseRelics = string.Join(",", ctx.Relics);
            if (state == null) return "List=[" + baseRelics + "];State=NULL";

            var t = state.GetType();
            string[] boolFields =
            {
                "S01Used", "S02Used", "S03Used", "S04Used", "S01DiscountReserved", "ApplyingS04",
                "N01Used", "N02Used", "N03Used", "N04Used", "N05Used", "N06Used", "N07Used",
                "B01Used", "B02Used", "B03Used", "B04Used", "PendingN04", "PendingB01"
            };
            var flags = new List<string>();
            foreach (string name in boolFields)
            {
                var fi = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (fi != null && fi.GetValue(state) is bool b && b) flags.Add(name);
            }
            bool hasPendingN03 = t.GetField("PendingN03", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(state) != null;
            if (hasPendingN03) flags.Add("PendingN03");
            var shieldTargets = t.GetField("PendingShieldTargets", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(state) as IEnumerable;
            var shieldIds = new List<string>();
            if (shieldTargets != null)
            {
                foreach (var u in shieldTargets)
                    if (u is RuntimeUnit ru) shieldIds.Add(ru.UnitId);
            }
            return "List=[" + baseRelics + "];Flags=[" + string.Join(",", flags) + "];PendingShield=[" + string.Join(",", shieldIds) + "]";
        }

        private static string FormatEnemyReserves(BattleContext ctx)
        {
            var queueItems = new List<string>();
            if (BattleReserveQueueField?.GetValue(ctx) is IEnumerable q)
            {
                foreach (var item in q)
                {
                    if (item is RuntimeEnemy e)
                        queueItems.Add($"{e.UnitId}:{e.DataId}:{Inv(e.CurrentHP)}/{Inv(e.MaxHP.FinalValue)}/{Inv(e.Attack.FinalValue)}/{Inv(e.Defense.FinalValue)}");
                }
            }
            var waveItems = new List<string>();
            if (BattlePendingWavesField?.GetValue(ctx) is IEnumerable waves)
            {
                foreach (var w in waves)
                {
                    if (w is RuntimeEnemy[] arr)
                        waveItems.Add("[" + string.Join(",", arr.Select(e => $"{e.UnitId}:{e.DataId}:{Inv(e.CurrentHP)}/{Inv(e.Attack.FinalValue)}")) + "]");
                }
            }
            return string.Join(";",
                "Spawned=" + Inv(ctx.TotalSpawnedNonBossEnemies),
                "QueueCount=" + Inv(ctx.EnemyReserveQueueCount),
                "PendingReserveCount=" + Inv(ctx.PendingReserveEnemyCount),
                "PendingWaveCount=" + Inv(ctx.PendingWaveCount),
                "Queue=[" + string.Join(",", queueItems) + "]",
                "Waves=[" + string.Join(",", waveItems) + "]");
        }

        private static string FormatFieldReservations(BattleField field)
        {
            if (field == null) return "NULL";
            var allyRes = new List<string>();
            if (FieldAllyReservationsField?.GetValue(field) is Array arr)
            {
                for (int i = 0; i < arr.Length; i++)
                {
                    var rec = arr.GetValue(i);
                    allyRes.Add(rec == null ? "-" : Inv(i));
                }
            }
            var enemyRes = new List<string>();
            if (FieldEnemyReservedOrderField?.GetValue(field) is IEnumerable en)
            {
                foreach (var slot in en) enemyRes.Add(slot.ToString());
            }
            return "AllyRes=[" + string.Join(",", allyRes) + "];EnemyRes=[" + string.Join(",", enemyRes) + "]";
        }

        private static string FormatPendingFloorDebuffs(BattleContext ctx)
        {
            var list = ctx.PendingFloorDebuffCandidates;
            if (list == null || list.Count == 0) return "[]";
            return "[" + string.Join(",", list.Select(c => $"{c.DefinitionId}:{Inv(c.Floor)}:{c.SourceKind}:{c.CauseId}")) + "]";
        }

        private static int ReadIntField(FieldInfo field, object target)
        {
            if (field == null || target == null) return 0;
            object v = field.GetValue(target);
            return v is int i ? i : 0;
        }

        private static string Inv(int v) => v.ToString(CultureInfo.InvariantCulture);
        private static string Inv(long v) => v.ToString(CultureInfo.InvariantCulture);
        private static string Bool(bool v) => v ? "1" : "0";
        private static string Truncate(string s, int max) =>
            string.IsNullOrEmpty(s) || s.Length <= max ? (s ?? string.Empty) : s.Substring(0, max) + "...";

        internal static string ComputeSha256(string text)
        {
            byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text ?? string.Empty));
            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++) sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }
    }
}
