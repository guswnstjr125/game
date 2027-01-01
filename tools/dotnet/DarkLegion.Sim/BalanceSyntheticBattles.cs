using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>합성 전투 1회의 기록. 공식 60,000런과 클래스 승률에 더하지 않는다 (상세 설계 §6.4.6 FV-04).</summary>
    public sealed class BalanceSyntheticRow
    {
        public string Deck { get; set; }
        public string ClassId { get; set; }
        public string PolicyId { get; set; }
        public string PolicyVersion { get; set; }
        public string Encounter { get; set; }
        public int Seed { get; set; }
        public string Outcome { get; set; }
        public int Rounds { get; set; }
        public int HpEnd { get; set; }
        public long[] Damage { get; set; }
        public long[] Protection { get; set; }
        public int TrapsInstalled { get; set; }
        public int TrapsFired { get; set; }
        public int TrapCapRounds { get; set; }
        /// <summary>순수 조건을 어겼거나 검산이 맞지 않은 이유. 비어 있지 않으면 버리지 않고 오류로 센다.</summary>
        public string[] Errors { get; set; }
    }

    /// <summary>목표 덱만 들고 시작하는 합성 전투: HP 80/80, 크리스탈 3, 유물·버프·디버프·강화 없음. 전투 규칙과 정책은 공식 그대로다.</summary>
    public static class BalanceSyntheticBattles
    {
        public static readonly string[] PureMagicDecks = { "D-MAG-NEC", "D-ELE-2", "D-MAG-BEA", "D-MAG-HOL" };
        public const string PureTrapDeck = "D-PTR-BEA";

        /// <summary>순수 마법은 보스 5종, 순수 함정은 5층 인카운터 25종 전부다.</summary>
        public static IEnumerable<(string Deck, string Encounter, string Policy)> Plan()
        {
            var encounters = Enumerable.Range(1, 5).SelectMany(f => new[] { "N1", "N2", "N3", "E1", "B1" }.Select(k => "ENC.F" + f + "." + k)).ToArray();
            var cells = PureMagicDecks.SelectMany(d => encounters.Where(e => e.EndsWith("B1", StringComparison.Ordinal)).Select(e => (d, e))).Concat(encounters.Select(e => (PureTrapDeck, e)));
            return cells.SelectMany(c => OfficialStrategyPolicyIds.All.Select(p => (c.Item1, c.Item2, p)));
        }

        public static IReadOnlyList<BalanceSyntheticRow> Run(OfficialCoreSimulator simulator, string deckId, string encounterId, string policyId, int seeds)
        {
            var cards = BalanceArms.DeckCards(deckId).ToArray();
            string cls = BalanceArms.DeckClass(deckId);
            bool trapDeck = deckId == PureTrapDeck;
            var policy = OfficialStrategyPolicies.Create(policyId, simulator.Catalog);
            var rows = new List<BalanceSyntheticRow>();
            for (int seed = 1; seed <= seeds; seed++)
            {
                var request = new OfficialBattleSimRequest { ClassId = cls, EncounterId = encounterId, RunSeed = seed, BattleSeed = seed, RecordCommandTrace = true };
                var result = simulator.RunScenarioBattle(request, policy, run => { DlHbeEvaluator.ReplaceDeck(run, cards); BalanceArms.ReplaceStartingRelics(run, null); }, out var telemetry);
                var battle = result.Battles.SingleOrDefault();
                var tel = telemetry.Battles.SingleOrDefault();
                var tcr = tel == null ? null : OfficialTcr1Engine.EvaluateBattle(tel.Tcr1Input);
                long[] Categories(IReadOnlyDictionary<Tcr1Category, long> map) => Enum.GetValues(typeof(Tcr1Category)).Cast<Tcr1Category>().Select(c => map != null && map.TryGetValue(c, out long v) ? v : 0L).ToArray();
                var damage = Categories(tcr?.DamageByCategory);
                var protection = Categories(tcr?.ProtectionByCategory);
                var errors = new List<string>();
                if (battle == null || tcr == null) errors.Add("NO_BATTLE_RECORD:" + result.ErrorCode + ":" + result.ErrorDetail);
                else
                {
                    if (!tcr.IsValid) errors.Add("TCR1_INVALID");
                    if (battle.SimOutcome == OfficialSimOutcome.SimulationError || battle.SimOutcome == OfficialSimOutcome.IllegalCommand) errors.Add(battle.SimOutcome + ":" + result.ErrorCode);
                    if (tel.PeakAllySlotsOccupied > 0) errors.Add("ALLY_FIELDED");
                    if (damage[(int)Tcr1Category.Summon] + protection[(int)Tcr1Category.Summon] > 0) errors.Add("SUMMON_CONTRIBUTION");
                    if (!trapDeck && damage[(int)Tcr1Category.Trap] + protection[(int)Tcr1Category.Trap] > 0) errors.Add("TRAP_CONTRIBUTION");
                }
                rows.Add(new BalanceSyntheticRow
                {
                    Deck = deckId, ClassId = cls, PolicyId = policyId, PolicyVersion = policy.PolicyVersion, Encounter = encounterId, Seed = seed, Outcome = battle?.SimOutcome.ToString() ?? "None",
                    Rounds = battle?.Turns ?? 0, HpEnd = battle?.HpEnd ?? 0, Damage = damage, Protection = protection, TrapsInstalled = battle?.TrapsInstalled ?? 0, TrapsFired = battle?.TrapsFired ?? 0,
                    TrapCapRounds = tel?.TrapCapReachedRounds ?? 0, Errors = errors.ToArray()
                });
            }
            return rows;
        }

        public static void RunAndStore(OfficialCoreSimulator simulator, (string Deck, string Encounter, string Policy) cell, int seeds, string directory, string commit)
        {
            string path = Path.Combine(directory, $"synthetic-{cell.Deck}-{cell.Encounter}-{cell.Policy}-{seeds}.jsonl.gz");
            string assembly = BalanceMeasurement.AssemblyHash, fingerprint = simulator.Catalog.ContentFingerprint;
            if (File.Exists(path))
            {
                var old = JsonDocument.Parse(BalanceShardFile.ReadLines(path)[0]).RootElement;
                if (old.GetProperty("commit").GetString() == commit && old.GetProperty("assemblySha256").GetString() == assembly && old.GetProperty("contentFingerprint").GetString() == fingerprint) return;
                throw new InvalidDataException("다른 기준으로 잰 합성 전투가 있다: " + path);
            }
            var rows = Run(simulator, cell.Deck, cell.Encounter, cell.Policy, seeds).Select(r => JsonSerializer.Serialize(r)).ToArray();
            string header = JsonSerializer.Serialize(new { commit, assemblySha256 = assembly, contentFingerprint = fingerprint, runs = rows.Length, rowsSha256 = BalanceShardFile.HashOf(rows) });
            BalanceShardFile.WriteLines(path, new[] { header }.Concat(rows));
        }
    }
}
