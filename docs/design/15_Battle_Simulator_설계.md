# 다크 레기온 — Battle Simulator 설계

> **문서 역할**: Headless 전투 시뮬레이션, 밸런스 탐지, JSON 리포트
> **참조 문서**: 16_밸런스_규칙.md §8, 06_전투_코어_상세설계.md, 17_카드_데이터베이스.md §7

---

## 1. 구조

```
BattleSimulator
 ├─ BattleRunner
 ├─ AIController (Greedy / Random)
 ├─ ResultCollector
 └─ BalanceAnalyzer
```

---

## 2. BattleRunner

- `BattleManager`를 **Headless** 실행 (Presentation 비활성)
- `BattleRandom` 시드 고정 → 재현 가능
- 기본 **1000회** 반복 / 덱·적 ID per run
- 한도: MaxQueue 500, MaxTrigger 32 (06_전투_코어_상세설계.md)

```csharp
public class BattleRunner
{
    public BattleResult RunSingle(int seed, DeckDefinition deck, EncounterDefinition enc);
    public List<BattleResult> RunBatch(int iterations, int baseSeed);
}
```

---

## 3. AIController (플레이어)

| 타입 | 용도 |
|------|------|
| GreedyAI | 턴당 PP/Crystal 효율 최대 카드 |
| RandomAI | 하한선·분산 테스트 |

우선순위: 생존(HP<30% Shield) → 킬 가능 → Lv3 소환 → 희생(+Crystal) → 기본 공격 카드

공식 기준 `RULE-GREEDY-v4`(D-99·D-100)는 D-96의 전투 계약을 승계하여 희생을 "얻을 Crystal로 지금 못 내는 손패 카드를 실제로 낼 수 있을 때"로 제한한다. 세부 조건은 `45` §4다.

---

## 4. ResultCollector

| 필드 | 설명 |
|------|------|
| win_rate | 승률 |
| avg_turns | 평균 턴 |
| avg_remaining_hp | 승리 시 잔 HP |
| card_usage | 카드별 사용·기여 피해 |
| sacrifice_count / fusion_count | 경제 지표 |
| status_damage | Burn/Poison 총량 |
| death_causes | 사망 원인 분포 |

---

## 5. BalanceAnalyzer 탐지

| 플래그 | 조건 |
|--------|------|
| OTK | 승리 & turn <= 1 |
| INFINITE_LOOP | Queue 한도 초과 |
| INFINITE_DRAW | 덱+Discard 순환 3회 초과 |
| OVERPOWERED_CARD | 사용률 > 80% |
| FAST_KILL_META | avg_turn < 2 |
| STALEMATE | avg_turn > 10 |
| RUN_CLEAR_LOW / HIGH | 런 클리어율 < 30% or > 45% (1차 Go/No-Go, `01` D-04) |
| BATTLE_WIN_LOW | 전투 승률 일반 < 75% / 엘리트 < 60% / 보스 < 45% (참고치, `16` §8) |
| HP_LOSS_HIGH | 전투당 평균 PlayerHP 손실 > 일반 4 / 엘리트 10 / 보스 15 (`01` D-14) |

---

## 6. JSON 출력

```json
{
  "deck_id": "NEC_TEST_001",
  "enemy_id": "ENE_1F_BOS_001",
  "iterations": 1000,
  "win_rate": 0.52,
  "avg_turns": 5.3,
  "avg_remaining_hp": 14.2,
  "otk_detected": false,
  "infinite_loop_detected": false,
  "overpowered_cards": [],
  "balance_flags": []
}
```

---

## 7. 우선 검증 덱 (17_카드_데이터베이스.md §7)

- ELE_MON_011, BEA 광폭한 곰, HOL 발키리, NEC 죽음의 소용돌이

---


---

## 밸런스 목표 (A1 / D-04)

| 항목 | 기준 |
|---|---|
| 런 클리어율 | 30~45% |
| HP 손실 일반/엘리트/보스 | 2~4 / 6~10 / 10~15 (D-14) |
| 전투당 승률 | 참고치만 사용, 독립곱으로 런 추정 금지 |

정본: `16_밸런스_규칙.md` §8 · `01_MVP_설계_동결_선언.md` §7 D-04·D-14

## 8. 전체 런 시뮬레이터와의 경계 (J77)

이 문서의 `BattleRunner`는 단일 덱·Encounter의 전투 실행 설계다. 5층 전체 런의 클리어율은 전투 승률을 곱하지 않고 `45_전체_런_시뮬레이터_설계.md`의 런 조정기로 실제 맵·보상·이벤트·휴식·상점·융합·정산을 진행해 측정한다 (D-04·D-86, `32` BAL-02). 전체 런 기준 봇은 D-86의 규칙 기반 우선순위 정책이며, M0·M1·M2 측정과 M2 클래스 비교 및 셀당 초기 1,000런을 적용한다. 전투 기준 우선순위는 이 문서 §3 GreedyAI 규칙을 사용한다. 현재 실행기의 기본 정책과 D-86 기준선의 차이 및 검증 범위는 `45` §8~§9에 기록한다.

공식 전투 HP 손실은 D-94를 따른다. 시작 효과 직전 HP와 정상 종료 효과 직후 HP의 차이를 0 이상으로 기록한다. 정상 승리·패배를 포함하고 미완료 전투는 제외한다. 전투 중 실제 피해와 회복은 별도 지표다. 전투 후 회복은 제외하며 여러 웨이브는 한 건으로 집계한다.


---

*문서 목록: [00_문서_인덱스.md](00_문서_인덱스.md)*
