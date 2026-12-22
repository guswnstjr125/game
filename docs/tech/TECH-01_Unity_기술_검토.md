# TECH-01 Unity 기술 환경 검토

> 작성 2026-12-03 · 작업 TECH-01 · 상태: **검토 완료 — 사용자·PM 판단 대기 (CONDITIONAL PASS)**
> 기준: 기획 `REPLAN\RP-06_최종_기획_확정.md` (RP-06C, 2026-12-03 사용자 최종 승인) · 제품 작업 트리 `claude/fix-04-02` HEAD `8b5c4ef2`
> 범위: 읽기 전용 조사와 권고. 패키지·설정·코드·데이터를 바꾸지 않았고 테스트·빌드·시뮬레이션을 돌리지 않았다.
> 표기: **[확인]** 파일로 확인 · **[추정]** 파일로 확인하지 못한 판단 · **[미검증]** 확인 수단 없음.
> 이 문서의 번호(`T-`, `A-`, `R-`, `TD-`)는 D 번호도, RP 번호도 아니다.
> 현행 계약은 TECH-01B를 따른다. (REVISION-DOCS-01, 2026-12-22. 본문은 검토 당시 기록이라 고치지 않음)

---

## 1. 최종 기획 승인 기준

| 항목 | 내용 |
|---|---|
| 승인 | 2026-12-03 사용자 최종 승인 (RP-06C) |
| 기획 결정 | 52건 완료 (TECH-01 지시문 §1 기준) |
| 확정 기획 | 114개 항목 (RP-06-F01~F114) |
| 기존 RP 대조 | 305건 완료, 기획 OPEN 0건 |
| 중립(NEU) | 회복 사용 가능, 부활 불가. 구체 구성·난이도는 후속 개발 보류 |
| 이 검토가 기준으로 삼는 핵심 기획 | 아군 4칸 가로 일렬(F01~F03), 적 전투당 10·동시 4·즉시 충원(F04~F07), 보스 본체+하수인(F10~F16), 개별 즉시 공격·상호 피해(F17~F20), 다회 공격(F100·F101), 전체 행동 예고(F31), 전용 능력(F107·F108·F113), 전투 한정 융합·진화(F109·F112), Exhaust·Ethereal·Echo(F106·F111), 디버프 3종(F62·F63·F103), 노드 단위 버프(F64~F66), 초기 45노드 단일 경로(F114) |

---

## 2. 실제 Unity 기술 환경 [확인]

| 항목 | 지시문에 알려진 값 | 실제 확인값 | 근거 파일 |
|---|---|---|---|
| Unity 버전 | 6000.3.29f1 | **6000.3.29f1** (리비전 96d2fe17529c) | `ProjectSettings/ProjectVersion.txt` |
| C# 버전 | C# 9 | **LangVersion 9.0** (Unity 생성 csproj, .NET 테스트 csproj 모두) | `DarkLegion.Core.csproj`(생성물), `tools/dotnet/*/*.csproj` |
| API 호환 수준 | — | `apiCompatibilityLevel: 6` (.NET Standard 2.1 계열) [추정: 값 6의 의미는 Unity 내부 열거형 기준] | `ProjectSettings.asset` |
| .NET 테스트 | .NET 8 | **net8.0**, NUnit 3.14.0, NUnit3TestAdapter 4.6.0, Test.Sdk 17.11.1, `TreatWarningsAsErrors` | `tools/dotnet/DarkLegion.Core.Tests` |
| 헤드리스 시뮬레이터 | — | **net8.0 콘솔** `DarkLegion.Sim` (Core 원본 + `SimBot.cs` 컴파일) | `tools/dotnet/DarkLegion.Sim` |
| UI | uGUI | **uGUI 2.0.0, 코드로 생성**(Canvas·Button·Image·Text·ScrollRect를 `AddComponent`). 프리팹 0개, TextMeshPro 미사용(레거시 `Text`) | `Scripts/UI/*.cs` |
| 입력 | — | **Input System 전용** (`activeInputHandler: 1`). UI는 `InputSystemUIInputModule` + EventSystem 포인터 이벤트(`IPointerClickHandler`, 드래그 핸들러). 직접 API는 `Keyboard.current` 2곳. 템플릿 `InputSystem_Actions.inputactions`는 코드에서 참조 없음 | `ProjectSettings.asset`, `Scripts/UI` |
| 렌더링 | — | **URP 17.3.0 + 2D Renderer** (`UniversalRP.asset` → `Renderer2D.asset`), 모든 품질 단계가 같은 URP 에셋, Linear 색 공간 | `QualitySettings.asset`, `Assets/Settings` |
| 해상도 | — | 기본 1920×1080, 전체 화면 모드 1 | `ProjectSettings.asset` |
| 씬 | — | 빌드 씬 1개 `SampleScene` (뷰는 코드로 화면을 만든다) | `EditorBuildSettings.asset` |
| 데이터 | Excel → JSON → ScriptableObject | 아래 §2.2 — **런타임은 JSON을 직접 읽는다. SO는 에디터 임포터가 만들지만 런타임에서 쓰지 않는다** | `BattleScreenView.LoadData`, `GameData.FromJson`, `Scripts/Editor/*Importer.cs` |
| Core 비의존 | UnityEngine 비의존 | **`noEngineReferences: true`** | `DarkLegion.Core.asmdef` |

### 2.1 어셈블리 의존 관계 [확인]

```
DarkLegion.Core            (UnityEngine 참조 없음, 참조 0)
  ↑
DarkLegion.Data            → Core   (ScriptableObject 정의 17종)
  ↑
DarkLegion.Editor          → Core, Data   (Editor 전용: 임포터, 빌드 처리)
DarkLegion.Editor.Tests    → Core, Data, Editor
DarkLegion.Tests.Import.EditMode → Core, Data, Editor
DarkLegion.Tests.EditMode  → Core (+ TestRunner, nunit)
DarkLegion.Tests.PlayMode  → Core, UnityEngine.UI (+ TestRunner, nunit)
Assembly-CSharp (Scripts/UI, asmdef 없음) → Core (+ uGUI, Input System)
.NET: DarkLegion.Core.Tests / DarkLegion.Sim → Core 소스 파일 직접 컴파일
```

- 규모: Core 약 12,000줄(.cs 파일 50여 개, 폴더 Actions·AI·Battle·Cards·Damage·Data·Field·Random·Run·Save·Status·UI·Units), UI 약 3,500줄(뷰 10개). [확인: `wc -l`]
- Core 안에 화면 세션(`Core/UI/*ScreenSession`)이 있어 화면 상태·흐름이 Unity 밖에서 테스트된다. Unity 쪽 뷰는 그리기·입력만 맡는다 (Presenter 성격).
- UI 스크립트는 asmdef가 없어 `Assembly-CSharp`에 들어간다.

### 2.2 데이터 관리 [확인]

| 단계 | 실제 |
|---|---|
| 원본 | `docs/design`의 정본 Excel |
| 내보내기 | `tools/export_game_data.py` → `DarkLegion/DesignData/*.json` 32개 표 |
| SO 생성 | Editor 임포터(Card·Enemy·Encounter·RestRule·StageContent)가 `Assets/_Project/Data/Generated`에 SO 426개 생성 (BossPatterns·Cards·ClassStarts·Curses·EliteRelics·Encounters 등) |
| 런타임 로드 | 뷰가 `Application.dataPath/../DesignData/*.json`을 읽어 Core `GameData.FromJson` → `GameDataLoader.Load`. JSON 파서는 Core 자체 구현(`Core/Data/Json.cs`), 외부 JSON 라이브러리·`JsonUtility` 없음 |
| 빌드 배포 | `DesignDataBuildProcessor`가 Windows 빌드 전 32개 표를 검사하고 빌드 후 `DesignData` 폴더를 배포 위치로 복사 |
| 리소스 | `Resources.Load`·Addressables·Sprite Atlas 사용 0. 카드·몬스터 이미지 없음(1×1 흰 텍스처로 그림) |

### 2.3 저장 구조 [확인]

- `Core/Save`: `RunSave`(버전 1 = 2층, 2 = 5층), `MetaSave`, `MetaProgression`, `SaveFileStore`. 경로는 호출자가 `persistentDataPath/SaveData`를 넘긴다.
- 직렬화는 Core 자체 JSON. 지원하지 않는 버전은 예외로 거부한다.
- 메타 저장에는 Soul·Sigil·해금 기록이 들어 있다 (RP-06 X13·TECH U66).

### 2.4 테스트·시뮬레이터 구조 [확인, 실행 안 함]

| 묶음 | 위치 | 테스트 속성 수(정적 집계) |
|---|---|---|
| Unity EditMode | `Tests/EditMode` | 726 |
| Unity PlayMode | `Tests/PlayMode` | 56 |
| Editor 임포터 | `Scripts/Editor/Tests` | 16 |
| .NET (EditMode 소스 포함 컴파일 + 시뮬 정책 테스트) | `tools/dotnet/DarkLegion.Core.Tests` | 173 (+ EditMode 소스) |

- 수치는 `[Test]`·`[TestCase]`·`[UnityTest]` 문자열 집계다. 실제 케이스 수·통과 여부는 이번에 확인하지 않았다.
- 공식 봇·시뮬레이터(`SimBot`, `PolicyEngine`, `RunSimulator`)는 기존 규칙(Front/Middle/Back, Command/Resolve) 전제로 짜여 있다.

---

## 3. 설치 패키지와 사용 현황

### 3.1 직접 의존성 (manifest, 16개) [확인]

| 패키지 | manifest | 실제 해석(lock) | 코드·에셋 사용 | 판단 |
|---|---|---|---|---|
| com.unity.ugui | 2.0.0 | 2.0.0 | **사용** (12파일) | 유지 |
| com.unity.inputsystem | 1.20.1 | 1.20.1 | **사용** (UI 입력 모듈, `Keyboard.current`) | 유지 |
| com.unity.render-pipelines.universal | 17.0.3 | **17.3.0** (builtin) | **사용** (URP 2D Renderer) | 유지 |
| com.unity.test-framework | 1.4.5 | **1.6.0** (builtin) | **사용** (EditMode·PlayMode) | 유지 |
| com.unity.ide.rider / ide.visualstudio | 3.0.34 / 2.0.22 | 동일 | 에디터 연동 | 유지 |
| com.unity.2d.sprite | 1.0.0 | 1.0.0 | 스프라이트 에디터 (이미지 도입 시 필요) | 유지 |
| com.unity.2d.animation | 10.1.4 | 10.1.4 | **사용 흔적 없음** (`.anim`·`.controller`·Animator 0) | 미사용 |
| com.unity.2d.psdimporter | 10.0.0 | 10.0.0 | 사용 흔적 없음 | 미사용 |
| com.unity.2d.aseprite | 1.2.1 | 1.2.1 | 사용 흔적 없음 | 미사용 |
| com.unity.2d.spriteshape | 10.0.7 | 10.0.7 | 사용 흔적 없음 | 미사용 |
| com.unity.2d.tilemap / tilemap.extras | 1.0.0 / 4.2.1 | 동일 | 사용 흔적 없음 | 미사용 |
| com.unity.2d.tooling | 1.0.0 | 1.0.0 | 사용 흔적 없음 | 미사용 |
| com.unity.timeline | 1.8.7 | 1.8.7 | 사용 흔적 없음 (`.playable`·PlayableDirector 0) | 미사용 |
| com.unity.visualscripting | 1.9.5 | 1.9.5 | 사용 흔적 없음 | 미사용 |

- "미사용"은 저장소에 추적되는 `.cs`와 에셋 확장자 검색 기준이다. 템플릿 기본 설치분으로 보인다 [추정: URP 2D 템플릿 기본 구성].
- manifest와 lock이 다른 두 개(URP, Test Framework)는 Unity 6.3이 에디터 내장 버전으로 고정해 해석한 것이다(`source: builtin`). 이상 징후는 아니다 [추정]. 패키지 버전과 이 에디터 버전의 공식 호환표는 **[미검증]** (이번에 외부 문서를 조회하지 않음). lock에 해석 오류 표시가 없고 `Library/PackageCache`에 모두 받아져 있다는 점까지만 확인했다.

### 3.2 간접 의존성 (lock depth ≥ 1, 주요) [확인]

com.unity.2d.common 12.0.4, burst 1.8.31, collections 2.7.1, mathematics 1.3.3, render-pipelines.core 17.3.0, shadergraph 17.3.0, render-pipelines.universal-config 17.0.3, searcher 4.9.5, test-framework.performance 3.7.0, ext.nunit 2.0.5, nuget.mono-cecil 1.11.6, 모듈(animation·audio·director·imgui·jsonserialize·particlesystem·physics·physics2d·terrain·tilemap·ui·uielements 등).

- Shader Graph·Burst·Collections는 2D·URP 패키지의 의존으로 이미 들어와 있다. 직접 쓰지는 않는다.
- manifest에 `com.unity.modules.*`를 직접 적지 않았다. 필요한 모듈은 다른 패키지 의존으로만 들어온다 → 미사용 2D 패키지를 빼면 함께 빠지는 모듈이 생길 수 있다(§6 R-07).

---

## 4. 기술별 유지·도입 권고

분류: **T1** 기존 유지 · **T2** 세부 설계 전 결정 필요 · **T3** 개발 단계 도입 검토 · **T4** 그래픽·연출 단계 검토 · **T5** 도입 불필요.

| 기술 | 현재 | 호환 | 신규 기획 필요성 | 기존 대체 | 이점 | 기존 코드 영향 | 이전 위험 | 의존·유지 부담 | 권장 시점 | 분류 |
|---|---|---|---|---|---|---|---|---|---|---|
| Input System (UI 경로) | 사용 | lock 정상 [호환 공식표 미검증] | 카드·몬스터·대상 선택은 포인터 이벤트로 충분 | — | 이미 적용 | 없음 | 없음 | 없음 | 지금 | **T1** |
| Input System Action 에셋(`.inputactions`) | 템플릿만 있음, 미참조 | 동일 | 키보드 단축키·게임패드 지원이 기획에 없음 | `Keyboard.current` 직접 호출 | 키 재설정·게임패드 | 단축키 코드 몇 줄 | 낮음 | 낮음 | 단축키·패드 지원을 정할 때 | **T3** |
| 레거시 Input Manager | 비활성 | — | 불필요 | Input System | — | — | — | — | — | **T5** |
| uGUI (코드 생성) | 사용 | 정상 | 4칸 전장·10적 대기열·예고·카드 손패 모두 uGUI로 가능 | — | 기존 뷰·PlayMode 테스트 재사용 | 없음 | 없음 | 코드 생성 UI는 화면이 커질수록 유지비 증가 | 지금 | **T1** (구성 방식은 T2-02) |
| UI Toolkit | 미사용 (모듈만 의존으로 존재) | Unity 6 런타임 지원 [미검증: 이 버전의 런타임 기능 범위] | 필수 아님 | uGUI | 스타일 시트·레이아웃·데이터 바인딩, 대량 목록 | 화면 뷰 10개 재작성, PlayMode 테스트 재작성 | **높음** (월드 공간 연출·드래그·파티클과 섞는 구조가 uGUI보다 복잡) | 신규 학습·두 UI 체계 공존 | 메뉴·결과·도감 같은 정적 화면에 한정 검토 가능 | **T2** (비교 §4.1) |
| TextMeshPro | 미사용 (레거시 `Text`) | Unity 6에서 uGUI 2.0에 통합 [추정] | 한글 카드 텍스트 품질·키워드 강조 | 레거시 Text | 선명도·리치 텍스트·폰트 아틀라스 | `Text` 6곳 교체 | 낮음 | 한글 폰트 아틀라스 관리 | 카드 UI 설계 시 | **T3** |
| ScriptableObject | 생성은 하나 런타임 미사용 | 정상 | 필수 아님 (런타임은 JSON) | JSON 직접 로드 | 인스펙터 편집·에셋 참조 | — | — | 생성물 426개가 쓰이지 않고 유지됨 | 데이터 경로 결정과 함께 | **T2** (T2-03) |
| Resources | 미사용 | 정상 | 카드·몬스터 이미지가 들어오면 로드 수단 필요 | 직접 참조·Addressables | 단순 | 없음 | 빌드 크기·메모리 제어 약함 | 낮음 | 이미지 도입 시 | **T2** (비교 §4.1) |
| Addressables | 미사용·미설치 | [미검증] | 지금 규모(카드 196·적 수십)에서는 필수 아님 | Resources / 직접 참조 | 비동기 로드·번들·업데이트 배포 | 로드 코드 비동기화 | 중간 (빌드 파이프라인·그룹 관리) | 패키지 추가, 빌드 단계 증가 | DLC·원격 배포를 정할 때 | **T2** 결정, 도입은 **T3** 이후 (비교 §4.1) |
| Sprite Atlas | 미사용 | 2D Sprite 패키지 내장 | 카드·몬스터 이미지 다수일 때 드로콜 절감 | 개별 스프라이트 | 성능 | 없음 | 낮음 | 아틀라스 구성 관리 | 이미지 에셋 도입 시 | **T4** |
| URP 2D Renderer | 사용 | 정상 | 2D 카드 전투에 적합 | — | 2D 조명·후처리 | 없음 | 없음 | 없음 | 지금 | **T1** |
| Shader Graph | 간접 설치, 미사용 | 정상 | 카드 효과·디버프 시각 효과 | Particle·기본 셰이더 | 연출 | 없음 | 낮음 | 셰이더 관리 | 그래픽 단계 | **T4** |
| 2D Animation | 설치, 미사용 | 정상 | 골격 애니메이션은 기획 요구 없음 | 스프라이트 시트·트윈 | 캐릭터 연출 | 없음 | 낮음 | 리깅 작업 | 그래픽 단계 | **T4** |
| PSD Importer·Aseprite | 설치, 미사용 | 정상 | 아트 제작 방식에 따름 | 일반 PNG | 아트 파이프라인 | 없음 | 낮음 | 낮음 | 아트 방식 결정 시 | **T4** |
| Sprite Shape·Tilemap(+Extras)·2D Tooling | 설치, 미사용 | 정상 | 카드 전투·노드 맵에 타일·지형 불필요 [추정] | — | 없음 | 없음 | 제거 시 간접 모듈 빠짐(R-07) | 낮음 | — | **T5** (제거는 별도 승인) |
| Particle System | 모듈만 존재, 미사용 | 정상 | 피격·사망·디버프 연출 | — | 연출 | 없음 | 낮음 | 낮음 | 그래픽 단계 | **T4** |
| Timeline | 설치, 미사용 | 정상 | 보스 등장 컷신 정도 | 코드 트윈 | 연출 시퀀스 | 없음 | 낮음 | 중간 | 그래픽 단계 | **T4** |
| Visual Scripting | 설치, 미사용 | 정상 | 불필요 (Core가 C# 규칙 엔진) | C# | 없음 | 없음 | — | 에디터 로드 부담 | — | **T5** (제거는 별도 승인) |
| Localization 패키지 | 미설치. 텍스트는 `Cards_Text` 등 데이터 표 | [미검증] | 다국어 출시 계획이 기획에 없음 | 데이터 표 기반 텍스트 | 다국어·폰트 대체 | 텍스트 조회 경로 변경 | 중간 | 패키지 추가 | 다국어 출시 결정 시 | **T3** |
| Unity Profiler | 에디터 기본 | 정상 | 10적·즉시 충원·트리거 연쇄 성능 확인 | — | 병목 확인 | 없음 | 없음 | 없음 | 개발 단계 | **T1** (도구로 사용) |
| Unity Test Framework | 사용 (1.6.0) | 정상 | 뷰·통합 검증 | — | PlayMode 검증 | 없음 | 없음 | 없음 | 지금 | **T1** |
| .NET 8 + NUnit (Core) | 사용 | 정상 | 신규 전투 규칙 TDD의 주 경로 | — | Unity 없이 빠른 테스트·시뮬 | 없음 | 없음 | C# 9 문법 제한 유지 필요 | 지금 | **T1** |
| Burst·Collections·Mathematics | 간접 설치, 미사용 | 정상 | 불필요 (턴제 소규모 연산) | 일반 C# | 없음 | — | — | — | — | **T5** |
| DOTween 등 외부 트윈 | 미설치 | [미검증] | 연출 단계에서 검토 | 코루틴·코드 트윈 | 연출 생산성 | 없음 | 외부 의존 | 라이선스·유지 | 그래픽 단계 | **T4** |

### 4.1 기존 유지안과 신규 도입안 비교 (지정 3종)

**Input System — 결론: 이미 도입돼 있다. 유지(T1).**

| 안 | 내용 | 장점 | 단점 |
|---|---|---|---|
| 유지 | 현재처럼 EventSystem 포인터 이벤트 + `InputSystemUIInputModule`, 필요한 단축키만 `Keyboard.current` | 변경 0, 기존 PlayMode 테스트 그대로 | 키 재설정·게임패드 지원 없음 |
| Action 에셋 도입 | `.inputactions`로 확인·취소·턴 종료 등 행동 정의 | 키 재설정·패드 대응 | 기획 요구 없음, 작업 추가 |
| 입력 잠금·중복 입력 방지 | 어느 안이든 **입력 기술이 아니라 Core 상태(예: 행동 처리 중 잠금)로 처리**하는 편이 테스트하기 쉽다 [추정: 현재 Core 세션 구조 기준] | — | 세부 설계에서 정할 항목 (TD-05) |

**UI Toolkit — 결론: 전투 화면은 uGUI 유지 권고. 정적 화면 부분 도입은 사용자 선택(T2-01).**

| 안 | 내용 | 장점 | 단점 |
|---|---|---|---|
| A. uGUI 유지 | 전 화면 uGUI, 코드 생성 또는 프리팹 | 기존 뷰 10개·PlayMode 56개 재사용, 드래그·월드 공간 연출·파티클과 결합 쉬움 | 코드 생성 레이아웃은 화면이 늘수록 유지비 증가 |
| B. UI Toolkit 전면 | 모든 화면 UXML·USS | 스타일 일관성, 데이터 바인딩 | 뷰 전부 재작성, 테스트 재작성, 전투 연출 결합 복잡 — **위험 높음** |
| C. 혼합 | 전투는 uGUI, 메뉴·결과·도전과제·설정은 UI Toolkit | 정적 화면 생산성 | 두 UI 체계 공존, 입력 모듈·포커스 처리 이중화 |

권고: **A**. B는 이점에 비해 이전 위험이 크다. C는 결과 화면·도전과제 화면 작업 때 다시 볼 수 있다.

**Addressables — 결론: 지금은 도입하지 않고, 이미지 로드 방식만 세부 설계 전에 정한다(T2-04).**

| 안 | 내용 | 장점 | 단점 |
|---|---|---|---|
| A. 직접 참조 / Resources | 이미지 에셋을 직접 참조하거나 `Resources`로 로드 | 단순, 동기 로드, 패키지 추가 없음 | 전체가 빌드에 포함, 메모리 제어 약함 |
| B. Addressables | 그룹·라벨로 비동기 로드 | 메모리·배포 제어, 추후 콘텐츠 추가 배포 | 패키지·빌드 단계 추가, 로드 코드 비동기화, 테스트 복잡도 증가 |

권고: **A로 시작**하고 이미지 조회를 한 곳(카드 ID → 이미지)으로 모아 두면 나중에 B로 바꿀 때 영향이 그 한 곳에 머문다. 원격 배포·DLC 계획이 생기면 B를 재검토.

---

## 5. 신규 기획과 기존 구조의 적합성

분류: **REUSE** 재사용 · **EXTEND** 확장 · **REWORK** 구조 변경 검토 · **NEW** 신규 · **DEFER** 후속 · **UNKNOWN** 추가 확인.

| ID | 신규 기획 | 기존 구조 (확인한 것) | 분류 | 근거·메모 |
|---|---|---|---|---|
| A-01 | 아군 4칸 가로 일렬, 위치 영향 없음 (F01~F03) | `BattleField`: 아군 3칸 `Front·Middle·Back`, Front DEF +1, 앞줄 개념 | **REWORK** | 칸 수 상수와 위치 열거형·앞줄 규칙이 전투·AI·피해 계산·봇에 퍼져 있다 [추정: 참조 범위 미집계] |
| A-02 | 적 전투당 최대 10, 동시 4, 즉시 충원 (F04~F07) | 적 5칸, Wave 1·2 구성(`Encounters`) | **REWORK** | 대기열·충원 시점이 액션 큐와 사망 처리 순서에 걸린다 (RP-06 §6 TECH) |
| A-03 | 보스 본체 + 하수인 4칸 분리 (F10~F16) | 보스는 적 슬롯 유닛, `BossPattern` | **REWORK** + NEW | 본체를 슬롯 밖 대상으로 다루는 구조 필요 |
| A-04 | 개별 즉시 공격·상호 피해 (F17~F20) | `TurnFlow`: Command → Resolve 일괄, 방어 명령 | **REWORK** | 턴 흐름의 중심 변경. 액션 큐(`QueueProcessor`)·트리거(`TriggerBus`)는 재사용 후보 [추정] |
| A-05 | 다회 공격·추가 공격 (F22·F100·F101) | 공격 1회 전제 | **EXTEND** | 유닛별 남은 공격 횟수 개념 추가 |
| A-06 | 도발·전체 행동 예고 (F27~F33) | 의도 아이콘(종류만), `EnemyBrain` | **EXTEND** | 예고 대상·수치 표시와 디버프로 예정 행동 차단 |
| A-07 | 클래스 전용 희생·융합·진화·회복·부활 (F107·F113) | 희생·손패 융합(`Fusion.cs`, 레시피·랜덤 풀) 있음. 진화·부활 규칙 없음 | 희생 **EXTEND**, 융합 **REWORK**, 진화 **NEW**, 회복 **EXTEND**, 부활 **REWORK** | 기존 부활은 D-87(HP 50%), 신규는 HOL 전용·최대 HP |
| A-08 | 전투 한정 융합·진화 (F109·F112) | 융합은 영구(재료 영구 소멸, 결과가 런 덱 편입, 융합 기록 저장) | **REWORK** | 덱(런 소유)과 전투 중 카드 상태를 분리하는 구조 필요 |
| A-09 | 카드 순환, Exhaust·Ethereal·Echo (F59~F61·F106·F111) | `RuntimeDeck`: Draw·Hand·Discard·Exhaust·Field·Destroyed 더미, `IsEthereal` 있음. Echo 런타임은 `25` §1에 설계됨 | **EXTEND** | 영역 구조가 이미 있다. 전투 종료 복구·Echo 임시 카드 추가 |
| A-10 | 전투형·지속형·보스 전용 디버프 (F62·F63·F103·F104) | `StatusContainer`(전투 상태이상), `Status_Master` | 전투형 **EXTEND**, 지속형·보스 전용 **NEW** | 노드·층 수명 상태가 런 상태에 필요 |
| A-11 | 노드 단위 버프 (F64~F66) | 없음 | **NEW** | 런 상태 + 저장 필드 |
| A-12 | 저장·이어하기 (F97) | `RunSave` v1·v2, `MetaSave`, Core 자체 JSON | **EXTEND** | 새 저장 버전 필요. 전투 중 저장 범위(융합·진화·충원 대기열)는 설계·기술 결정 |
| A-13 | 초기 45노드 단일 경로 (F114) | `RunMap.NodesPerFloor = 9`, 5층 모드 | **REUSE** + EXTEND | 노드 수는 그대로. 층 중간 휴식 랜덤 배치·노드 종류 규칙만 확장 |
| A-14 | 후속 가변 노드·분기 맵 | 노드 번호 = 진행 위치 전제 | **DEFER** | 초기 범위 밖. 노드 ID 체계를 지금부터 분리해 두면 이전 비용이 줄어든다(TD-07) |
| A-15 | 클래스별 난이도 해금·결과 기록·도전과제 (F92~F99) | `MetaProgression`: Soul·Sigil·카드 언락·업적 화폐 | **REWORK** | 메타 재화 제거, 기록 구조 변경. 기존 저장 처리 방식 결정 필요(T2-05) |
| A-16 | 데이터 경로 (전 항목 공통) | Excel → JSON → Core 직접 로드, SO는 미사용 생성물 | **REUSE** (JSON 경로) / **UNKNOWN** (SO의 역할) | T2-03 |
| A-17 | 공식 봇·시뮬레이터 | 기존 규칙 전제 정책 엔진 | **REWORK** | RP-06 §6 TECH. 기획이 바뀐 만큼 정책 재작성 |
| A-18 | 기존 테스트 | EditMode 726·PlayMode 56·.NET 173 (정적 집계) | **UNKNOWN** | 신규 규칙과 충돌하는 테스트 범위는 세부 설계 후 집계해야 알 수 있다 |

요약: REUSE 2(일부) · EXTEND 8 · REWORK 9 · NEW 4 · DEFER 1 · UNKNOWN 2 (한 항목에 여러 분류가 있어 합계는 항목 수와 다르다). **전투 코어(A-01~A-04, A-08)는 사실상 재작성 수준**이고, 덱·상태·저장·맵·데이터 로딩은 확장으로 갈 수 있다.

---

## 6. 기술적 위험과 제약

| ID | 위험·제약 | 영향 | 근거 |
|---|---|---|---|
| R-01 | 전투 코어 구조 변경(칸 수·위치·턴 흐름·적 대기열·보스 본체)이 Core 전반과 기존 테스트 다수에 걸친다 | 일정·회귀 | §5 A-01~A-04 |
| R-02 | 기존 테스트가 이전 규칙을 단언한다. 신규 규칙 구현 시 대량 실패가 예상되며, 유지·수정·폐기 기준이 필요하다 | 테스트 신뢰도 | §2.4, A-18 |
| R-03 | 공식 봇·시뮬레이터가 이전 규칙 전제다. 밸런스 측정 기준선이 사라진다 | 밸런스 검증 | A-17, RP-06 §6 |
| R-04 | 저장 호환: 기존 `RunSave` v1·v2와 메타 저장(Soul·Sigil·해금)을 새 구조와 어떻게 할지 | 기존 QA 저장, 이어하기 | A-12, A-15 |
| R-05 | ScriptableObject 426개가 생성되지만 런타임에서 쓰이지 않는다. "Excel → JSON → SO" 전제와 실제가 다르다 | 데이터 이중 관리 | §2.2 |
| R-06 | 런타임 데이터가 빌드 옆 `DesignData` 폴더(Windows 빌드 후처리 복사)에 의존. 다른 플랫폼 배포 경로는 없다 | 배포 | `DesignDataBuildProcessor` |
| R-07 | 미사용 2D 패키지를 빼면 그 패키지를 통해 들어온 모듈(예: physics2d, tilemap)도 빠질 수 있다. manifest에 모듈을 직접 적지 않았기 때문 | 패키지 정리 시 컴파일 오류 가능 | §3.2 |
| R-08 | C# 9 제약: Unity와 .NET 테스트가 같은 원본을 컴파일하므로 C# 10 이상 문법을 쓸 수 없다 | 코드 작성 | `tools/dotnet` csproj 주석 |
| R-09 | 코드로 만드는 uGUI는 화면 수·요소 수(4칸·적 4+대기열·보스 본체·예고·손패·버프·디버프 표시)가 늘면 유지 비용이 커진다 | UI 생산성 | §2, T2-02 |
| R-10 | 레거시 `Text`의 한글 표시 품질·리치 텍스트 한계 | 카드 가독성 | §4 TMP |
| R-11 | 액션 큐·트리거 버스가 즉시 공격·즉시 충원·상호 피해 동시 사망과 맞는지 확인 전 | 전투 처리 순서 | RP-06 §6, A-04 [미검증] |
| R-12 | 메인 `C:\game` 작업 트리에 ProjectSettings 미커밋 변경이 있다(보호 대상). 제품 트리 설정과 다를 수 있어 기술 판단은 제품 트리(8b5c4ef2) 기준으로만 했다 | 환경 혼동 | 보호 대상 목록 |

---

## 7. 사용자 결정이 필요한 기술 선택

| ID | 질문 | 선택지 | 권고 | 이유 |
|---|---|---|---|---|
| T2-01 | UI 프레임워크 | A uGUI 유지 / B UI Toolkit 전면 / C 혼합 | **A** | 기존 뷰·테스트 재사용, 전투 연출 결합이 쉽다 |
| T2-02 | uGUI 화면 구성 방식 | 현재처럼 코드 생성 유지 / 프리팹·씬 기반으로 전환 / 혼합(레이아웃 프리팹 + 코드 바인딩) | 혼합 [추정 근거: 신규 전투 화면 요소가 많다] | 레이아웃은 에디터에서 조정하고 로직·테스트는 코드에 둔다. 사용자 작업 방식에 따라 다름 |
| T2-03 | 런타임 데이터 원천 | JSON 직접 로드 유지(SO 생성 중단 또는 검증용으로만) / SO를 런타임 원천으로 전환 | **JSON 유지** | Core가 Unity 없이 같은 데이터를 읽어야 .NET 테스트·시뮬레이터가 돈다. SO 생성물의 역할을 정해 이중 관리를 없앤다 |
| T2-04 | 이미지 에셋 로드 방식 | 직접 참조·Resources / Addressables | **직접 참조·Resources로 시작** | 현재 규모에 충분, 조회 지점 한 곳으로 모아 후속 전환 대비 |
| T2-05 | 기존 저장 처리 | 새 버전에서 기존 저장 거부(초기화) / 변환 지원 | 거부(초기화) [추정 근거: 정식 배포 전 저장] | 기존 QA 저장은 보호 대상이므로 **삭제하지 않고 새 버전이 읽지 않는 방식**으로 해야 한다 |
| T2-06 | 미사용 패키지 정리 | 지금 유지 / 그래픽 단계 전 정리 / 지금 정리 | **지금은 유지, 정리는 별도 승인 작업** | 정리는 패키지 변경이라 이번 범위 밖이며 R-07 위험이 있다 |
| T2-07 | 기존 테스트·봇 처리 기준 | 신규 규칙과 충돌하는 테스트를 수정 / 폐기 후 재작성 / 보관 후 신규 작성 | 세부 설계 산출물에 맞춰 결정 | 범위는 설계 후에 알 수 있다(A-18) |

- T2-01·T2-03은 세부 설계의 구조 전제라 **세부 설계 전에** 정하는 것이 좋다. T2-02·T2-04·T2-05는 UI·저장 설계 착수 전까지, T2-06·T2-07은 개발 착수 전까지면 된다.

---

## 8. 세부 설계에 전달할 기술 전제

| ID | 전제 |
|---|---|
| TD-01 | 게임 규칙은 `DarkLegion.Core`(UnityEngine 비의존, C# 9)에 둔다. 신규 전투·덱·상태 규칙은 .NET 8 + NUnit으로 먼저 검증할 수 있게 설계한다 |
| TD-02 | 런 단위 소유(덱·유물·런 능력치·버프·디버프)와 전투 단위 상태(전장·융합·진화·Exhaust·Ethereal·Echo·전투 저주)를 분리한다. 전투 종료 시 전투 단위 상태를 버리면 F106·F109·F111·F112의 "전투 후 복구"가 자연히 성립한다 |
| TD-03 | 적 동시 4칸 + 대기열, 보스 본체(슬롯 밖) + 하수인 4칸을 같은 대상 선택 규칙으로 다룰 수 있게 한다 |
| TD-04 | 즉시 공격·상호 피해·즉시 충원·사망 트리거의 처리 순서를 한 곳(액션 큐)에서 결정하고, 순서 규칙을 테스트로 고정한다 |
| TD-05 | 입력 잠금·중복 입력 방지는 Core 상태(처리 중 여부)로 판단하고, 뷰는 그 상태를 표시만 한다 |
| TD-06 | 데이터 원천은 Excel 정본 → JSON(T2-03 결정 전 기준). 새 표·열은 `export_game_data.py`와 `DesignDataBuildProcessor`의 표 목록을 함께 바꾼다 |
| TD-07 | 맵 노드는 "층·순번" 외에 고유 노드 ID를 갖게 해, 후속 가변·분기 맵으로 바꿀 때 저장 형식을 깨지 않게 한다 |
| TD-08 | 저장은 새 버전 번호로 시작하고, 기존 v1·v2 저장 파일과 QA 저장은 건드리지 않는다 |
| TD-09 | 이미지 조회는 "카드·몬스터 ID → 이미지" 한 지점으로 모은다 (T2-04 결정과 무관하게 유지) |
| TD-10 | NEU는 보류 범위다. 구조는 클래스별 능력 허용 목록으로 두되, NEU 데이터·조합 규칙은 만들지 않는다 |

---

## 9. 후속 개발·그래픽 단계로 보류할 기술

| 단계 | 기술 |
|---|---|
| 개발 단계 (T3) | Input Action 에셋(단축키·패드), TextMeshPro(카드 UI 설계 시), Localization(다국어 결정 시), Addressables(원격 배포 결정 시) |
| 그래픽·연출 단계 (T4) | Sprite Atlas, Shader Graph, 2D Animation, PSD Importer·Aseprite, Particle System, Timeline, 외부 트윈 라이브러리 |
| 후속 기획 범위 (DEFER) | 가변 노드·분기 맵(F114 후속), NEU 클래스 구성 |
| 도입 불필요 (T5) | 레거시 Input Manager, Visual Scripting, Sprite Shape, Tilemap(+Extras), 2D Tooling, Burst·Collections·Mathematics 직접 사용 |

---

## 10. 확인하지 못한 항목

| 항목 | 이유 |
|---|---|
| 각 패키지 버전과 Unity 6000.3.29f1의 공식 호환·지원 상태 | 외부 문서를 조회하지 않음. lock 해석 정상과 패키지 캐시 존재만 확인 |
| Unity 에디터에서의 컴파일 상태·콘솔 경고 | Unity를 실행하지 않음 (사용자가 이전에 Unity 화면 제어를 허용하지 않음) |
| 테스트 실제 통과 여부·케이스 수 | 실행 금지. 정적 문자열 집계만 함 |
| 미사용으로 본 패키지의 씬·에셋 내부 참조 | `.cs`와 에셋 확장자 기준 검색. 씬 YAML 내부 참조는 전수 확인하지 않음 (빌드 씬은 `SampleScene` 1개, 365줄) |
| `apiCompatibilityLevel: 6`의 정확한 의미 | Unity 내부 열거형 값. 문서 대조 안 함 |
| 액션 큐·트리거 버스의 신규 즉시 공격 구조 적합성 | 코드 상세 분석은 세부 설계·기술 설계 범위 |
| 기존 테스트 중 신규 규칙과 충돌하는 범위 | 세부 설계 후 집계 가능 |
| Windows 외 플랫폼 배포 | 빌드 처리가 Windows만 다룬다. 다른 플랫폼 계획은 기획에 없음 |

---

## 11. 판정

**CONDITIONAL PASS**

| 근거 | 내용 |
|---|---|
| 통과 | 지시문에 알려진 환경(Unity 6000.3.29f1, C# 9, .NET 8, NUnit, uGUI, Core 비의존)을 파일로 모두 확인했다. 신규 기획을 위해 **새로 설치해야 하는 필수 패키지는 없다**. 현재 기술 묶음(Core C# + .NET 테스트 + uGUI + Input System + URP 2D)으로 확정 기획을 구현할 수 있다 |
| 조건 | 세부 설계의 구조 전제가 되는 기술 선택 2건(T2-01 UI 프레임워크, T2-03 런타임 데이터 원천)을 사용자가 정해야 한다. 나머지 T2-02·T2-04~T2-07은 해당 설계·개발 착수 전까지 정하면 된다 |
| 차이 발견 | "Excel → JSON → ScriptableObject"는 실제로는 "Excel → JSON → Core 직접 로드"이고 SO는 런타임에서 쓰이지 않는다 (R-05) |
| 세부 설계 착수 가능 여부 | T2-01·T2-03 결정(또는 권고안 승인) 후 착수 가능. 착수는 사용자·PM 지시를 기다린다 |
