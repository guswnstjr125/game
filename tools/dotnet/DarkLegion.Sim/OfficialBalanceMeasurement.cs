using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 한 측정군의 조건 (IMP-064). 공식 표본은 <see cref="BalanceArms.Official"/> 하나뿐이고,
    /// 나머지는 조건을 일부러 바꾼 비교·전략 측정이라 공식 60,000런에 더하지 않는다.
    /// </summary>
    public sealed class BalanceArm
    {
        public string Id { get; }
        public OfficialSeedSetKind SeedSetKind { get; }
        public bool IsOfficialSample { get; }
        /// <summary>공식 정책을 감싸 카드 선택 목표만 바꾼다. null이면 공식 정책 그대로다.</summary>
        internal Func<IOfficialSimulationPolicy, string, IOfficialSimulationPolicy> Wrap { get; }
        /// <summary>런을 시작한 직후의 유물만 바꾼다. null이면 공식 시작 상태다.</summary>
        internal Action<OfficialRunCheckpointSession, string, long> RunStart { get; }

        internal BalanceArm(string id, OfficialSeedSetKind seedSetKind, bool isOfficialSample,
            Func<IOfficialSimulationPolicy, string, IOfficialSimulationPolicy> wrap = null, Action<OfficialRunCheckpointSession, string, long> runStart = null)
        {
            Id = id;
            SeedSetKind = seedSetKind;
            IsOfficialSample = isOfficialSample;
            Wrap = wrap;
            RunStart = runStart;
        }
    }

    /// <summary>한 번에 재고 한 파일로 남기는 시드 묶음.</summary>
    public sealed class BalanceShard
    {
        public BalanceArm Arm { get; }
        public long SeedStart { get; }
        public int SeedCount { get; }
        public IReadOnlyList<string> ClassIds { get; }
        public IReadOnlyList<string> PolicyIds { get; }
        public int RunCount => SeedCount * ClassIds.Count * PolicyIds.Count;
        /// <summary>같은 시드라도 대상 칸이 다르면 다른 묶음이다.</summary>
        public string Key => string.Format(CultureInfo.InvariantCulture, "{0}-{1}-{2}-{3}-{4}", Arm.Id, SeedStart, SeedCount,
            string.Join("+", ClassIds), string.Join("+", PolicyIds.Select(p => p.Replace("BOT-", string.Empty))));

        public BalanceShard(BalanceArm arm, long seedStart, int seedCount, IEnumerable<string> classIds, IEnumerable<string> policyIds)
        {
            Arm = arm ?? throw new ArgumentNullException(nameof(arm));
            if (seedCount < 1) throw new ArgumentOutOfRangeException(nameof(seedCount));
            SeedStart = seedStart;
            SeedCount = seedCount;
            ClassIds = OfficialSimFreeze.List(classIds);
            PolicyIds = OfficialSimFreeze.List(policyIds);
        }
    }

    public enum BalanceShardStatus { Measured, AlreadyComplete }

    /// <summary>골드가 바뀐 한 번. 원인은 바로 앞에 실행한 런 명령이다.</summary>
    public sealed class BalanceGoldMove
    {
        public int Floor { get; set; }
        public string NodeKind { get; set; }
        public string Cause { get; set; }
        public int Amount { get; set; }
        /// <summary>바뀌기 직전의 골드.</summary>
        public int Before { get; set; }
    }

    public sealed class BalanceBattleRow
    {
        public int Floor { get; set; }
        public int Node { get; set; }
        public string Encounter { get; set; }
        public string Kind { get; set; }
        public string Outcome { get; set; }
        public int Rounds { get; set; }
        public int HpStart { get; set; }
        public int HpEnd { get; set; }
        public int Commands { get; set; }
        public int TrapsInstalled { get; set; }
        public int TrapsFired { get; set; }
        public int ExactRepeats { get; set; }
        public int BoardRepeats { get; set; }
        public string ObservationFailure { get; set; }
        /// <summary>TCR-1 기여. 순서는 <see cref="Tcr1Category"/>의 값 순서다.</summary>
        public long[] Damage { get; set; }
        public long[] Protection { get; set; }
        public string Segment { get; set; }
        public int Sacrifices { get; set; }
        public int Fusions { get; set; }
        public int Evolutions { get; set; }
        public int Revives { get; set; }
        public int PeakAllies { get; set; }
    }

    /// <summary>런 1건의 보존 기록. 표본 자격은 실행할 때 판정한 값을 그대로 담고, 다시 읽어도 같은 사실이 된다.</summary>
    public sealed class BalanceRunRow
    {
        public string Arm { get; set; }
        public string ClassId { get; set; }
        public string PolicyId { get; set; }
        public string PolicyVersion { get; set; }
        public long Seed { get; set; }
        public long PolicySeed { get; set; }
        public string RunId { get; set; }
        public string SeedSetKind { get; set; }
        public string SourceKind { get; set; }
        public string SettingsKey { get; set; }
        public string ContentFingerprint { get; set; }
        public bool Accepted { get; set; }
        public bool Scoped { get; set; }
        public bool Tcr1Invalid { get; set; }
        public string[] RejectionReasons { get; set; }
        public string[] UsageLimitViolations { get; set; }
        public string Outcome { get; set; }
        public string EndReason { get; set; }
        public string ErrorCode { get; set; }
        public string ErrorDetail { get; set; }
        public string Cap { get; set; }
        public int IllegalCommands { get; set; }
        public int FloorReached { get; set; }
        public int NodesCompleted { get; set; }
        public int[] ClearedFloors { get; set; }
        public string FinalNode { get; set; }
        public int FinalHp { get; set; }
        public int FinalMaxHp { get; set; }
        public int StartGold { get; set; }
        public int FinalGold { get; set; }
        public int Commands { get; set; }
        public string[] StartRelics { get; set; }
        public string[] FinalDeck { get; set; }
        public string[] FinalRelics { get; set; }
        public string CommandTraceHash { get; set; }
        public string EventLedgerHash { get; set; }
        public string FinalStateHash { get; set; }
        public string Strategy { get; set; }
        /// <summary>경로|카드 ID 형태의 획득·제거 순서 기록.</summary>
        public string[] Acquired { get; set; }
        public string[] Removed { get; set; }
        /// <summary>이벤트 ID|선택지(없으면 -)|사망 여부.</summary>
        public string[] Events { get; set; }
        public Dictionary<string, int> Played { get; set; }
        /// <summary>층:명령 → 횟수. 휴식·상점·이벤트·보상에서 무엇을 골랐는지.</summary>
        public Dictionary<string, int> RunCommands { get; set; }
        public List<BalanceGoldMove> GoldMoves { get; set; }
        public int AutoAttackBypasses { get; set; }
        public double ElapsedMs { get; set; }
        public List<BalanceBattleRow> Battles { get; set; }

        public OfficialSampleFact ToSampleFact() => new OfficialSampleFact("default", ClassId, PolicyId, Seed,
            (OfficialSeedSetKind)Enum.Parse(typeof(OfficialSeedSetKind), SeedSetKind), (OfficialRunSourceKind)Enum.Parse(typeof(OfficialRunSourceKind), SourceKind),
            Accepted, Scoped, Tcr1Invalid, PolicyVersion, SettingsKey, ContentFingerprint, UsageLimitViolations);
    }

    /// <summary>묶음 파일의 첫 줄. 기준이 다른 묶음이 섞이는 것을 막는 근거다.</summary>
    public sealed class BalanceShardHeader
    {
        public string Shard { get; set; }
        public string Arm { get; set; }
        public string Commit { get; set; }
        /// <summary>실제로 실행한 시뮬레이터 어셈블리의 SHA-256.</summary>
        public string AssemblySha256 { get; set; }
        public string ContentFingerprint { get; set; }
        public string Policies { get; set; }
        public int Runs { get; set; }
        /// <summary>뒤따르는 런 기록 줄 전체의 SHA-256.</summary>
        public string RowsSha256 { get; set; }
    }

    /// <summary>압축한 줄 단위 묶음 파일. 첫 줄은 머리말, 그 뒤 한 줄이 런 1건이다.</summary>
    public sealed class BalanceShardFile
    {
        public BalanceShardHeader Header { get; private set; }
        public IReadOnlyList<BalanceRunRow> Rows { get; private set; }

        public static string PathOf(string directory, BalanceShard shard) => Path.Combine(directory, shard.Key + ".jsonl.gz");
        public static string ReportPathOf(string shardPath) => shardPath.Replace(".jsonl.gz", ".report.json.gz");

        public static BalanceShardFile Read(string path)
        {
            var lines = ReadLines(path);
            if (lines.Count == 0) throw new InvalidDataException("빈 묶음 파일: " + path);
            var header = JsonSerializer.Deserialize<BalanceShardHeader>(lines[0]);
            var body = lines.Skip(1).ToArray();
            if (body.Length != header.Runs || HashOf(body) != header.RowsSha256)
                throw new InvalidDataException($"묶음 내용이 머리말과 다르다: {path} ({body.Length}/{header.Runs}건)");
            return new BalanceShardFile { Header = header, Rows = body.Select(l => JsonSerializer.Deserialize<BalanceRunRow>(l)).ToArray() };
        }

        public static IReadOnlyList<string> ReadLines(string path)
        {
            var lines = new List<string>();
            using (var reader = new StreamReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress), new UTF8Encoding(false)))
                while (reader.ReadLine() is string line) lines.Add(line);
            return lines;
        }

        /// <summary>임시 이름으로 다 쓴 뒤 이름을 바꾼다. 도중에 멈추면 완료된 묶음으로 보이지 않는다.</summary>
        public static void WriteLines(string path, IEnumerable<string> lines)
        {
            string temp = path + ".tmp";
            using (var writer = new StreamWriter(new GZipStream(File.Create(temp), CompressionLevel.Optimal), new UTF8Encoding(false)) { NewLine = "\n" })
                foreach (string line in lines) writer.WriteLine(line);
            File.Move(temp, path, overwrite: true);
        }

        internal static string HashOf(IEnumerable<string> rows) => OfficialStateComparer.ComputeSha256(string.Join("\n", rows));
    }

    /// <summary>다시 읽은 묶음 전체의 표본 판정.</summary>
    public sealed class BalanceCheck
    {
        public int Shards { get; internal set; }
        public int Rows { get; internal set; }
        public IReadOnlyList<string> Commits { get; internal set; }
        public IReadOnlyList<string> Assemblies { get; internal set; }
        public IReadOnlyList<string> DuplicateRunKeys { get; internal set; }
        public OfficialSampleReport Sample { get; internal set; }
        public IReadOnlyDictionary<string, WilsonInterval> WinRates { get; internal set; }
    }

    /// <summary>
    /// 공식 시뮬레이터·정책·통계 엔진을 부르기만 하는 대량 측정 (IMP-064). 규칙·정책·승패를 바꾸지 않는다.
    /// 묶음마다 통계 엔진의 보고서를 함께 남기고, 표본 자격은 저장한 기록 전체를 다시 읽어 공식 판정기로 정한다.
    /// </summary>
    public static class BalanceMeasurement
    {
        public static IEnumerable<BalanceShard> PlanOfficial(int seedsPerShard) =>
            Plan(BalanceArms.Official, OfficialSeedPlan.OfficialReferenceHoldoutSeedStart, OfficialSampleReport.RequiredSeedsPerCell, seedsPerShard);

        public static IEnumerable<BalanceShard> Plan(BalanceArm arm, long seedStart, int seedCount, int seedsPerShard, IEnumerable<string> classIds = null)
        {
            var classes = (classIds ?? OfficialFullRunSuite.ClassIds).ToArray();
            for (int done = 0; done < seedCount; done += seedsPerShard)
                yield return new BalanceShard(arm, seedStart + done, Math.Min(seedsPerShard, seedCount - done), classes, OfficialStrategyPolicyIds.All);
        }

        /// <summary>측정군의 정해진 시드 범위. 공식 표본은 항상 5,000개이고, 비교군은 같은 확인용 시드, 전략 덱은 튠 시드를 앞에서부터 쓴다.</summary>
        public static IEnumerable<BalanceShard> PlanArm(BalanceArm arm, int seedCount, int seedsPerShard)
        {
            if (arm.IsOfficialSample) return PlanOfficial(seedsPerShard);
            long start = arm.SeedSetKind == OfficialSeedSetKind.Holdout ? OfficialSeedPlan.OfficialReferenceHoldoutSeedStart : 1;
            return Plan(arm, start, seedCount, seedsPerShard, BalanceArms.DeckIds.Contains(arm.Id) ? new[] { BalanceArms.DeckClass(arm.Id) } : null);
        }

        public static BalanceShardStatus RunShard(BalanceShard shard, string directory, string commit, OfficialProductCatalog catalog = null)
        {
            if (shard.Arm.IsOfficialSample && (shard.SeedStart < OfficialSeedPlan.OfficialReferenceHoldoutSeedStart
                || shard.SeedStart + shard.SeedCount - 1 > OfficialSeedPlan.OfficialReferenceHoldoutSeedEnd))
                throw new ArgumentOutOfRangeException(nameof(shard), "공식 표본은 확인용 시드 범위에서만 잰다.");

            catalog ??= DesignDataFiles.LoadOfficial();
            string path = BalanceShardFile.PathOf(directory, shard);
            var header = new BalanceShardHeader
            {
                Shard = shard.Key, Arm = shard.Arm.Id, Commit = commit ?? string.Empty, AssemblySha256 = AssemblySha256.Value, ContentFingerprint = catalog.ContentFingerprint,
                Policies = string.Join(",", shard.PolicyIds.Select(p => p + "@" + OfficialStrategyPolicies.Create(p, catalog).PolicyVersion)), Runs = shard.RunCount
            };
            if (File.Exists(path))
            {
                var old = BalanceShardFile.Read(path).Header;
                if (old.Commit != header.Commit || old.AssemblySha256 != header.AssemblySha256 || old.ContentFingerprint != header.ContentFingerprint || old.Policies != header.Policies)
                    throw new InvalidDataException($"다른 기준으로 잰 묶음이 있다: {path} commit={old.Commit} assembly={old.AssemblySha256}");
                return BalanceShardStatus.AlreadyComplete;
            }

            var simulator = new OfficialCoreSimulator(catalog);
            var seeds = Enumerable.Range(0, shard.SeedCount).Select(i => shard.SeedStart + i).ToArray();
            var plan = OfficialSeedPlan.CreateGrid(shard.Key, shard.ClassIds, shard.PolicyIds, seeds, OfficialSimScope.FullRun, RunMapLayout.FloorCount,
                shard.Arm.SeedSetKind, isOfficialSeedSet: shard.Arm.IsOfficialSample, note: "IMP-064 " + shard.Arm.Id);
            if (!plan.IsValid) throw new InvalidOperationException("시드 계획이 올바르지 않다: " + shard.Key);

            var extras = new Dictionary<OfficialValidatedRunInput, (GoldLedger Gold, IReadOnlyList<OfficialBattleProgressRecord> Progress, double Ms)>();
            var inputs = new List<OfficialValidatedRunInput>();
            foreach (var entry in plan.Entries)
            {
                var policy = OfficialStrategyPolicies.Create(entry.PolicyId, catalog);
                if (shard.Arm.Wrap != null) policy = shard.Arm.Wrap(policy, entry.ClassId);
                var ledger = new GoldLedger(policy);
                var request = new OfficialSimRequest { ClassId = entry.ClassId, Seed = entry.Seed, Scope = OfficialSimScope.FullRun, MaxFloor = RunMapLayout.FloorCount, RecordCommandTrace = true };
                simulator.RunStartSetup = shard.Arm.RunStart == null ? (Action<OfficialRunCheckpointSession>)null : s => shard.Arm.RunStart(s, entry.ClassId, entry.Seed);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var result = simulator.RunWithProgress(request, ledger, out var telemetry, out var progress);
                watch.Stop();
                ledger.Close(result);
                // 검증은 공식 정책과 대조한다. 골드 기록기는 선택을 그대로 넘기기만 한다.
                var input = new OfficialValidatedRunInput(result, request, policy, catalog, entry.SeedSetKind, entry.IsOfficialSeedSet,
                    OfficialRunSourceKind.NaturalBotSimulation, entry.ComparisonGroup, runTag: entry.CanonicalKey, telemetry: telemetry);
                inputs.Add(input);
                extras[input] = (ledger, progress, watch.Elapsed.TotalMilliseconds);
            }

            var rows = new List<string>();
            var report = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = shard.Key, ProductCommit = header.Commit, Catalog = catalog, SeedPlan = plan, Inputs = inputs,
                ReproductionRecipe = "--imp064-measure run --arm " + shard.Arm.Id,
                RunProcessed = run => rows.Add(JsonSerializer.Serialize(Row(shard.Arm, run, extras[run.Input])))
            });
            header.RowsSha256 = BalanceShardFile.HashOf(rows);
            BalanceShardFile.WriteLines(BalanceShardFile.ReportPathOf(path), new[] { OfficialStatisticsEngine.ToCanonicalJson(report) });
            BalanceShardFile.WriteLines(path, new[] { JsonSerializer.Serialize(header) }.Concat(rows));
            return BalanceShardStatus.Measured;
        }

        public static IEnumerable<BalanceShardFile> ReadAll(string directory, BalanceArm arm) =>
            Directory.EnumerateFiles(directory, arm.Id + "-*.jsonl.gz").OrderBy(p => p, StringComparer.Ordinal).Select(BalanceShardFile.Read);

        public static BalanceCheck Check(string directory, BalanceArm arm)
        {
            var facts = new List<OfficialSampleFact>();
            var commits = new SortedSet<string>(StringComparer.Ordinal);
            var assemblies = new SortedSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var duplicates = new SortedSet<string>(StringComparer.Ordinal);
            var cells = new SortedDictionary<string, (int Wins, int Trials)>(StringComparer.Ordinal);
            int shards = 0;
            foreach (var file in ReadAll(directory, arm))
            {
                shards++;
                commits.Add(file.Header.Commit);
                assemblies.Add(file.Header.AssemblySha256);
                foreach (var row in file.Rows)
                {
                    if (!seen.Add(row.RunId + "/" + row.PolicyId)) duplicates.Add(row.RunId + "/" + row.PolicyId);
                    facts.Add(row.ToSampleFact());
                    if (!row.Accepted || row.Scoped || row.Tcr1Invalid) continue;
                    foreach (string key in new[] { row.ClassId + "|" + row.PolicyId, row.ClassId, "ALL" })
                    {
                        cells.TryGetValue(key, out var c);
                        cells[key] = (c.Wins + (row.Outcome == nameof(OfficialSimOutcome.Victory) ? 1 : 0), c.Trials + 1);
                    }
                }
            }
            return new BalanceCheck
            {
                Shards = shards, Rows = facts.Count, Commits = commits.ToArray(), Assemblies = assemblies.ToArray(), DuplicateRunKeys = duplicates.ToArray(),
                Sample = OfficialSampleEligibility.Evaluate(facts, DesignDataFiles.LoadOfficial().ContentFingerprint),
                WinRates = cells.ToDictionary(p => p.Key, p => OfficialStatisticsEngine.ComputeWilson95(p.Value.Wins, p.Value.Trials), StringComparer.Ordinal)
            };
        }

        private static readonly Lazy<string> AssemblySha256 = new Lazy<string>(() =>
        {
            using (var sha = SHA256.Create())
            using (var file = File.OpenRead(typeof(BalanceMeasurement).Assembly.Location))
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", string.Empty).ToLowerInvariant();
        });

        internal static string AssemblyHash => AssemblySha256.Value;

        private static BalanceRunRow Row(BalanceArm arm, OfficialStatisticsEngine.ProcessedRunRecord run,
            (GoldLedger Gold, IReadOnlyList<OfficialBattleProgressRecord> Progress, double Ms) extra)
        {
            var r = run.Input.Result;
            var t = run.Input.Telemetry;
            var fact = OfficialSampleFact.From(run.Input, run.Validation, run.IsTcr1Invalidated);
            long[] Categories(IReadOnlyDictionary<Tcr1Category, long> map) =>
                map == null ? null : Enum.GetValues(typeof(Tcr1Category)).Cast<Tcr1Category>().Select(c => map.TryGetValue(c, out long v) ? v : 0L).ToArray();

            var battles = new List<BalanceBattleRow>();
            for (int i = 0; i < r.Battles.Count; i++)
            {
                var b = r.Battles[i];
                var tb = t != null && i < t.Battles.Count ? t.Battles[i] : null;
                var ev = run.Tcr1 != null && i < run.Tcr1.Battles.Count ? run.Tcr1.Battles[i] : null;
                var p = i < extra.Progress.Count ? extra.Progress[i] : null;
                battles.Add(new BalanceBattleRow
                {
                    Floor = b.Floor, Node = b.Node, Encounter = b.EncounterId, Kind = b.Kind.ToString(), Outcome = b.SimOutcome.ToString(), Rounds = b.Turns,
                    HpStart = b.HpStart, HpEnd = b.HpEnd, Commands = b.CommandsExecuted, TrapsInstalled = b.TrapsInstalled, TrapsFired = b.TrapsFired,
                    ExactRepeats = p?.ExactRepeatCount ?? 0, BoardRepeats = p?.BoardOnlyRepeatCount ?? 0,
                    ObservationFailure = p == null ? "NOT_OBSERVED" : p.ObservationFailure.Length > 0 ? p.ObservationFailure : null,
                    Damage = Categories(ev?.DamageByCategory), Protection = Categories(ev?.ProtectionByCategory), Segment = ev?.SegmentKind.ToString(),
                    Sacrifices = tb?.Gimmicks.Sacrifices ?? 0, Fusions = tb?.Gimmicks.Fusions ?? 0, Evolutions = tb?.Gimmicks.Evolutions ?? 0, Revives = tb?.Gimmicks.Revives ?? 0,
                    PeakAllies = tb?.PeakAllySlotsOccupied ?? 0
                });
            }
            return new BalanceRunRow
            {
                Arm = arm.Id, ClassId = fact.ClassId, PolicyId = fact.PolicyId, PolicyVersion = fact.PolicyVersion, Seed = fact.Seed, PolicySeed = r.PolicySeed,
                RunId = OfficialCoreSimulator.FullRunId(r.ClassId, r.Seed), SeedSetKind = fact.SeedSetKind.ToString(), SourceKind = fact.SourceKind.ToString(),
                SettingsKey = fact.SettingsKey, ContentFingerprint = fact.ContentFingerprint, Accepted = fact.IsAcceptedFullRun, Scoped = fact.IsScopedRun, Tcr1Invalid = fact.IsTcr1Invalid,
                RejectionReasons = run.Validation.RejectionReasons.ToArray(), UsageLimitViolations = fact.UsageLimitViolations.ToArray(),
                Outcome = r.Outcome.ToString(), EndReason = r.EndReason, ErrorCode = r.ErrorCode, ErrorDetail = r.ErrorDetail, Cap = (r.Termination?.CapKind ?? OfficialSafetyCapKind.None).ToString(),
                IllegalCommands = r.IllegalCommandAttempts, FloorReached = r.FloorReached, NodesCompleted = r.NodesCompleted, ClearedFloors = r.ClearedFloors.ToArray(), FinalNode = r.FinalNodeId,
                FinalHp = r.FinalHp, FinalMaxHp = r.FinalMaxHp, StartGold = extra.Gold.StartGold, FinalGold = r.FinalGold, Commands = r.CommandsExecuted,
                StartRelics = t?.StartingRelicIds?.ToArray(), FinalDeck = r.FinalDeckCardIds.ToArray(), FinalRelics = r.FinalRelicIds.ToArray(),
                CommandTraceHash = OfficialStateComparer.ComputeSha256(string.Join("\n", r.CommandTrace)),
                EventLedgerHash = OfficialStateComparer.ComputeSha256(string.Join("\n", r.Battles.Select(b => b.EventLog?.SourceContentHash ?? "missing"))),
                FinalStateHash = r.FinalStateHash, Strategy = run.Tcr1?.StrategyClass.ToString(),
                Acquired = t?.CardAcquisitions.Select(a => a.Route + "|" + a.CardId).ToArray(), Removed = t?.CardRemovals.Select(a => a.Route + "|" + a.CardId).ToArray(),
                Events = t?.Events.Select(e => e.EventId + "|" + (e.SelectedOption?.ToString(CultureInfo.InvariantCulture) ?? "-") + "|" + (e.CausedDeath ? "1" : "0")).ToArray(),
                Played = r.Battles.Where(b => b.EventLog != null).SelectMany(b => b.EventLog.Events).Where(e => e.Kind == BattleEventKind.CardUsed && !string.IsNullOrEmpty(e.DetailCode))
                    .GroupBy(e => e.DetailCode.Split(':')[0], StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal),
                RunCommands = extra.Gold.Commands, GoldMoves = extra.Gold.Moves, AutoAttackBypasses = extra.Progress.Sum(p => p.Conduct.AutoAttackBypasses), ElapsedMs = Math.Round(extra.Ms, 1),
                Battles = battles
            };
        }

        /// <summary>정책의 선택을 그대로 넘기면서, 런 명령 사이에 골드가 얼마나 바뀌었는지만 적는다.</summary>
        private sealed class GoldLedger : IOfficialSimulationPolicy
        {
            private readonly IOfficialSimulationPolicy _inner;
            private OfficialSimState _last;
            private OfficialSimCommand _chosen;
            public int StartGold { get; private set; }
            public List<BalanceGoldMove> Moves { get; } = new List<BalanceGoldMove>();
            public Dictionary<string, int> Commands { get; } = new Dictionary<string, int>(StringComparer.Ordinal);

            public GoldLedger(IOfficialSimulationPolicy inner) { _inner = inner; }
            public string PolicyId => _inner.PolicyId;
            public string PolicyVersion => _inner.PolicyVersion;
            public void BeginRun(OfficialSimRunContext context) => _inner.BeginRun(context);
            public void BeginBattle(OfficialSimBattleContext context) => _inner.BeginBattle(context);

            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands)
            {
                var chosen = _inner.SelectCommand(state, legalCommands);
                if (state.Battle != null) return chosen;
                if (_last == null) StartGold = state.Gold;
                else Move(state.Gold);
                _last = state;
                _chosen = chosen;
                if (chosen != null)
                {
                    string key = state.Floor.ToString(CultureInfo.InvariantCulture) + ":" + chosen.Kind;
                    Commands[key] = Commands.TryGetValue(key, out int n) ? n + 1 : 1;
                }
                return chosen;
            }

            public void Close(OfficialSimResult result) { if (_last != null) Move(result.FinalGold); }

            private void Move(int now)
            {
                if (now == _last.Gold) return;
                Moves.Add(new BalanceGoldMove { Floor = _last.Floor, NodeKind = _last.CurrentNodeKind.ToString(), Cause = _chosen?.Kind.ToString() ?? "None", Amount = now - _last.Gold, Before = _last.Gold });
            }
        }
    }
}
