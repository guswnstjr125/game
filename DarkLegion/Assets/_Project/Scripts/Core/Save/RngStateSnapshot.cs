using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DarkLegion.Core
{
    /// <summary>RNG 상태 직렬화 데이터가 손상됐거나 계약에 맞지 않을 때 던진다 (`RD-19` §9 SAVE-P3, §10). 복원 거부이며 패배가 아니다.</summary>
    public sealed class RngStateFormatException : FormatException
    {
        public RngStateFormatException(string message) : base(message) { }
        public RngStateFormatException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>스냅숏 안의 스트림 하나: 용도별 키와 xoshiro128** 전체 상태.</summary>
    public readonly struct RngStreamSnapshot : IEquatable<RngStreamSnapshot>
    {
        public RngStreamKey Key { get; }
        public RngStreamState State { get; }

        public RngStreamSnapshot(RngStreamKey key, RngStreamState state)
        {
            Key = key;
            State = state;
        }

        public bool Equals(RngStreamSnapshot other) => Key.Equals(other.Key) && State.Equals(other.State);
        public override bool Equals(object obj) => obj is RngStreamSnapshot other && Equals(other);
        public override int GetHashCode() => unchecked(Key.GetHashCode() * 397 ^ State.GetHashCode());
    }

    /// <summary>
    /// 런의 용도별 난수 재현 상태 (IMP-078, `RD-19` §4 "난수 반드시 저장"·§6 SAVE-P1).
    /// RunSeed와, 생성된 스트림마다 키·파생 Seed·S0~S3·ConsumedCount를 결정적 키 순서(`RD01-D05`)로 담는다.
    /// 진행도 정수만으로 복원하지 않는다. 생성은 <see cref="TryCreate"/>·<see cref="TryFromJson"/>만 하며, 둘 다 검증을 통과한
    /// 완전한 객체만 내놓는다(부분 복원 객체 없음). 생성·직렬화·역직렬화는 난수를 소비하지 않는다.
    /// 전투 중간 상태, 런·프로필 저장 스키마, 파일 저장은 이 형식의 범위가 아니다 (IMP-045A 인수).
    /// </summary>
    public sealed class RngStateSnapshot
    {
        /// <summary>RNG 직렬화 형식 버전. 다른 버전은 변환하지 않고 거부한다 (`RD-19` §10).</summary>
        public const int CurrentVersion = 1;

        private static readonly string[] RootFields = { "RngStateVersion", "RunSeed", "Streams" };
        private static readonly string[] StreamFields = { "Kind", "Floor", "StageIndex", "Salt", "Seed", "S0", "S1", "S2", "S3", "ConsumedCount" };

        public int Version => CurrentVersion;
        public long RunSeed { get; }
        /// <summary>키 오름차순(Kind → Floor → StageIndex → Salt), 중복 없음.</summary>
        public IReadOnlyList<RngStreamSnapshot> Streams { get; }

        private RngStateSnapshot(long runSeed, List<RngStreamSnapshot> streams)
        {
            RunSeed = runSeed;
            Streams = streams.AsReadOnly();
        }

        /// <summary>
        /// 메모리의 키·상태 목록으로 스냅숏을 만든다. 순서는 정렬해 고정한다.
        /// 중복 키, 무효 상태(S0~S3 전체 0·음수 소비), 파생 Seed 불일치, 소비 0인데 초기 상태가 아닌 경우는 거부한다.
        /// </summary>
        public static bool TryCreate(long runSeed, IEnumerable<KeyValuePair<RngStreamKey, RngStreamState>> streams,
            out RngStateSnapshot snapshot, out string error)
        {
            snapshot = null;
            if (streams == null)
            {
                error = "streams is null";
                return false;
            }
            var list = new List<RngStreamSnapshot>();
            foreach (var pair in streams) list.Add(new RngStreamSnapshot(pair.Key, pair.Value));
            list.Sort((a, b) => a.Key.CompareTo(b.Key));
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0 && list[i - 1].Key == list[i].Key)
                {
                    error = $"duplicate stream key {list[i].Key}";
                    return false;
                }
                if (!ValidateStream(runSeed, list[i].Key, list[i].State, out error)) return false;
            }
            snapshot = new RngStateSnapshot(runSeed, list);
            error = null;
            return true;
        }

        private static bool ValidateStream(long runSeed, RngStreamKey key, RngStreamState state, out string error)
        {
            if (!state.IsValid)
            {
                error = $"invalid RNG state for {key} (all-zero xoshiro state or negative consumed count)";
                return false;
            }
            int expectedSeed = Seeds.StreamSeed(runSeed, key);
            if (state.Seed != expectedSeed)
            {
                error = $"stream seed mismatch for {key}: expected {expectedSeed}, got {state.Seed}";
                return false;
            }
            if (state.ConsumedCount == 0 && state != new BattleRandom(expectedSeed).CaptureState())
            {
                error = $"stream {key} has consumed count 0 but is not at its initial state";
                return false;
            }
            error = null;
            return true;
        }

        /// <summary>결정적 직렬화: 같은 상태는 항상 같은 문자열이다. 필드 순서와 키 순서가 고정이고 정수는 그대로(InvariantCulture) 쓴다.</summary>
        public string ToJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\"RngStateVersion\":").Append(Version.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"RunSeed\":").Append(RunSeed.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"Streams\":[");
            for (int i = 0; i < Streams.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var key = Streams[i].Key;
                var st = Streams[i].State;
                sb.Append("{\"Kind\":\"").Append(key.Kind.ToString()).Append('"');
                sb.Append(",\"Floor\":").Append(key.Floor.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"StageIndex\":").Append(key.StageIndex.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"Salt\":").Append(key.Salt.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"Seed\":").Append(st.Seed.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"S0\":").Append(st.S0.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"S1\":").Append(st.S1.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"S2\":").Append(st.S2.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"S3\":").Append(st.S3.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"ConsumedCount\":").Append(st.ConsumedCount.ToString(CultureInfo.InvariantCulture));
                sb.Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        /// <summary>검증된 스냅숏으로 읽는다. 실패하면 <see cref="RngStateFormatException"/>.</summary>
        public static RngStateSnapshot FromJson(string json)
        {
            if (TryFromJson(json, out var snapshot, out string error)) return snapshot;
            throw new RngStateFormatException("RNG state rejected: " + error);
        }

        /// <summary>
        /// 엄격하게 읽는다 (`RD-19` §9·§10): 미지원 버전, 필드 누락·추가, 잘못된 형식·종류, 범위 밖 정수, 중복 키,
        /// 정렬 위반, 무효 상태, 파생 Seed 불일치, 손상 데이터는 모두 거부한다. 값을 채우거나 보정하지 않는다.
        /// 실패하면 <paramref name="snapshot"/>은 null이다.
        /// </summary>
        public static bool TryFromJson(string json, out RngStateSnapshot snapshot, out string error)
        {
            snapshot = null;
            if (json == null)
            {
                error = "null text";
                return false;
            }
            object rootValue;
            try
            {
                rootValue = Json.ParseExactIntegers(json);
            }
            catch (FormatException e)
            {
                error = "corrupted data: " + e.Message;
                return false;
            }
            if (!(rootValue is Dictionary<string, object> root))
            {
                error = "root is not an object";
                return false;
            }
            if (!ExactFields(root, RootFields, "root", out error)) return false;
            if (!(root["RngStateVersion"] is long version) || version != CurrentVersion)
            {
                error = $"unsupported RNG state version {Describe(root["RngStateVersion"])}";
                return false;
            }
            if (!(root["RunSeed"] is long runSeed))
            {
                error = $"RunSeed is not an integer: {Describe(root["RunSeed"])}";
                return false;
            }
            if (!(root["Streams"] is List<object> items))
            {
                error = "Streams is not an array";
                return false;
            }

            var list = new List<RngStreamSnapshot>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                if (!ReadStream(items[i], i, out var key, out var state, out error)) return false;
                if (list.Count > 0)
                {
                    int c = list[list.Count - 1].Key.CompareTo(key);
                    if (c == 0 || ContainsKey(list, key))
                    {
                        error = $"duplicate stream key {key}";
                        return false;
                    }
                    if (c > 0)
                    {
                        error = $"Streams[{i}] {key} breaks deterministic key order";
                        return false;
                    }
                }
                if (!ValidateStream(runSeed, key, state, out error))
                {
                    error = $"Streams[{i}]: {error}";
                    return false;
                }
                list.Add(new RngStreamSnapshot(key, state));
            }
            snapshot = new RngStateSnapshot(runSeed, list);
            error = null;
            return true;
        }

        private static bool ContainsKey(List<RngStreamSnapshot> list, RngStreamKey key)
        {
            foreach (var s in list)
                if (s.Key == key) return true;
            return false;
        }

        private static bool ReadStream(object item, int index, out RngStreamKey key, out RngStreamState state, out string error)
        {
            key = default;
            state = default;
            string where = $"Streams[{index}]";
            if (!(item is Dictionary<string, object> o))
            {
                error = where + " is not an object";
                return false;
            }
            if (!ExactFields(o, StreamFields, where, out error)) return false;
            if (!(o["Kind"] is string kindName) || !TryParseKind(kindName, out var kind))
            {
                error = $"{where}.Kind is not a known stream kind: {Describe(o["Kind"])}";
                return false;
            }
            if (!ReadRange(o, "Floor", 0, int.MaxValue, where, out long floor, out error)
                || !ReadRange(o, "StageIndex", 0, int.MaxValue, where, out long stage, out error)
                || !ReadRange(o, "Salt", 0, int.MaxValue, where, out long salt, out error)
                || !ReadRange(o, "Seed", int.MinValue, int.MaxValue, where, out long seed, out error)
                || !ReadRange(o, "S0", 0, uint.MaxValue, where, out long s0, out error)
                || !ReadRange(o, "S1", 0, uint.MaxValue, where, out long s1, out error)
                || !ReadRange(o, "S2", 0, uint.MaxValue, where, out long s2, out error)
                || !ReadRange(o, "S3", 0, uint.MaxValue, where, out long s3, out error)
                || !ReadRange(o, "ConsumedCount", 0, long.MaxValue, where, out long consumed, out error))
            {
                return false;
            }
            key = new RngStreamKey(kind, (int)floor, (int)stage, (int)salt);
            state = new RngStreamState((int)seed, (uint)s0, (uint)s1, (uint)s2, (uint)s3, consumed);
            return true;
        }

        private static bool TryParseKind(string name, out RngStreamKind kind)
        {
            foreach (RngStreamKind k in Enum.GetValues(typeof(RngStreamKind)))
            {
                if (string.Equals(k.ToString(), name, StringComparison.Ordinal))
                {
                    kind = k;
                    return true;
                }
            }
            kind = default;
            return false;
        }

        private static bool ReadRange(Dictionary<string, object> o, string field, long min, long max, string where, out long value, out string error)
        {
            if (!(o[field] is long v) || v < min || v > max)
            {
                value = 0;
                error = $"{where}.{field} must be an integer in [{min}, {max}]: {Describe(o[field])}";
                return false;
            }
            value = v;
            error = null;
            return true;
        }

        private static bool ExactFields(Dictionary<string, object> o, string[] fields, string where, out string error)
        {
            foreach (var f in fields)
            {
                if (!o.ContainsKey(f))
                {
                    error = $"{where} is missing required field {f}";
                    return false;
                }
            }
            if (o.Count != fields.Length)
            {
                foreach (var k in o.Keys)
                {
                    if (Array.IndexOf(fields, k) < 0)
                    {
                        error = $"{where} has unknown field {k}";
                        return false;
                    }
                }
            }
            error = null;
            return true;
        }

        private static string Describe(object v) => v == null ? "null" : v is string s ? "\"" + s + "\"" : Convert.ToString(v, CultureInfo.InvariantCulture);
    }
}
