using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// IMP-037C 공식 카탈로그 빌드/도구 게이트 모드.
    /// Development: 실제 전체 미확보만 통과(미확보 명시). 부분·오류·잘못된 입력은 실패.
    /// OfficialRequired: 누락·부분·오류·잘못된 입력 모두 실패.
    /// </summary>
    public enum OfficialCatalogGateMode
    {
        Development = 0,
        OfficialRequired = 1
    }

    /// <summary>공식 카탈로그 게이트 결과. 오류가 있으면 <see cref="Catalog"/>는 null.</summary>
    public sealed class OfficialCatalogGateResult
    {
        public bool IsSuccess { get; }
        public bool OfficialCatalogAbsent { get; }
        public string Message { get; }
        public OfficialCatalog Catalog { get; }
        public IReadOnlyList<DataValidationError> Errors { get; }
        public IReadOnlyList<DataValidationError> Warnings { get; }

        private OfficialCatalogGateResult(
            bool success,
            bool absent,
            string message,
            OfficialCatalog catalog,
            IReadOnlyList<DataValidationError> errors,
            IReadOnlyList<DataValidationError> warnings)
        {
            IsSuccess = success;
            OfficialCatalogAbsent = absent;
            Message = message ?? "";
            Catalog = catalog;
            Errors = errors ?? new ReadOnlyCollection<DataValidationError>(Array.Empty<DataValidationError>());
            Warnings = warnings ?? new ReadOnlyCollection<DataValidationError>(Array.Empty<DataValidationError>());
        }

        public static OfficialCatalogGateResult Success(OfficialCatalog catalog, string message, IReadOnlyList<DataValidationError> warnings = null) =>
            new OfficialCatalogGateResult(true, false, message, catalog, Array.Empty<DataValidationError>(), warnings);

        public static OfficialCatalogGateResult Absent(string message) =>
            new OfficialCatalogGateResult(true, true, message, null, Array.Empty<DataValidationError>(), Array.Empty<DataValidationError>());

        public static OfficialCatalogGateResult Failed(string message, IEnumerable<DataValidationError> errors, IReadOnlyList<DataValidationError> warnings = null)
        {
            var list = errors == null ? new List<DataValidationError>() : errors.ToList();
            if (list.Count == 0)
                list.Add(new DataValidationError("", "", "directory", SchemaErrorKind.InvalidType, "", message ?? "공식 카탈로그 검증 실패"));
            return new OfficialCatalogGateResult(false, false, message, null, new ReadOnlyCollection<DataValidationError>(list), warnings);
        }
    }

    /// <summary>
    /// 공식 JSON 16종 디렉터리의 존재·엄격 검증 게이트 (IMP-037C).
    /// Unity 빌드와 check_design/CatalogCheck가 같은 규칙을 쓴다.
    /// </summary>
    public static class OfficialCatalogGate
    {
        public const string DefaultRelativeDirectoryName = "OfficialCatalog";
        public const string RequireOfficialEnvVar = "DARKLEGION_REQUIRE_OFFICIAL_CATALOG";
        public const string OfficialCatalogPathEnvVar = "DARKLEGION_OFFICIAL_CATALOG";
        public const string OfficialCatalogWorkbookEnvVar = "DARKLEGION_OFFICIAL_CATALOG_XLSX";

        /// <summary>
        /// 모드 문자열을 해석한다. null/빈 문자열만 Development 기본.
        /// 허용: development/dev/0/false, required/official/1/true/yes.
        /// </summary>
        public static bool TryParseMode(string raw, out OfficialCatalogGateMode mode, out string error)
        {
            mode = OfficialCatalogGateMode.Development;
            error = null;
            if (string.IsNullOrWhiteSpace(raw))
            {
                mode = OfficialCatalogGateMode.Development;
                return true;
            }

            string value = raw.Trim();
            if (value.Equals("development", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("dev", StringComparison.OrdinalIgnoreCase) ||
                value == "0" ||
                value.Equals("false", StringComparison.OrdinalIgnoreCase))
            {
                mode = OfficialCatalogGateMode.Development;
                return true;
            }

            if (value.Equals("required", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("official", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("officialrequired", StringComparison.OrdinalIgnoreCase) ||
                value == "1" ||
                value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("yes", StringComparison.OrdinalIgnoreCase))
            {
                mode = OfficialCatalogGateMode.OfficialRequired;
                return true;
            }

            error = $"허용되지 않은 공식 카탈로그 게이트 모드 '{value}'. 사용: development|required";
            return false;
        }

        /// <summary>환경 변수 모드. 미설정은 Development. 잘못된 값은 예외(자동 Development 전환 금지).</summary>
        public static OfficialCatalogGateMode ModeFromEnvironment()
        {
            string raw = Environment.GetEnvironmentVariable(RequireOfficialEnvVar);
            if (!TryParseMode(raw, out var mode, out string error))
                throw new InvalidOperationException(error + $" (환경변수 {RequireOfficialEnvVar}).");
            return mode;
        }

        public static string ResolveCatalogDirectory(string projectRoot)
        {
            string env = Environment.GetEnvironmentVariable(OfficialCatalogPathEnvVar);
            if (!string.IsNullOrWhiteSpace(env)) return Path.GetFullPath(env);
            if (string.IsNullOrWhiteSpace(projectRoot)) return null;
            return Path.GetFullPath(Path.Combine(projectRoot, DefaultRelativeDirectoryName));
        }

        public static string ResolveCatalogWorkbook(string projectRoot)
        {
            string env = Environment.GetEnvironmentVariable(OfficialCatalogWorkbookEnvVar);
            if (!string.IsNullOrWhiteSpace(env)) return Path.GetFullPath(env);
            if (string.IsNullOrWhiteSpace(projectRoot)) return null;
            return Path.GetFullPath(Path.Combine(projectRoot, "OfficialCatalog.xlsx"));
        }

        /// <summary>디렉터리 상태와 모드에 따라 공식 카탈로그를 검증한다. 레거시 DesignData로 대체하지 않는다.</summary>
        public static OfficialCatalogGateResult Validate(string catalogDirectory, OfficialCatalogGateMode mode)
        {
            if (string.IsNullOrWhiteSpace(catalogDirectory))
            {
                return AbsentOrMissing(mode, "null", "공식 카탈로그 경로가 비어 있습니다 (전체 미확보).");
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(catalogDirectory);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return OfficialCatalogGateResult.Failed(
                    "공식 카탈로그 경로가 올바르지 않습니다.",
                    new[]
                    {
                        new DataValidationError("", "", "directory", SchemaErrorKind.InvalidType, catalogDirectory, ex.Message)
                    });
            }

            // Directory.Exists만으로 미확보를 확정하지 않는다. 파일/권한/재분석 지점을 먼저 검사한다.
            bool dirExists = false;
            bool fileExists = false;
            FileAttributes attrs = 0;
            try
            {
                dirExists = Directory.Exists(fullPath);
                fileExists = File.Exists(fullPath);
                if (dirExists || fileExists)
                    attrs = File.GetAttributes(fullPath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return OfficialCatalogGateResult.Failed(
                    "공식 카탈로그 경로에 접근할 수 없습니다.",
                    new[]
                    {
                        new DataValidationError("", "", "directory", SchemaErrorKind.InvalidType, fullPath, ex.Message)
                    });
            }

            if (!dirExists && !fileExists)
                return AbsentOrMissing(mode, fullPath, "공식 카탈로그 디렉터리가 없습니다 (전체 미확보).");

            if (fileExists && !dirExists)
            {
                return OfficialCatalogGateResult.Failed(
                    "공식 카탈로그 경로가 디렉터리가 아니라 일반 파일입니다.",
                    new[]
                    {
                        new DataValidationError("", "", "directory", SchemaErrorKind.InvalidType, fullPath, "디렉터리여야 합니다.")
                    });
            }

            if ((attrs & FileAttributes.ReparsePoint) != 0)
            {
                return OfficialCatalogGateResult.Failed(
                    "공식 카탈로그 디렉터리가 심볼릭 링크·정션 등 재분석 지점입니다.",
                    new[]
                    {
                        new DataValidationError("", "", "directory", SchemaErrorKind.InvalidType, fullPath, "재분석 지점은 허용되지 않습니다.")
                    });
            }

            // 이후는 OfficialCatalogLoader의 fail-closed 검사를 재사용한다 (빈/부분/링크/권한/스키마).
            var load = OfficialCatalogLoader.LoadDirectory(fullPath);
            if (!load.IsValid)
            {
                return OfficialCatalogGateResult.Failed(
                    $"공식 카탈로그 검증 실패 ({load.Errors.Count}건). 레거시로 대체하지 않습니다.",
                    load.Errors,
                    load.Warnings);
            }

            return OfficialCatalogGateResult.Success(
                load.Catalog,
                "공식 카탈로그 16종 엄격 검증 통과.",
                load.Warnings);
        }

        private static OfficialCatalogGateResult AbsentOrMissing(OfficialCatalogGateMode mode, string path, string msg)
        {
            if (mode == OfficialCatalogGateMode.OfficialRequired)
            {
                return OfficialCatalogGateResult.Failed(msg, new[]
                {
                    new DataValidationError("", "", "directory", SchemaErrorKind.MissingTable, path ?? "null", msg)
                });
            }
            return OfficialCatalogGateResult.Absent(msg + " 기존 개발 빌드 경로를 유지합니다.");
        }
    }
}
