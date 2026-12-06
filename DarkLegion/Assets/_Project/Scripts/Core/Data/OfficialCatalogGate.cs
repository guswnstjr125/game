using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// IMP-037C 공식 카탈로그 빌드/도구 게이트 모드.
    /// Development: 공식 디렉터리 전체 미확보 시 통과(미확보 명시). 부분·오류는 실패.
    /// OfficialRequired: 누락·부분·오류 모두 실패.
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

        /// <summary>환경 변수로 모드를 고른다. 1/true/yes/required → OfficialRequired.</summary>
        public static OfficialCatalogGateMode ModeFromEnvironment()
        {
            string raw = Environment.GetEnvironmentVariable(RequireOfficialEnvVar);
            if (string.IsNullOrWhiteSpace(raw)) return OfficialCatalogGateMode.Development;
            raw = raw.Trim();
            if (raw == "1" || raw.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                raw.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
                raw.Equals("required", StringComparison.OrdinalIgnoreCase))
                return OfficialCatalogGateMode.OfficialRequired;
            return OfficialCatalogGateMode.Development;
        }

        public static string ResolveCatalogDirectory(string projectRoot)
        {
            string env = Environment.GetEnvironmentVariable(OfficialCatalogPathEnvVar);
            if (!string.IsNullOrWhiteSpace(env)) return Path.GetFullPath(env);
            if (string.IsNullOrWhiteSpace(projectRoot)) return null;
            return Path.GetFullPath(Path.Combine(projectRoot, DefaultRelativeDirectoryName));
        }

        /// <summary>디렉터리 상태와 모드에 따라 공식 카탈로그를 검증한다. 레거시 DesignData로 대체하지 않는다.</summary>
        public static OfficialCatalogGateResult Validate(string catalogDirectory, OfficialCatalogGateMode mode)
        {
            if (string.IsNullOrWhiteSpace(catalogDirectory) || !Directory.Exists(catalogDirectory))
            {
                string msg = "공식 카탈로그 디렉터리가 없습니다 (전체 미확보).";
                if (mode == OfficialCatalogGateMode.OfficialRequired)
                {
                    return OfficialCatalogGateResult.Failed(msg, new[]
                    {
                        new DataValidationError("", "", "directory", SchemaErrorKind.MissingTable, catalogDirectory ?? "null", msg)
                    });
                }
                return OfficialCatalogGateResult.Absent(msg + " 기존 개발 빌드 경로를 유지합니다.");
            }

            // 디렉터리는 있으나 항목이 없으면 "미확보"가 아니라 잘못된/부분 입력이다.
            string[] entries;
            try
            {
                entries = Directory.GetFileSystemEntries(catalogDirectory);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return OfficialCatalogGateResult.Failed(
                    "공식 카탈로그 디렉터리를 열거할 수 없습니다.",
                    new[]
                    {
                        new DataValidationError("", "", "directory", SchemaErrorKind.InvalidType, catalogDirectory, ex.Message)
                    });
            }

            if (entries.Length == 0)
            {
                return OfficialCatalogGateResult.Failed(
                    "공식 카탈로그 디렉터리가 비어 있습니다 (부분/잘못된 입력).",
                    new[]
                    {
                        new DataValidationError("", "", "directory", SchemaErrorKind.MissingTable, catalogDirectory, "공식 JSON 16종이 없습니다.")
                    });
            }

            var load = OfficialCatalogLoader.LoadDirectory(catalogDirectory);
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
    }
}
