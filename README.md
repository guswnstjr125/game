# DarkLegion

지옥에 떨어진 죄인이 괴물 군단을 지휘하는 2D 로그라이트 덱빌딩 게임이다. 플레이어는 직접 공격하지 않는다. 카드를 내고 몬스터를 소환한 뒤, 희생과 융합으로 전투를 운영한다.

## 프로젝트 소개

| 항목 | 내용 |
|---|---|
| 프로젝트명 | DarkLegion (다크 레기온) |
| 장르 | 2D 로그라이트 덱빌딩, 다크 판타지 |
| 플랫폼 | PC, 1920×1080 (`01` D-39) |
| 개발 | 1인 인디, MVP 5층 |

세계관은 [29_게임_기획.md](docs/design/29_게임_기획.md)가 정본이다. 플레이어 클래스는 원래 영웅이었다. 악마의 타락을 막으려 금기를 썼고, 죄인이 되어 지옥으로 떨어졌다. 지옥에서 살아남으려면 괴물 군단을 지휘해야 한다. 한 판의 목표는 5개 층을 통과하는 것이다. 엔딩은 지옥 탈출, 현실 붕괴 직전, 지옥 군단의 군주가 되는 구조로 잡혀 있다.

슬레이 더 스파이어처럼 카드를 고르고 덱을 키우지만, 전투의 중심은 손패 공격이 아니라 소환·희생·융합이다. 몬스터는 카드를 통해서만 필드에 나온다.

## 핵심 게임 시스템

아래 구분은 최신 `main`의 코드와 [DEV-10~12 개발 검토](docs/DEV-10-12.md)를 기준으로 했다. 설계 문서 [02_개발_로드맵.md](docs/design/02_개발_로드맵.md) §2의 구현 표는 2026-11-23 스냅샷이라, 그 표의 "미구현"을 현재 `main` 상태로 읽으면 안 된다.

| 시스템 | main 기준 |
|---|---|
| 카드 기반 전투 | 구현되어 있다. 손패에서 몬스터·스킬·액션 카드를 낸다. |
| 몬스터 소환 | 구현되어 있다. 몬스터 카드가 아군 슬롯에 유닛을 만든다. |
| 전열·중열·후열 | 구현되어 있다. 아군 3칸이다. 적 필드는 같은 3칸에 Extra 2칸이 있다. |
| Crystal | 구현되어 있다. 소환과 융합의 자원이다. |
| 몬스터 희생 | 구현되어 있다. 필드 몬스터를 희생해 Crystal을 얻는다. |
| 카드 융합 | 구현되어 있다. 같은 레벨 몬스터를 합쳐 상위 결과를 만든다. |
| 유물·상태이상 | 구현되어 있다. 유물 20종, 상태이상 8종 데이터가 연결되어 있다. |
| 적 AI·보스 페이즈 | 구현되어 있다. 적은 의도를 보여주고 행동한다. 보스는 층마다 페이즈가 있다. 4층 처형 오라는 `01` D-88-A/B와 같다. 별도 Execute 행동을 연결하지 않고, 해당 보스 공격으로 HP가 줄어 생존한 플레이어 본체와 소환 몬스터를 25%로 판정한다. 지속은 보스 행동 여부와 관계없이 턴 종료에 줄어든다. |
| 런 진행·보상 | 구현되어 있다. 5층, 층당 9노드, 단일 경로다. 전투 보상과 층 전환이 있다. |
| 이벤트·휴식·상점 | 구현되어 있다. 3층에는 이벤트 또는 융합 성소가 온다. |
| 메타 성장·해금 | 구현되어 있다. 런 밖에서 영혼과 인장으로 클래스와 풀을 연다. |
| 저장·이어하기 | 구현되어 있다. 런은 `save_slot_0.json`, 메타는 `meta.json`이다. |

전 카드와 전 보스 패턴의 수동 확인은 자동 테스트와 별개로 남아 있다. 과거 기준 빌드 QA 40/45는 [DEV-10-12](docs/DEV-10-12.md)의 기록이고, [45노드 QA 목록](docs/QA_45노드.md)의 체크박스는 아직 완료 표시가 아니다. 커밋된 Windows 플레이어 이어하기 성공 로그는 없다. [DEV-13](docs/DEV-13.md)은 독립 실행형 타이틀·첫 전투·재실행 이어하기를 NOT_TESTED로 두고, [DEV-15](docs/DEV-15.md)는 그 확인을 다음 작업으로 넘겼다. PR #120 본문의 F1-N1 이어하기 서술은 저장소에 남은 검증 로그가 없어 완료로 올리지 않는다.

## 콘텐츠 규모

수치는 이 저장소의 `DarkLegion/DesignData` JSON에서 세었다. 각 파일의 `source`가 정본 Excel과 시트다. 진행 중인 설계 브랜치의 수정은 포함하지 않았다.

| 항목 | 수량 | 확인 |
|---|---|---|
| 층 | 5 | [01](docs/design/01_MVP_설계_동결_선언.md) §1, [03](docs/design/03_MVP_전층_스펙.md). 층당 9노드 |
| 노드 | 45 | 5층 × 9노드, 단일 경로 (`01` D-11) |
| 플레이 클래스 | 4 | 네크로맨서, 정령, 야수, 신성. 무속성(NEU)은 아래 절 |
| 카드 | 98 | `Cards_Master.json`. 몬스터 62, 스킬 18, 액션 18 |
| 드롭 카드 | 92 | 융합 전용 6장을 뺀 수 |
| 융합 전용 카드 | 6 | `Cards_FloorUnlock.json`에서 일반·정예·보스 드롭이 모두 꺼진 카드 |
| 몬스터 | 97 | `Monsters_Master.json` |
| 카드가 있는 몬스터 | 62 | MVP에서 쓰는 수량 (`01` D-33) |
| 카드가 없는 몬스터 | 35 | Post-MVP (`01` D-33). 바이블에는 남아 있다 |
| 유물 | 20 | `Relics_MVP.json` |
| 이벤트 | 8 | `Events_MVP.json`의 이벤트 ID. 선택지 행은 24 |
| 저주 카드 | 5 | `Curse_Cards.json` |
| 적 | 28 | `Enemies_Master.json`. 보스 5종은 `Boss_List.json` |
| 상태이상 | 8 | `Status_Master.json` |

## 클래스

화면 명칭은 `ClassSelectScreenSession`과 [18_클래스_시작덱_설계.md](docs/design/18_클래스_시작덱_설계.md), 테마는 [29_게임_기획.md](docs/design/29_게임_기획.md)를 따른다. 시작 스탯은 `Player_Stats.json`이다.

| 코드 | 이름 | 플레이 |
|---|---|---|
| NEC | 네크로맨서 | 희생, 사망 트리거, 언데드. 시작 HP 80, Crystal 3. 처음부터 고를 수 있다. |
| ELE | 정령 | 화상 중첩, 점화, 폭발. 런 기본 Crystal 3, 성배 적용 후 가용 4. `Player_Stats`의 4는 적용 후 값이다. |
| BEA | 야수 | 연속 공격, 광폭화, 약화·취약 연계. 시작 HP 80, Crystal 3. |
| HOL | 신성 | 처형, 보호막, 정화, 생존. 시작 HP 85. |

정령은 영혼 80이면 열 수 있다. 야수는 2층 1회 클리어와 영혼 120, 신성은 3층 1회 클리어와 영혼 150이다. 비용과 조건의 정본은 [26_메타_언락_설계.md](docs/design/26_메타_언락_설계.md)다.

NEU(무속성)는 위 4종과 다른 역할이다. Crystal, 덱 순환, 융합 보조 카드를 담당하고, 다른 클래스의 시작 덱에도 무속성 카드가 들어 간다. 시작 클래스로 쓰려면 4층을 한 번 클리어한 뒤 영혼 150으로 `UNL_CLASS_NEU`를 연다 (`01` D-12). 시작 골드는 40이다.

## 기술 스택

실제 프로젝트에 있는 것만 적었다.

| 영역 | 사용 |
|---|---|
| 엔진 | Unity 6000.3.29f1, 2D URP, uGUI. 버전은 `DarkLegion/ProjectSettings/ProjectVersion.txt` |
| 언어 | C# 9. `tools/dotnet/DarkLegion.Core.Tests`의 `LangVersion`이 9.0 |
| 전투 코어 | `DarkLegion.Core`. `noEngineReferences`라 Unity 없이 컴파일된다 |
| 콘텐츠 | ScriptableObject. 정의는 `Scripts/Data`, 생성물은 `Assets/_Project/Data/Generated` |
| 데이터 파이프라인 | Excel → JSON → ScriptableObject. [38_데이터_임포트_매핑.md](docs/design/38_데이터_임포트_매핑.md) |
| 전투 실행 | TriggerBus와 액션 큐(Main, Trigger, Death) |
| 저장 | JSON 파일 저장 |
| 자동 테스트 | .NET 8, NUnit. Unity EditMode / PlayMode 테스트 어셈블리 |
| CI | GitHub Actions `.github/workflows/checks.yml`. 설계 검사와 `dotnet test` |
| 시뮬레이터 | `tools/dotnet/DarkLegion.Sim`. 헤드리스 런. 설계는 [45](docs/design/45_전체_런_시뮬레이터_설계.md) |

Unity Test Runner는 CI에 들어가 있지 않다.

## 프로젝트 구조

```
.
├── DarkLegion/                          Unity 프로젝트
│   ├── Assets/
│   │   ├── Scenes/SampleScene.unity     빌드에 등록된 진입 씬
│   │   └── _Project/
│   │       ├── Data/Generated/          임포트된 ScriptableObject
│   │       ├── Scripts/
│   │       │   ├── Core/                전투·런·저장 코어
│   │       │   ├── Data/                ScriptableObject 정의
│   │       │   ├── UI/                  전투·맵·이벤트·휴식·상점 화면
│   │       │   └── Editor/              Excel JSON 임포터
│   │       └── Tests/
│   │           ├── EditMode/
│   │           └── PlayMode/
│   ├── DesignData/                      정본 Excel에서 내보낸 JSON 32개
│   ├── Packages/
│   └── ProjectSettings/
├── docs/
│   └── design/                          설계 정본. 안내는 docs/design/README.md
├── tools/
│   ├── check_design.py                  설계 정합 검사
│   ├── build_ops_xlsx.py                운영 Excel 재생성
│   ├── build_master_xlsx.py             리뷰용 통합 Excel 재생성
│   ├── export_game_data.py              Excel → JSON
│   └── dotnet/
│       ├── DarkLegion.Core.Tests/       Unity 없는 코어 테스트
│       └── DarkLegion.Sim/              전체 런 시뮬레이터
└── .github/workflows/checks.yml
```

## 실행 및 검증

저장소 루트에서 실행한다. Python 도구는 `openpyxl`이 필요하다. .NET 도구는 .NET 8 SDK가 필요하다.

### 저장소

```bash
git clone https://github.com/guswnstjr125/game.git
cd game
```

### Unity에서 열기

Unity Hub에서 에디터 `6000.3.29f1`로 `DarkLegion/`을 연다. 절차는 [DarkLegion/README.md](DarkLegion/README.md)에 있다.

### 게임 실행

빌드 씬은 `DarkLegion/Assets/Scenes/SampleScene.unity` 하나다. 에디터에서 이 씬을 열고 Play한다. 타이틀에서 클래스 선택으로 들어간다.

Windows 플레이어 빌드는 Unity `6000.3.29f1`에서 Windows x64로 만든다. 빌드가 `DesignData` JSON을 실행 파일 옆에 복사한다. 절차는 [DEV-15](docs/DEV-15.md)에 있다. 이 저장소의 CI는 플레이어 빌드를 돌리지 않는다.

### .NET 테스트

```bash
dotnet test tools/dotnet/DarkLegion.Core.Tests
```

경고도 오류다. Core가 `UnityEngine`을 참조하면 이 프로젝트가 실패한다.

### Unity EditMode / PlayMode

에디터에서는 Window → General → Test Runner에서 EditMode와 PlayMode를 실행한다.

명령줄 예는 [32_MVP_검증_시나리오_매트릭스.md](docs/design/32_MVP_검증_시나리오_매트릭스.md) §11.4다.

```bash
Unity -batchmode -projectPath DarkLegion -runTests -testPlatform EditMode -testResults TestResults/editmode.xml
Unity -batchmode -projectPath DarkLegion -runTests -testPlatform PlayMode -testResults TestResults/playmode.xml
```

`Unity`는 설치한 `6000.3.29f1` 에디터 실행 파일이다. `TestResults/`는 커밋하지 않는다.

### 설계 데이터 검사

```bash
python3 tools/check_design.py
python3 tools/build_ops_xlsx.py --check
python3 tools/build_master_xlsx.py --check
python3 tools/export_game_data.py --check
```

CI도 PR과 `main` 푸시마다 같은 검사와 `dotnet test`를 실행한다.

### 전체 런 시뮬레이터

출력 경로는 필수다. 이미 있으면 덮어쓴다. QA 저장과 사용자 저장 경로는 거부한다.

```bash
dotnet run --project tools/dotnet/DarkLegion.Sim -- --class NEC --seed 2026 --scope battle --output sim-report.json
```

`--class`는 `NEC`, `ELE`, `BEA`, `HOL`, `ALL`이다. `--scope floor --max-floor 5`면 해당 층까지 진행한다. 도움말은 `--help`다.

## 개발 현황

진행률 숫자는 적지 않는다.

### 구현되어 있는 것

- Unity 프로젝트, Unity 독립 전투 코어, 액션 큐, TriggerBus
- 카드, 소환, 희생, 융합, 슬롯, Crystal, 상태이상
- 적 AI와 보스 페이즈. 4층 처형 오라는 D-88-A/B 구현을 유지한다
- 4개 클래스의 시작 덱과 클래스 선택, 메타 해금
- 5층 45노드 런, 보상, 이벤트, 휴식, 상점, 성소, 유물, 소모품, 저주
- JSON 저장과 이어하기, 타이틀이 연결된 기본 씬
- Excel → JSON → ScriptableObject 임포트
- .NET 테스트, Unity EditMode / PlayMode 테스트, 헤드리스 시뮬레이터
- 설계 검사 CI

### 지금 확인 중인 것

- 설계 정합. 확정본은 병합된 `01` §7이다. 아직 병합되지 않은 설계 브랜치의 수정은 `main`의 구현 완료가 아니다.
- 확정 설계와 구현의 차이. 4층 처형 오라는 D-88-A/B로 확정됐고 DESIGN-02 구현과 같다. 테스트 명칭 정리는 구현 후속이다. 승인된 FIX 17건은 아직 구현 전이다.
- 데이터와 밸런스 검증. 시뮬레이터는 돌릴 수 있고, 공식 판정은 D-92 구현·검증 전이다.
- 전체 런 QA. 과거 40/45 기록과 현재 [QA_45노드.md](docs/QA_45노드.md) 체크리스트의 미완료를 구분한다. Windows 플레이어 이어하기의 커밋된 성공 로그는 없다.

### 이후 작업

- 전투 피드백과 연출
- UI 마감
- 아트
- 사운드와 음악
- 최종 밸런스
- 출시 준비. 플레이어 빌드 재현과 배포 확인이 포함된다

분기 맵, 보물·미믹 노드, 카드 없는 몬스터 35종은 Post-MVP다 (`01` §2, D-33).

## 문서

| 문서 | 경로 |
|---|---|
| 설계 문서 안내 | [docs/design/README.md](docs/design/README.md) |
| 설계 문서 인덱스 | [docs/design/00_문서_인덱스.md](docs/design/00_문서_인덱스.md) |
| MVP 확정 설계 | [docs/design/01_MVP_설계_동결_선언.md](docs/design/01_MVP_설계_동결_선언.md) |
| 개발 로드맵 | [docs/design/02_개발_로드맵.md](docs/design/02_개발_로드맵.md) |
| 기술 아키텍처 | [docs/design/05_기술_아키텍처.md](docs/design/05_기술_아키텍처.md) |
| 데이터 임포트 매핑 | [docs/design/38_데이터_임포트_매핑.md](docs/design/38_데이터_임포트_매핑.md) |
| 검증 시나리오 | [docs/design/32_MVP_검증_시나리오_매트릭스.md](docs/design/32_MVP_검증_시나리오_매트릭스.md) |
| 전체 런 시뮬레이터 설계 | [docs/design/45_전체_런_시뮬레이터_설계.md](docs/design/45_전체_런_시뮬레이터_설계.md) |
| Unity 프로젝트를 여는 법 | [DarkLegion/README.md](DarkLegion/README.md) |

규칙이 문서끼리 다르면 [01_MVP_설계_동결_선언.md](docs/design/01_MVP_설계_동결_선언.md) §7 결정 로그가 이긴다. 작업 절차는 [AGENTS.md](AGENTS.md)와 [docs/design/33_개발_핸드오프_운영_가이드.md](docs/design/33_개발_핸드오프_운영_가이드.md)에 있다.
