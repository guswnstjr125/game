# 다크 레기온 — Save / Load 상세

> **문서 역할**: DTO 직렬화, 저장 시점, 파일 레이아웃
> **참조 문서**: 05_기술_아키텍처 §9·§21, 06_전투_코어_상세설계 §17

---

## 1. 원칙

```
Runtime → DTO → JSON → 파일
Runtime 직접 직렬화 금지
```

---

## 2. SaveData

```csharp
[Serializable]
public class SaveData
{
    public int SaveVersion = 1;  // v1: 2층 런, v2: 5층 런. 지원 범위 밖의 런은 D-59 처리
    public string RunId;        // 새 런마다 고유한 ID
    public bool TutorialEnabled;
    public bool TutorialCompleted;
    public RunSavePhase Phase;  // Map, BattleEntry, RewardPending, RestPending, SettlementPending
    public RewardPendingDTO Reward;
    public RestPendingDTO Rest;
    public SettlementPendingDTO Settlement;
    public PlayerSaveDTO Player;
    public List<CardSaveDTO> Deck;  // RunState.Deck의 순서 그대로
    public int NextCardInstanceId; // 새 카드에만 발급. 저장·재개 후 재사용 금지
    public MapSaveDTO Map;
    public List<RelicSaveDTO> Relics;
    public long RngSeed;
    public string StartClass;    // NEC/ELE/BEA/HOL/NEU — 카드 해금(D-07·D-17)·시작 유물(D-06) 기준
    public int Floor;
    public int StageIndex;
    public int Gold;
    public int StartCrystal;      // v2 첫 노드의 유물 적용 전 값, 누락 시 3
    public RunMetaProgressDTO MetaProgress; // v2 런 집계
    public int FusionCharge;     // 0~3, 층 이동 시 유지 (01 D-03)
    public bool FreeFusionUsed;  // 융합 성소 축복 수락 이력 (D-62·D-87)
    public bool FreeFusionPending; // 축복 수락 후 다음 전투 종료까지 유지하는 전투 진입용 권리 (D-62·D-87)
    public List<string> Consumables; // 소모품 ID, 최대 3 (`25` §3, D-62)
    public int ShopRemovalsUsed;     // 런 카드 제거 횟수, 최대 2 (`24` §3)
    public ShopVisitDTO Shop;        // 현재 상점의 진열·구매 슬롯·새로고침 상태
}
```

`Phase`에 따라 대기 필드는 하나만 채운다. `RewardPendingDTO`는 노드 ID, 보상 출처, 후보 ID의 순서, 선택 단계·항목 번호(카드 건너뛰기 포함), 미적용 비용·효과를 기록한다. `SettlementPendingDTO`는 승리·패배·포기, 도달 위치, 클리어한 층, 지급 내역과 업적 판정에 쓰는 런 집계를 기록한다. `SettlementReceiptDTO`는 해당 런의 결과와 실제 지급 내역·새 업적을 기록한다.

`RestPendingDTO`는 이미 적용한 회복 또는 강화 결과(노드 ID, 종류, HP 전후, 강화한 카드 개체 ID와 카드 ID)를 기록한다. 복구는 저장된 결과를 표시하고 효과를 재적용하지 않는다 (D-84).

영혼 감옥 강제 전투의 `BattleEntry`에는 확인된 이벤트 선택·결과 DTO를 함께 기록한다. 런 상태에는 이미 선택 대가와 효과가 적용되어 있으므로 전투 복구는 이를 다시 적용하지 않고 저장된 진입 상태에서 전투를 시작한다 (D-67).

### ShopVisitDTO

```csharp
public class ShopVisitDTO
{
    public List<int> PurchasedSlots;   // 산 칸 번호 (카드 0~4, 유물 5, 소모품 6)
    public int RefreshCount;           // 이번 방문 새로고침 횟수 (첫 1회 무료)
}
```

상점 구매·새로고침·제거는 할 때마다 런을 저장한다. 상점에서 껐다가 이어하면 저장된 진열 ID와 새로고침 횟수·구매한 슬롯을 복원한다 (`01` D-62).

### RelicSaveDTO

```csharp
public class RelicSaveDTO
{
    public string RelicId;
    public bool UsedThisRun;     // OncePerRun 유물(REL_FORBIDDEN_CANDLE, REL_RARE_001)
    public int Counter;          // 런 단위로 누적되는 유물 값. 해당 유물이 없으면 0
}
```

> 턴당 1회 제한(D-04·D-15)은 전투 중 상태라 저장하지 않는다. MVP는 전투 중 저장을 하지 않는다 (§3, `01` D-37).

### PlayerSaveDTO

```csharp
public class PlayerSaveDTO
{
    public int CurrentHp;
    public int MaxHp;
}
```

### 런 덱 카드 개체

```csharp
public class CardSaveDTO
{
    public int InstanceId;      // RunCard.InstanceId. 런 내 고유, 복구 후에도 동일
    public string CardId;        // CardData.Id
    public int UpgradeLevel;     // 0 = 기본, 1 = 강화 (`25` §2, `01` D-31)
    public bool FromFusion;      // 융합으로 만든 카드 (REL_BOSS_3F, `01` D-38)
}
```

런 덱의 카드 개체 ID는 전투에 들어갈 때 보존한다. 융합의 재료 두 카드와 결과를 개체 ID로 연결한다. 전투 승리 시 두 재료 개체를 제거하고 결과 개체를 `FromFusion=true`로 보상 대기 저장에 포함한다. 저장 전 종료하면 전투 진입 기록으로, 저장 후 종료하면 수정된 덱으로 복원한다. 전투 중 Exhaust는 런 덱 제거로 기록하지 않는다.

### MapSaveDTO

```csharp
public class MapSaveDTO
{
    public string CurrentNodeId;
    public List<string> VisitedNodeIds;
    public Dictionary<string, string> NodeEventIds; // 이벤트 노드 ID → 나온 이벤트 ID (`24` §2.9, `01` D-69)
    // 분기 맵 간선(Edges)은 Post-MVP (`01` D-11). MVP는 층당 9노드 단일 경로라 저장하지 않는다
}
```

### RunState 변환 및 호환성

| 런 상태 | 저장·복구 대응 |
|---|---|
| `RunId`, `RngSeed`, `StartClass`, `Floor`, `StageIndex`, `Gold`, `FusionCharge` | 같은 이름의 필드를 왕복한다. 노드 번호는 `StageIndex + 1`이다 (D-73). |
| `CurrentHp`, `MaxHp` | `Player`에 저장한다. 전투 Crystal은 전투 생성 시 초기화한다. |
| `Deck`, `NextCardInstanceId` | 카드 목록 순서와 각 개체 ID를 유지한다. `RunCard.Upgraded`는 `UpgradeLevel` 0·1로 왕복한다. 복구할 때 새 카드 ID를 발급하지 않는다. |
| `Relics` | 소유 유물 ID는 `RelicSaveDTO.RelicId`에 저장한다. 유물별 사용 여부와 카운터는 해당 DTO 필드로 왕복한다. |
| `VisitedNodeIds`, `NodeEventIds`, `CurrentNodeId` | `Map`에 저장한다. 현재 노드 ID는 층과 노드 인덱스에서 D-73 형식으로 계산한다. |
| `Stage1Build`, `LastFloor` | 런 저장 v1은 2층, v2는 5층으로 복원한다. v1을 v2로 변환하지 않는다 (D-59·D-66). |
| v2 확장 | 시작 Crystal, 시작 시 희귀도·유물 해금 스냅샷, 최후의 심판 사용 플래그, 런 통계를 저장한다. 구 v2에서 누락된 시작 Crystal은 3, 누락된 희귀도 플래그는 false, 유물 언락 스냅샷은 빈 목록, 런 집계는 초기 상태로 복원한다. 진행 중인 런을 현재 메타 값으로 다시 초기화하지 않는다. |
| 전투 전용 상태 | 턴·Wave·큐·전투 난수 커서·현재 전투 Crystal·전투 중 유닛 상태는 저장하지 않는다. 무료 융합권의 전투 내 사용 여부도 전투 진입 재시작 정책을 따른다. |

`Map`과 `BattleEntry`로 복구한 런은 진행 중 상태다. `RewardPending`은 저장된 후보·선택을 열고, 보상을 확정할 때 지급과 다음 상태를 함께 반영한다. 최종 보스의 전투 승리 후에도 `RewardPending`은 진행 중 런으로 복원한다. 최종 보상·노드 완료가 확정되면 `SettlementPending`으로 전환한다. `SettlementPending`은 저장된 종료 결과로 §4의 정산을 재개한다.

메타는 §5의 `meta.json`에서 별도로 읽고 쓴다. 런 파일에는 튜토리얼 복구에 필요한 `TutorialEnabled`와 `TutorialCompleted`를 기록한다 (D-67).

### MetaSaveDTO

```csharp
public class MetaSaveDTO
{
    public int SaveVersion = 1;  // 메타 v1. 구 v0은 기본값을 채워 읽고 지원하지 않는 버전은 거부(D-59)
    public List<string> UnlockedClasses;
    public List<string> PermanentUnlocks;  // 심연의 가마솥 — Post-MVP (`29` §8). MVP에서는 빈 목록
    public int MetaSoul;
    public int MetaSigil;
    public List<string> UnlockedCards;
    public List<string> UnlockedRelics;
    public Dictionary<string, bool> AchievementFlags;
    public string LastSettledRunId; // 단일 런 슬롯의 마지막 정산 ID
    public SettlementReceiptDTO LastSettlement; // 결과 화면에 표시할 확정 내역
    public bool TutorialDone;    // 1층 노드 1 희생 안내 전투 완료 여부 (`01` D-32)
    public MetaStatsDTO Stats;   // 언락 조건·업적 판정용 누적 기록 (`01` D-53, `41` §4.1). 2단계
}

public class MetaStatsDTO
{
    public int[] FloorClearCount;            // 길이 5, 층별 보스 처치 런 수
    public int TotalSacrifice;
    public int TotalFusion;
    public int TotalExecuteKill;
    public int TotalBurnDamage;
    public int TotalPoisonDamage;
    public Dictionary<string, int> ClassWins;
    public string LastClass;
}
```

> 메타 진행 상세: [26_메타_언락_설계.md](26_메타_언락_설계.md)

---

## 3. 전투 중 종료 (`01` D-37)

새 런은 첫 노드에 진입하기 전에 초기 덱·HP·골드·위치·런 시드와 `TutorialEnabled = !Meta.TutorialDone`을 저장한다. 각 전투 진입 직전에 해당 노드와 런 상태를 기록한다. 전투 중 종료 후에는 이 기록으로 노드를 처음부터 시작한다. 앱이 백그라운드로 전환되어도 진행 중인 전투 상태로 진입 기록을 덮어쓰지 않는다.

안내 전투의 승리 또는 전투 패배가 기록되면 `TutorialCompleted`를 같은 런 저장에 기록한다. 전투 종료 전 앱 종료나 명시적 런 포기는 완료로 보지 않는다. 런 저장이 성공한 다음 `meta.json`의 `TutorialDone`을 true로 저장한다. 복구 시에도 런에 완료가 기록되어 있으면 true를 반영한다. 이미 true면 그대로 유지한다.

노드 시드는 런 시드와 위치로 만든다. 전투는 노드 시드, 보상은 그 시드에서 파생한 보상 시드를 사용한다 (D-75, `06` §15).

```csharp
// SaveData.RngSeed, Floor, StageIndex에서 계산. 저장하지 않는다
int NodeSeed = unchecked((int)(RngSeed * 31 + Floor) * 31 + StageIndex);
```

### BattleSnapshotDTO (Post-MVP·디버그 전용)

아래 구조는 디버그 재현(`06` §17)과 Post-MVP 전투 중 저장용이다. MVP 빌드는 파일로 저장하지 않는다.

```csharp
public class BattleSnapshotDTO
{
    public int TurnCount;
    public long RngSeed;
    public List<UnitSnapshotDTO> Allies;
    public List<UnitSnapshotDTO> Enemies;
    public BattleDeckSnapshotDTO Deck;
    public List<string> MainQueueLog;   // 디버그
}

public class BattleDeckSnapshotDTO
{
    public List<CardSaveDTO> DrawPile;
    public List<CardSaveDTO> Hand;
    public List<CardSaveDTO> DiscardPile;
    public List<CardSaveDTO> ExhaustPile;
}
```

---

## 4. 저장·복구 상태 (D-67)

| 상태 | 확정 시점과 저장 내용 | 재시작 시 |
|---|---|---|
| 맵 | 새 런 생성 또는 노드 완료 시 런과 다음 위치 저장 | 저장된 맵을 연다 |
| 전투 진입 | 전투를 열기 전에 노드·진입 상태 저장. 이벤트 강제 전투는 선택 및 진입 전 효과까지 함께 저장 | 해당 전투를 같은 상태와 노드 시드로 처음부터 시작 |
| 보상 대기 | 전투 승리 후 반영한 런 상태, 노드 ID, 고정 후보와 현재 선택, 미지급 내역을 저장한 뒤 화면 표시 | 같은 보상 화면과 선택 상태 복구 |
| 휴식 대기 | 회복 또는 강화 확정 결과와 변경된 런 상태를 저장한 뒤 결과 화면 표시 (D-84) | 저장된 결과 화면을 열고 효과를 재적용하지 않으며, 계속에서 노드를 한 번 완료 |
| 이벤트·상점 | 이벤트 입장·선택 결과·강제 전투 진입을 해당 단계로 저장한다. 상점은 진열과 구매·새로고침·제거를 Map에 저장한다 | 같은 이벤트 단계, 강제 전투 진입, 또는 이미 확정된 상점 상태를 연다 |
| 정산 대기 | 최종 보상 확정, 패배 또는 포기 시 결과와 층별 지급 내역·통계·업적 판정 입력을 저장 | 런 ID로 정산을 재개하고 결과 화면을 복구 |

- 골드·자동 유물·선택 유물·카드의 지급은 보상 화면의 마지막 확인에서 확정한다. 카드 건너뛰기도 선택으로 저장한다. 지급과 다음 위치 또는 정산 대기를 같은 런 파일 교체로 확정한다. 화면에서 같은 확인 입력이 다시 와도 보상 대기 상태가 이미 끝났으면 처리하지 않는다.
- 이벤트에서 선택 보상이 이어지면 이벤트 선택·추첨 결과·후보와 아직 적용할 비용 및 효과를 보상 대기 상태에 저장한다. 마지막 확인에서 비용·효과·보상·노드 진행을 함께 확정한다. 강제 전투로 이어지는 비용·효과는 해당 전투의 진입 기록에 포함한다. HP가 0 이하가 되는 이벤트는 D-51에 따라 패배 정산으로 전환한다.
- 정산은 먼저 정산 대기 상태를 저장한다. `LastSettledRunId`가 현재 ID와 다르면 D-37의 층별 화폐와 적용 단계의 업적·누적 통계를 반영하고 같은 메타 파일 교체로 해당 ID를 기록한다. ID가 같으면 저장된 결과 화면만 복구한다. 결과 표시용 지급·업적 내역도 정산 ID와 함께 메타에 저장한다.
- 정산 중에는 새 런을 시작할 수 없다. 결과 화면에서 타이틀로 돌아갈 때 런 파일을 삭제한다. 삭제 실패 시 새 런 시작을 열지 않고 정리 재시도를 제공한다. 단일 런 슬롯이므로 최근 정산 ID 한 개를 유지한다.

---

## 5. 파일 구조와 쓰기 실패

```
/SaveData/
  save_slot_0.json   # 진행 중인 런 또는 정산 대기
  meta.json         # 메타와 마지막 정산 기록
```

각 파일은 같은 디렉터리의 임시 파일에 완전한 내용을 쓴 뒤 닫고, 한 번의 파일 교체로 확정한다. 교체 실패 시 이전 정상 파일을 유지하고 현재 화면에서 재시도를 제공한다. 저장이 성공한 뒤 화면을 전환한다. 앱 시작 시 확정 파일만 사용하고 남은 임시 파일을 정리한다. `File.Replace`에 백업 경로를 주지 않으며 별도 백업 복원은 구현되어 있지 않다. 런과 메타에 걸친 정산은 §4의 순서와 런 ID로 복구한다.

타이틀에서 진행 중 슬롯을 교체할 때는 [기존 런 포기] 확인을 받는다 (D-85). 취소하면 기존 슬롯을 유지한다. 확인하면 새 런의 초기 맵 상태를 같은 파일 교체 절차로 저장하고 성공한 뒤 맵에 진입한다. 교체 실패 시 기존 슬롯을 보존한다. 이전 런의 정산이나 메타 지급은 실행하지 않는다.

### 읽기·실패 경계

- JSON 역직렬화와 런 복원은 타입·필수 필드, 지원 버전, 층·노드 정합성, HP, 카드 개체 ID 중복과 다음 ID, 주요 자원 범위를 검사한다. 비어 있지 않은 카드·유물 ID를 콘텐츠 정본과 모두 대조하는 단계는 없다.
- 지원하지 않는 런 버전은 현재 슬롯을 삭제한 뒤 오류로 알린다(D-59). 손상 JSON·필드 오류는 읽기나 복원에서 실패하며 자동 복원하지 않는다. 지원하지 않는 메타 버전은 읽기를 거절하며 저장본을 덮어쓰지 않는다.
- 체크포인트 확정은 기존 저장이 예상 체크포인트와 일치할 때만 교체한다. 보상·상점 등은 복원본을 변경한 뒤 교체한다. 전투 종료나 휴식 효과가 이미 메모리에 적용된 경우에는 결과를 유지하고 실패한 저장 동작을 재시도한다. 정산 뒤 런 파일 삭제가 실패하면 결과를 유지하고 삭제만 다시 시도한다.
- 큐 비상 중단은 현재 패배 정산 경로를 사용한다. 오류 이전 전투 진입 저장의 보존이나 오류 사유의 DTO 저장은 구현되지 않았다. 오류 분류는 FIX-05를 따른다.

### 구 v2의 StartCrystal (FIX-07)

v2 도입 커밋 `cf3c880a`부터 정상 클래스 생성은 기본 3을 저장하고 성배는 별도로 +1을 적용한다. 호환성 검사는 모든 클래스에서 4도 허용한다. F1-N1 첫 턴에 성배를 함께 보유하면 코드상 5가 가능하다. 기존 정상 생성 경로에서 저장값 4가 생겼다는 근거가 없고 버전·클래스·유물은 기록 출처를 식별하지 못한다. 그래서 3과 4를 모두 허용하고 일괄 변환하지 않는다(D-91 5A).


### 비상 중단 및 저장 진입 후속 계약 (D-91)

FIX-05 비상 중단은 전투 진입 체크포인트에서 재진입할 수 있는 오류 상태다. 저장 쓰기와 메타 정산을 수행하지 않는다. 타이틀 복귀에도 정산하지 않으며 같은 세션의 반복 중단에는 자동 재시도를 적용하지 않는다. 정상 패배는 기존 정산 경로를 유지한다.

FIX-12는 카드·저주·유물 ID를 슬롯 활성화 전에 카탈로그에서 확인하며 미등록 ID가 있으면 진입을 차단하고 원본을 보존한다. 기존 StartCrystal 3·4 모두 허용하며 일괄 변환하지 않는다. 단일 작성자 지원 범위와 저장 스키마를 유지한다.

---

*문서 목록: [00_문서_인덱스.md](00_문서_인덱스.md)*
