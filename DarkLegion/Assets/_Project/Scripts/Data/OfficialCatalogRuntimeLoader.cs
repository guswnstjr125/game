using System;
using System.IO;
using DarkLegion.Core;
using UnityEngine;

namespace DarkLegion.Data
{
    /// <summary>
    /// Unity 제품 경로의 공식 카탈로그(JSON 16종) 로더 (IMP-044, RD-18 §2·§11).
    /// 별도 해석 엔진을 두지 않고 Core <see cref="OfficialCatalogGate"/>(OfficialRequired)와 <see cref="OfficialProductCatalog"/>를 그대로 호출한다.
    /// 누락·오류 시 레거시 DesignData로 자동 대체하지 않고 fail-closed 예외를 던진다.
    /// </summary>
    public static class OfficialCatalogRuntimeLoader
    {
        public static string DefaultCatalogDirectory()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            return OfficialCatalogGate.ResolveCatalogDirectory(projectRoot);
        }

        public static OfficialProductCatalog LoadRequired(string catalogDirectory = null)
        {
            string dir = string.IsNullOrWhiteSpace(catalogDirectory)
                ? DefaultCatalogDirectory()
                : Path.GetFullPath(catalogDirectory);
            return OfficialProductCatalog.LoadRequired(dir);
        }
    }
}
