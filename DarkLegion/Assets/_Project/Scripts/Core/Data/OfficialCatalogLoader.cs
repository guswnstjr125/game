using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;

namespace DarkLegion.Core
{
    /// <summary>`effectId`가 가리키는 대상 종류 (`RD-18` §6). 반복 효과는 EffectDef, 특수 규칙은 HandlerId다.</summary>
    public enum EffectLinkKind
    {
        EffectDef = 0,
        Handler = 1
    }

    /// <summary>한 정의 행의 `effectId` 연결. 실행은 하지 않는다 (실행 Handler는 후속 IMP).</summary>
    public sealed class EffectLink
    {
        public string OwnerTable { get; }
        public string OwnerId { get; }
        public EffectLinkKind Kind { get; }
        /// <summary>EffectDef ID 또는 HandlerId.</summary>
        public string TargetId { get; }
        /// <summary>EffectDef의 `kind` (Damage 등). Handler 연결이면 null.</summary>
        public string EffectKind { get; }
        /// <summary>PM-03 (RD-18 §6.13): 연결이 선언된 필드 위치 (예: effectId, steps[0].effectId, phaseHandlerId).</summary>
        public string SourceField { get; }

        internal EffectLink(string ownerTable, string ownerId, EffectLinkKind kind, string targetId, string effectKind, string sourceField = "effectId")
        {
            OwnerTable = ownerTable;
            OwnerId = ownerId;
            Kind = kind;
            TargetId = targetId;
            EffectKind = effectKind;
            SourceField = sourceField ?? "effectId";
        }

        public override string ToString() => $"{OwnerTable}/{OwnerId} -> {Kind}:{TargetId}";
    }

    /// <summary>
    /// 카탈로그가 참조하는 HandlerId와 실행 코드가 등록한 HandlerId의 대조 결과.
    /// 미등록 Handler를 성공으로 보지 않고, 승인 목록 밖 Handler 등록도 거부한다.
    /// </summary>
    public sealed class HandlerBindingResult
    {
        /// <summary>카탈로그가 참조하지만 등록되지 않은 HandlerId (서수 정렬).</summary>
        public IReadOnlyList<string> Unregistered { get; }
        /// <summary>등록되었지만 RD-18 §6 승인 HandlerId가 아닌 ID (서수 정렬).</summary>
        public IReadOnlyList<string> Unapproved { get; }
        public bool IsComplete => Unregistered.Count == 0 && Unapproved.Count == 0;

        internal HandlerBindingResult(IReadOnlyList<string> unregistered, IReadOnlyList<string> unapproved)
        {
            Unregistered = unregistered;
            Unapproved = unapproved;
        }

        /// <summary>연결이 완전하지 않으면 예외. 레거시 효과 경로로 대체하지 않는다.</summary>
        public void EnsureComplete()
        {
            if (IsComplete) return;
            throw new InvalidOperationException(
                $"HandlerId 연결 불완전: 미등록 [{string.Join(", ", Unregistered)}], 승인 밖 등록 [{string.Join(", ", Unapproved)}]");
        }
    }

    /// <summary>
    /// 검증을 통과한 RD-18 공식 런타임 카탈로그 (`RD-18` §2·§5·§6). <see cref="OfficialCatalogLoader"/>만 만든다.
    /// </summary>
    public sealed class OfficialCatalog
    {
        private readonly Dictionary<(string table, string id), EffectLink> _linkIndex;
        private readonly Dictionary<(string table, string id), IReadOnlyList<EffectLink>> _linksByOwner;

        /// <summary>IMP-036 검증기를 통과한 16종 테이블.</summary>
        public ValidatedSchemaCatalog Schema { get; }

        /// <summary>`effectId`·`effectIds`·`curseEffectId`(HandlerId 전용)를 가진 모든 행의 연결. <see cref="SchemaTableNames.All"/> 순서, 테이블 안에서는 행 순서.</summary>
        public IReadOnlyList<EffectLink> EffectLinks { get; }

        /// <summary>카탈로그가 참조하는 HandlerId (중복 제거, 서수 정렬).</summary>
        public IReadOnlyList<string> HandlerIds { get; }

        private OfficialCatalog(ValidatedSchemaCatalog schema, List<EffectLink> links)
        {
            Schema = schema;
            EffectLinks = new ReadOnlyCollection<EffectLink>(links);
            // effectIds로 동일 Owner에 여러 연결이 있을 수 있다. TryGetEffectLink는 첫 연결(순서 유지)을 반환한다.
            var grouped = links.GroupBy(l => (l.OwnerTable, l.OwnerId)).ToList();
            _linkIndex = grouped.ToDictionary(g => g.Key, g => g.First());
            _linksByOwner = grouped.ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<EffectLink>)new ReadOnlyCollection<EffectLink>(g.ToList()));
            HandlerIds = new ReadOnlyCollection<string>(links.Where(l => l.Kind == EffectLinkKind.Handler)
                .Select(l => l.TargetId).Distinct().OrderBy(h => h, StringComparer.Ordinal).ToArray());
        }

        public bool TryGetEffectLink(string ownerTable, string ownerId, out EffectLink link)
        {
            link = null;
            return ownerTable != null && ownerId != null && _linkIndex.TryGetValue((ownerTable, ownerId), out link);
        }

        /// <summary>소유자 행에 선언된 모든 효과 연결을 배열 순서대로 반환한다 (IMP-044: effectIds 2번 이후 누락 방지).</summary>
        public IReadOnlyList<EffectLink> GetEffectLinks(string ownerTable, string ownerId)
        {
            if (ownerTable != null && ownerId != null && _linksByOwner.TryGetValue((ownerTable, ownerId), out var list))
                return list;
            return Array.Empty<EffectLink>();
        }

        /// <summary>실행 코드가 등록한 HandlerId와 대조한다. 등록은 후속 효과 실행 IMP가 한다.</summary>
        public HandlerBindingResult BindHandlers(IEnumerable<string> registeredHandlerIds)
        {
            if (registeredHandlerIds == null) throw new ArgumentNullException(nameof(registeredHandlerIds));
            var registered = new HashSet<string>(registeredHandlerIds, StringComparer.Ordinal);
            var unregistered = HandlerIds.Where(h => !registered.Contains(h)).ToArray();
            var unapproved = registered.Where(h => !DataSchemaValidator.IsApprovedHandlerId(h)).OrderBy(h => h, StringComparer.Ordinal).ToArray();
            return new HandlerBindingResult(new ReadOnlyCollection<string>(unregistered), new ReadOnlyCollection<string>(unapproved));
        }

        /// <summary>검증된 스키마에서 연결을 만든다. 풀리지 않는 연결이 있으면 카탈로그를 만들지 않는다.</summary>
        internal static OfficialCatalog Create(ValidatedSchemaCatalog schema, List<DataValidationError> errors)
        {
            var effectKinds = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var row in schema.RowsOf(SchemaTableNames.EffectDef)) effectKinds[row.Str("id")] = row.Str("kind");

            var links = new List<EffectLink>();
            foreach (string table in SchemaTableNames.All)
            {
                foreach (var row in schema.RowsOf(table))
                {
                    string owner = row.Str("id");
                    if (row.ContainsColumn("effectId"))
                    {
                        string target = row.TryGetRaw("effectId", out var raw) ? raw as string : null;
                        AppendEffectLink(table, owner, "effectId", target, effectKinds, links, errors);
                    }
                    else if (row.ContainsColumn("effectIds")
                             && row.TryGetRaw("effectIds", out var idsRaw)
                             && idsRaw is IReadOnlyList<object> idList)
                    {
                        for (int i = 0; i < idList.Count; i++)
                        {
                            string target = idList[i] as string;
                            AppendEffectLink(table, owner, $"effectIds[{i}]", target, effectKinds, links, errors);
                        }
                    }
                    // RD-18 §6.12 (IMP-041A D-1): 정예 L3 전투 생성 저주는 승인 HandlerId로만 연결한다 (EffectDef 연결 금지).
                    if (row.ContainsColumn("curseEffectId"))
                    {
                        string handler = row.TryGetRaw("curseEffectId", out var curseRaw) ? curseRaw as string : null;
                        if (DataSchemaValidator.IsApprovedHandlerId(handler))
                            links.Add(new EffectLink(table, owner, EffectLinkKind.Handler, handler, null, "curseEffectId"));
                        else
                            errors.Add(new DataValidationError(table, owner, "curseEffectId", SchemaErrorKind.MissingReference, handler ?? "",
                                "curseEffectId가 승인 HandlerId로 연결되지 않습니다 (RD-18 §6.12)."));
                    }
                    // RD-18 §6.13 (IMP-041B PM-03): BossPatternDef 중첩 steps[*].effectId/handlerId 및 phase2EffectId/phaseHandlerId 연결 보존
                    if (table == SchemaTableNames.BossPatternDef)
                    {
                        foreach (var (field, target, expectedKind) in BossPatternDataSchema.EnumerateBossPatternLinks(row))
                        {
                            if (expectedKind == EffectLinkKind.Handler)
                            {
                                if (DataSchemaValidator.IsApprovedHandlerId(target))
                                    links.Add(new EffectLink(table, owner, EffectLinkKind.Handler, target, null, field));
                                else
                                    errors.Add(new DataValidationError(table, owner, field, SchemaErrorKind.MissingReference, target,
                                        $"{field}가 승인 HandlerId로 연결되지 않습니다 (RD-18 §6.13)."));
                            }
                            else
                            {
                                if (effectKinds.TryGetValue(target, out string effKind))
                                    links.Add(new EffectLink(table, owner, EffectLinkKind.EffectDef, target, effKind, field));
                                else
                                    errors.Add(new DataValidationError(table, owner, field, SchemaErrorKind.MissingReference, target,
                                        $"{field}가 EffectDef로 연결되지 않습니다 (RD-18 §6.13)."));
                            }
                        }
                    }
                }
            }
            return errors.Count == 0 ? new OfficialCatalog(schema, links) : null;
        }

        private static void AppendEffectLink(
            string table,
            string owner,
            string field,
            string target,
            Dictionary<string, string> effectKinds,
            List<EffectLink> links,
            List<DataValidationError> errors)
        {
            if (DataSchemaValidator.IsApprovedHandlerId(target))
            {
                links.Add(new EffectLink(table, owner, EffectLinkKind.Handler, target, null, field));
            }
            else if (target != null && effectKinds.TryGetValue(target, out string kind))
            {
                links.Add(new EffectLink(table, owner, EffectLinkKind.EffectDef, target, kind, field));
            }
            else
            {
                errors.Add(new DataValidationError(table, owner, field, SchemaErrorKind.MissingReference, target ?? "",
                    $"{field}가 EffectDef나 승인 HandlerId로 연결되지 않습니다 (RD-18 §6 / FIX-08B-03)."));
            }
        }
    }

    /// <summary>공식 카탈로그 로딩 결과. 오류가 1건이라도 있으면 <see cref="Catalog"/>는 null이다 (`RD-18` §11).</summary>
    public sealed class OfficialCatalogLoadResult
    {
        public IReadOnlyList<DataValidationError> Errors { get; }
        public IReadOnlyList<DataValidationError> Warnings { get; }
        public OfficialCatalog Catalog { get; }
        public bool IsValid => Errors.Count == 0 && Catalog != null;

        /// <summary>유효한 카탈로그를 돌려준다. 오류 카탈로그로 새 런을 시작하지 않도록 실패면 예외를 던진다 (`RD-18` §11).</summary>
        public OfficialCatalog RequireCatalog()
        {
            if (IsValid) return Catalog;
            throw new InvalidOperationException(
                $"공식 카탈로그 검증 오류 {Errors.Count}건으로 카탈로그를 사용할 수 없습니다:\n" + string.Join("\n", Errors.Take(20)));
        }

        private OfficialCatalogLoadResult(
            IReadOnlyList<DataValidationError> errors,
            IReadOnlyList<DataValidationError> warnings,
            OfficialCatalog catalog)
        {
            Errors = errors;
            Warnings = warnings ?? new ReadOnlyCollection<DataValidationError>(Array.Empty<DataValidationError>());
            Catalog = catalog;
        }

        internal static OfficialCatalogLoadResult Succeeded(
            OfficialCatalog catalog,
            IReadOnlyList<DataValidationError> warnings = null)
        {
            var warn = warnings == null || warnings.Count == 0
                ? (IReadOnlyList<DataValidationError>)new ReadOnlyCollection<DataValidationError>(Array.Empty<DataValidationError>())
                : new ReadOnlyCollection<DataValidationError>(new List<DataValidationError>(warnings));
            return new OfficialCatalogLoadResult(
                new ReadOnlyCollection<DataValidationError>(Array.Empty<DataValidationError>()),
                warn,
                catalog);
        }

        internal static OfficialCatalogLoadResult Failed(
            IEnumerable<DataValidationError> errors,
            IReadOnlyList<DataValidationError> warnings = null)
        {
            var copy = errors.ToList();
            if (copy.Count == 0) throw new ArgumentException("failed load result must contain at least one error", nameof(errors));
            var warn = warnings == null || warnings.Count == 0
                ? (IReadOnlyList<DataValidationError>)new ReadOnlyCollection<DataValidationError>(Array.Empty<DataValidationError>())
                : new ReadOnlyCollection<DataValidationError>(new List<DataValidationError>(warnings));
            return new OfficialCatalogLoadResult(new ReadOnlyCollection<DataValidationError>(copy), warn, null);
        }
    }

    /// <summary>
    /// RD-18 공식 카탈로그 JSON 정본 로더 (IMP-037B, TB-11·TB-12).
    /// 입력은 IMP-037A 출력 계약이다: 논리 테이블마다 `&lt;Table&gt;.json` 하나, 내용은 `{"source", "rows"}`.
    /// 파싱·스키마·참조 검증은 IMP-036 <see cref="GameDataLoader.LoadValidatedSchema(IEnumerable{KeyValuePair{string,string}})"/>를 그대로 쓴다.
    /// 오류가 있으면 카탈로그를 내지 않고 레거시 카탈로그로 대체하지 않는다.
    /// </summary>
    public static class OfficialCatalogLoader
    {
        public const string FileExtension = ".json";

        /// <summary>공식 파일 이름 16개 (`&lt;Table&gt;.json`), <see cref="SchemaTableNames.All"/> 순서.</summary>
        public static readonly IReadOnlyList<string> FileNames =
            new ReadOnlyCollection<string>(SchemaTableNames.All.Select(t => t + FileExtension).ToArray());

        /// <summary>
        /// IMP-037A 출력 디렉터리를 읽는다. 파일 읽기 실패·재분석 지점·열거 실패도 검증 오류로 돌려준다.
        /// 심볼릭 링크·정션 등 재분석 지점은 따라가지 않으며, 링크 대상은 읽거나 바꾸지 않는다.
        /// </summary>
        public static OfficialCatalogLoadResult LoadDirectory(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                return OfficialCatalogLoadResult.Failed(new[]
                {
                    new DataValidationError("", "", "directory", SchemaErrorKind.MissingTable, directory ?? "null", "카탈로그 디렉터리가 없습니다.")
                });
            }

            try
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                {
                    return OfficialCatalogLoadResult.Failed(new[]
                    {
                        new DataValidationError("", "", "directory", SchemaErrorKind.InvalidType, directory,
                            "카탈로그 디렉터리가 심볼릭 링크·정션 등 재분석 지점입니다.")
                    });
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return OfficialCatalogLoadResult.Failed(new[]
                {
                    new DataValidationError("", "", "directory", SchemaErrorKind.InvalidType, directory,
                        $"카탈로그 디렉터리를 검사할 수 없습니다: {ex.Message}")
                });
            }

            string[] paths;
            try
            {
                paths = Directory.GetFileSystemEntries(directory);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return OfficialCatalogLoadResult.Failed(new[]
                {
                    new DataValidationError("", "", "directory", SchemaErrorKind.InvalidType, directory,
                        $"카탈로그 디렉터리를 열거할 수 없습니다: {ex.Message}")
                });
            }

            var entries = new List<CatalogEntry>();
            foreach (string path in paths.OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal))
            {
                string name = Path.GetFileName(path);
                FileAttributes attrs;
                try
                {
                    attrs = File.GetAttributes(path);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    entries.Add(CatalogEntry.Unreadable(name, $"카탈로그 항목을 검사할 수 없습니다: {ex.Message}"));
                    continue;
                }

                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    entries.Add(CatalogEntry.Unreadable(name, "카탈로그 항목이 심볼릭 링크·정션 등 재분석 지점입니다."));
                    continue;
                }

                if ((attrs & FileAttributes.Directory) != 0 || !File.Exists(path))
                {
                    entries.Add(CatalogEntry.Unreadable(name, "카탈로그 항목이 일반 파일이 아닙니다."));
                    continue;
                }

                try
                {
                    entries.Add(CatalogEntry.Read(name, File.ReadAllText(path, new UTF8Encoding(false, true))));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is DecoderFallbackException)
                {
                    entries.Add(CatalogEntry.Unreadable(name, $"카탈로그 파일을 읽을 수 없습니다: {ex.Message}"));
                }
            }
            return LoadEntries(entries);
        }

        /// <summary>파일 이름 → JSON 문자열. 공식 파일 16개만 허용하며 입력 순서와 무관하게 같은 결과를 낸다.</summary>
        public static OfficialCatalogLoadResult Load(IEnumerable<KeyValuePair<string, string>> files)
        {
            if (files == null)
            {
                return OfficialCatalogLoadResult.Failed(new[]
                {
                    new DataValidationError("", "", "files", SchemaErrorKind.MissingTable, "null", "카탈로그 파일 입력이 null입니다.")
                });
            }
            return LoadEntries(files.Select(kv => kv.Value == null
                ? CatalogEntry.Unreadable(kv.Key, "카탈로그 파일 내용이 없습니다 (null).")
                : CatalogEntry.Read(kv.Key, kv.Value)));
        }

        /// <summary>
        /// 파일 단위 검사를 한 번에 모아 보고한다: 공식 이름 밖 항목(UnsupportedContent), 중복(DuplicateId),
        /// 읽지 못한 공식 파일(InvalidType, field "file"), 없는 공식 파일(MissingTable). 그다음에만 IMP-036 검증과 효과 연결을 한다.
        /// </summary>
        private static OfficialCatalogLoadResult LoadEntries(IEnumerable<CatalogEntry> entries)
        {
            var sheets = new List<KeyValuePair<string, string>>();
            var errors = new List<DataValidationError>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries.OrderBy(e => e.Name, StringComparer.Ordinal))
            {
                if (!FileNames.Contains(entry.Name))
                {
                    errors.Add(new DataValidationError("", "", "file", SchemaErrorKind.UnsupportedContent, entry.Name, "공식 카탈로그 파일이 아닙니다 (RD-18 §11 승인 범위 밖)."));
                    continue;
                }
                if (!seen.Add(entry.Name))
                {
                    errors.Add(new DataValidationError(TableOf(entry.Name), "", "file", SchemaErrorKind.DuplicateId, entry.Name, "같은 카탈로그 파일이 두 번 들어왔습니다."));
                    continue;
                }
                if (entry.Problem != null)
                {
                    errors.Add(new DataValidationError(TableOf(entry.Name), "", "file", SchemaErrorKind.InvalidType, entry.Name, entry.Problem));
                    continue;
                }
                sheets.Add(new KeyValuePair<string, string>(TableOf(entry.Name), entry.Content));
            }
            foreach (string name in FileNames.Where(n => !seen.Contains(n)))
            {
                errors.Add(new DataValidationError(TableOf(name), "", "file", SchemaErrorKind.MissingTable, name, "필수 카탈로그 파일이 없습니다."));
            }
            if (errors.Count > 0) return OfficialCatalogLoadResult.Failed(errors);

            var schema = GameDataLoader.LoadValidatedSchema(sheets);
            if (!schema.IsValid) return OfficialCatalogLoadResult.Failed(schema.Errors, schema.Warnings);
            var linkErrors = new List<DataValidationError>();
            var catalog = OfficialCatalog.Create(schema.Catalog, linkErrors);
            return catalog == null
                ? OfficialCatalogLoadResult.Failed(linkErrors, schema.Warnings)
                : OfficialCatalogLoadResult.Succeeded(catalog, schema.Warnings);
        }

        /// <summary>카탈로그 입력 항목 하나: 읽은 내용 또는 읽지 못한 이유.</summary>
        private sealed class CatalogEntry
        {
            public string Name { get; }
            public string Content { get; }
            public string Problem { get; }

            private CatalogEntry(string name, string content, string problem)
            {
                Name = name ?? "";
                Content = content;
                Problem = problem;
            }

            public static CatalogEntry Read(string name, string content) => new CatalogEntry(name, content, null);
            public static CatalogEntry Unreadable(string name, string problem) => new CatalogEntry(name, null, problem);
        }

        private static string TableOf(string fileName) =>
            fileName != null && fileName.EndsWith(FileExtension, StringComparison.Ordinal)
                ? fileName.Substring(0, fileName.Length - FileExtension.Length)
                : fileName ?? "";
    }
}
