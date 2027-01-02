# RD-18 부록. 콘텐츠 ID 등록표

> 2026-12-05 · A1~A12, P1~P4, NB1, NBP1~4, COST1 반영. RD-18 설계 완료. 피의 제단 ① 비용 8은 이벤트 본문이며 새 ID가 아니다.
> 2026-12-12 · IMP-033B A-03 사용자 승인: §7에 기본 난이도 `DIFF.NORMAL`을 등록했다.
> 2026-12-12 · IMP-043A BLOCKED 해소 사용자 A안 승인(A-03~A-05): §5.1에 공식 유물 12종 `EffectDef` ID(`EFF.RELIC.N01`~`B04`), `kind`/`applicationMode` 및 보스 층별 자격(`eligibleFloors`)을 등록했다.
> **BALANCE-REVISION-01 개정 (`UD-01 A`·`UD-02 A`·`UD-03 B`·`UD-04 A`):** §2 아군 9종(11필드), §3 적 20종(39필드), §4 보스 편성 3개(`ENC.F3~F5.B1`), §5·§5.1 시작 유물 4종(`RD17-S01~S04`, `EFF.RELIC.S01~S04`, `PD-REV-01 A` 정식 확정)을 IMP-109(#424)에서 공식 Excel·JSON·검증기에 반영했다(등록표 589 ID).
> **IMP-064 EXEC-03 BAL-01 (2027-01-02, 사용자 승인):** §3 `RD16-L3` HP 22, `RD16-N32` HP 18, `RD16-N33` HP 13. ID 수량은 바꾸지 않았다.
> **IMP-064 EXEC-03 BAL-02 (2027-01-02, 사용자 승인):** §1 `RD15_C_NEC_SK08`·`RD15_C_ELE_SK05`·`RD15_C_HOL_SK03` 비용 1. `RD15_C_G02` 비용 2 유지. ID 수량은 바꾸지 않았다.

이 표의 ID는 정의 식별자다. 배열 순서나 표시 이름이 아니다.

레거시 `NEC_MON_*`, `REL_*`는 재사용하지 않는다. 이미 승인된 설계 코드 `RD15_C_G*`, `RD15_M_G*`, `CUR_001`~`CUR_005`, `RD16-*`는 유지한다.

보류 코드 `RD15_C_G20`, `RD15_C_G21`, `RD15_C_G24`는 카드가 아니다.

카드 192종(함정 10종 포함, §1.1). 몬스터 정의 100종. 적 25종. 편성 25종. 유물 16종(시작 유물 4종 + 공용 12종 §5·§5.1, `PD-REV-01 A` 확정, IMP-109/#424 공식 카탈로그 반영). 노드 버프 3종. 노드 버프 풀 1종. 칸 템플릿 45개.
카드·몬스터 ID 중복 0건. 노드 버프는 카드·유물·상태 수량에 넣지 않는다.

카드 구분: Monster 90, Skill 97(함정 10 포함), Curse 5.

## 1. 카드 182종

| 정식 ID | 이름 | 클래스 | 구분 | 비용 | 참조 | 획득 풀 | 근거 |
|---|---|---|---|---:|---|---|---|
| `RD15_C_NEC_SM01` | 해골 병사 | NEC | Monster | 1 | `RD15_M_NEC_SM01` | 시작 덱 | RD-15 R3-A |
| `RD15_C_ELE_SM01` | 최하급 원소 정령 | ELE | Monster | 1 | `RD15_M_ELE_SM01` | 시작 덱 | RD-15 R3-A |
| `RD15_C_BEA_SM01` | 어린 늑대 | BEA | Monster | 1 | `RD15_M_BEA_SM01` | 시작 덱 | RD-15 R3-A |
| `RD15_C_HOL_SM01` | 견습 기사 | HOL | Monster | 1 | `RD15_M_HOL_SM01` | 시작 덱 | RD-15 R3-A |
| `RD15_C_NEC_SS01` | 피의 의식 | NEC | Skill | 1 | `EFF.NEC.BLOOD_MARK` | 시작 덱·클래스 추가 획득 | RD-15 R3-A |
| `RD15_C_ELE_SS01` | 원소 부여 | ELE | Skill | 1 | `EFF.ELE.IMBUE` | 시작 덱·클래스 추가 획득 | RD-15 R3-A |
| `RD15_C_BEA_SS01` | 성장의 씨앗 | BEA | Skill | 1 | `EFF.BEA.SEED` | 시작 덱·클래스 추가 획득 | RD-15 R3-A |
| `RD15_C_HOL_SS01` | 신성한 빛 | HOL | Skill | 1 | `EFF.HOL.LIGHT` | 시작 덱·클래스 추가 획득 | RD-15 R3-A |
| `RD15_C_COM_SS01` | 견제 | COM | Skill | 1 | `EFF.DAMAGE.BASE3` | 시작 덱 | RD-15 R3-A |
| `RD15_C_COM_SS02` | 엄폐 | COM | Skill | 1 | `EFF.SHIELD.ALLY4` | 시작 덱 | RD-15 R3-A |
| `RD15_C_COM_SS03` | 전투 강화 | COM | Skill | 1 | `EFF.ATK.ROUND1` | 시작 덱 | RD-15 R3-A |

IMP-038의 복합 효과는 `EFF.NEC.BLOOD_MARK`, `EFF.ELE.IMBUE`, `EFF.BEA.SEED`, `EFF.HOL.LIGHT`, `EFF.ATK.ROUND1` 5종이다. 원소 변환은 불 `RD15_C_ELE_NM05`, 물 `RD15_C_ELE_NM06`, 바람 `RD15_C_ELE_NM07`, 땅 `RD15_C_ELE_NM04`를 참조한다. 어린 늑대 활성화는 `EVO.BEA.00`을 참조한다. 견제·엄폐와 유물 12종은 기존 단일 효과 형식이다.
| `RD15_C_NEC_NM01` | 뼈 병사 | NEC | Monster | 1 | `RD15_M_NEC_NM01` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_NM02` | 뼈 창병 | NEC | Monster | 1 | `RD15_M_NEC_NM02` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_NM03` | 뼈 골렘 | NEC | Monster | 2 | `RD15_M_NEC_NM03` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_NM04` | 백골 약탈자 | NEC | Monster | 2 | `RD15_M_NEC_NM04` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_NM05` | 저주받은 해골 | NEC | Monster | 1 | `RD15_M_NEC_NM05` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_NM06` | 역병 쥐 | NEC | Monster | 1 | `RD15_M_NEC_NM06` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_NM07` | 부패한 기사 | NEC | Monster | 2 | `RD15_M_NEC_NM07` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_NM08` | 빈 관 파수꾼 | NEC | Monster | 2 | `RD15_M_NEC_NM08` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_NM09` | 장례 운반자 | NEC | Monster | 2 | `RD15_M_NEC_NM09` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_NM10` | 굶주린 구울 | NEC | Monster | 1 | `RD15_M_NEC_NM10` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_NM11` | 망령 전사 | NEC | Monster | 1 | `RD15_M_NEC_NM11` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_NM12` | 피의 사제 | NEC | Monster | 2 | `RD15_M_NEC_NM12` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_NM13` | 시체 포식자 | NEC | Monster | 2 | `RD15_M_NEC_NM13` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_NM14` | 하급 소환사 | NEC | Monster | 2 | `RD15_M_NEC_NM14` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_NM15` | 송장 매듭꾼 | NEC | Monster | 2 | `RD15_M_NEC_NM15` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_TP01` | 리치 | NEC | Monster | 3 | `RD15_M_NEC_TP01` | 3층 TOP | RD-15 R3-B |
| `RD15_C_NEC_TP02` | 뼈의 군주 | NEC | Monster | 3 | `RD15_M_NEC_TP02` | 3층 TOP | RD-15 R3-B |
| `RD15_C_NEC_TP03` | 공포의 군주 | NEC | Monster | 3 | `RD15_M_NEC_TP03` | 3층 TOP | RD-15 R3-B |
| `RD15_C_NEC_SK01` | 어둠의 방벽 | NEC | Skill | 1 | `EFF.NEC.SK01` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_SK02` | 부패의 손길 | NEC | Skill | 1 | `EFF.NEC.SK02` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_SK03` | 독분 뿌리기 | NEC | Skill | 2 | `EFF.NEC.SK03` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_SK04` | 묘혈 봉쇄 | NEC | Skill | 1 | `EFF.NEC.SK04` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_SK05` | 어둠의 탐색 | NEC | Skill | 1 | `EFF.NEC.SK05` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_SK06` | 석관 봉쇄 | NEC | Skill | 2 | `EFF.NEC.SK06` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_SK07` | 새벽의 이장 | NEC | Skill | 1 | `EFF.NEC.SK07` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_SK08` | 무덤의 투창 | NEC | Skill | 1 | `EFF.NEC.SK08` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_GK01` | 영혼 추출 | NEC | Skill | 1 | `EFF.NEC.GK01` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_GK02` | 망자의 군대 | NEC | Skill | 2 | `EFF.NEC.GK02` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_GK03` | 죽음의 소용돌이 | NEC | Skill | 2 | `EFF.NEC.GK03` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_GK04` | 묘비 계약 | NEC | Skill | 1 | `EFF.NEC.GK04` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_GK05` | 독골 제물 | NEC | Skill | 1 | `EFF.NEC.GK05` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_GK06` | 후열 교대 | NEC | Skill | 1 | `EFF.NEC.GK06` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_GK07` | 뼈의 분배 | NEC | Skill | 1 | `EFF.NEC.GK07` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_NEC_GK08` | 발굴 신호 | NEC | Skill | 1 | `EFF.NEC.GK08` | 클래스 보상 | RD-15 R3-B |
| `RD15_C_ELE_NM01` | 잿빛 도깨비 | ELE | Monster | 1 | `RD15_M_ELE_NM01` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_NM02` | 연기 정찰자 | ELE | Monster | 1 | `RD15_M_ELE_NM02` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_NM03` | 석영 방패병 | ELE | Monster | 2 | `RD15_M_ELE_NM03` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_NM04` | 하급 땅의 정령 | ELE | Monster | 2 | `RD15_M_ELE_NM04` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_NM05` | 하급 불의 정령 | ELE | Monster | 2 | `RD15_M_ELE_NM05` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_NM06` | 하급 물의 정령 | ELE | Monster | 2 | `RD15_M_ELE_NM06` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_NM07` | 하급 바람의 정령 | ELE | Monster | 2 | `RD15_M_ELE_NM07` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_NM08` | 불꽃 박쥐 | ELE | Monster | 1 | `RD15_M_ELE_NM08` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_NM09` | 용암 슬라임 | ELE | Monster | 1 | `RD15_M_ELE_NM09` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_NM10` | 불꽃 정령 | ELE | Monster | 1 | `RD15_M_ELE_NM10` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_NM11` | 화염 도마뱀 | ELE | Monster | 1 | `RD15_M_ELE_NM11` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_NM12` | 불꽃 유리공 | ELE | Monster | 1 | `RD15_M_ELE_NM12` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_NM13` | 화염술사 | ELE | Monster | 2 | `RD15_M_ELE_NM13` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_NM14` | 화덕 경비병 | ELE | Monster | 2 | `RD15_M_ELE_NM14` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_NM15` | 열류 조율자 | ELE | Monster | 2 | `RD15_M_ELE_NM15` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_TP01` | 지옥불 드래곤 | ELE | Monster | 3 | `RD15_M_ELE_TP01` | 3층 TOP | RD-15 R3-C |
| `RD15_C_ELE_TP02` | 용암 거수 | ELE | Monster | 3 | `RD15_M_ELE_TP02` | 3층 TOP | RD-15 R3-C |
| `RD15_C_ELE_TP03` | 흑요석 골렘 | ELE | Monster | 3 | `RD15_M_ELE_TP03` | 3층 TOP | RD-15 R3-C |
| `RD15_C_ELE_FS01` | 마그마 정령 | ELE | Monster | 2 | `RD15_M_ELE_FS01` | 융합 전용 | RD-15 R3-C |
| `RD15_C_ELE_FS02` | 불티 수호자 | ELE | Monster | 3 | `RD15_M_ELE_FS02` | 융합 전용 | RD-15 R3-C |
| `RD15_C_ELE_FS03` | 잿불 도깨비장 | ELE | Monster | 2 | `RD15_M_ELE_FS03` | 융합 전용 | RD-15 R3-C |
| `RD15_C_ELE_FS04` | 용암 비늘 | ELE | Monster | 2 | `RD15_M_ELE_FS04` | 융합 전용 | RD-15 R3-C |
| `RD15_C_ELE_FS05` | 석영 용광로 | ELE | Monster | 3 | `RD15_M_ELE_FS05` | 융합 전용 | RD-15 R3-C |
| `RD15_C_ELE_FS06` | 유리 용병 | ELE | Monster | 2 | `RD15_M_ELE_FS06` | 융합 전용 | RD-15 R3-C |
| `RD15_C_ELE_FS07` | 분출하는 화령 | ELE | Monster | 3 | `RD15_M_ELE_FS07` | 융합 전용 | RD-15 R3-C |
| `RD15_C_ELE_SK01` | 점화 | ELE | Skill | 1 | `EFF.ELE.SK01` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_SK02` | 화염 장벽 | ELE | Skill | 1 | `EFF.ELE.SK02` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_SK03` | 열기 흡수 | ELE | Skill | 1 | `EFF.ELE.SK03` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_SK04` | 폭발적 성장 | ELE | Skill | 1 | `EFF.ELE.SK04` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_SK05` | 연쇄 폭발 | ELE | Skill | 1 | `EFF.ELE.SK05` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_SK06` | 화염 폭풍 | ELE | Skill | 2 | `EFF.ELE.SK06` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_SK07` | 열막 제거 | ELE | Skill | 1 | `EFF.ELE.SK07` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_SK08` | 가마 수습 | ELE | Skill | 1 | `EFF.ELE.SK08` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_GK01` | 잿불 접합 | ELE | Skill | 1 | `EFF.ELE.GK01` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_GK02` | 광물 접합 | ELE | Skill | 1 | `EFF.ELE.GK02` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_GK03` | 열압 병합 | ELE | Skill | 1 | `EFF.ELE.GK03` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_GK04` | 용광로 휴대구 | ELE | Skill | 2 | `EFF.ELE.GK04` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_GK05` | 접합 예비재 | ELE | Skill | 1 | `EFF.ELE.GK05` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_GK06` | 재료 탐색 | ELE | Skill | 1 | `EFF.ELE.GK06` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_GK07` | 마그마 피막 | ELE | Skill | 1 | `EFF.ELE.GK07` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_ELE_GK08` | 열용량 방출 | ELE | Skill | 2 | `EFF.ELE.GK08` | 클래스 보상 | RD-15 R3-C |
| `RD15_C_BEA_NM01` | 야생 승냥이 | BEA | Monster | 1 | `RD15_M_BEA_NM01` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_NM02` | 사냥개 | BEA | Monster | 1 | `RD15_M_BEA_NM02` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_NM03` | 뿔소 | BEA | Monster | 2 | `RD15_M_BEA_NM03` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_NM04` | 광폭한 곰 | BEA | Monster | 2 | `RD15_M_BEA_NM04` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_NM05` | 독뱀 | BEA | Monster | 1 | `RD15_M_BEA_NM05` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_NM06` | 가시 멧돼지 | BEA | Monster | 1 | `RD15_M_BEA_NM06` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_NM07` | 핏빛 박쥐 | BEA | Monster | 1 | `RD15_M_BEA_NM07` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_NM08` | 철갑 멧돼지 | BEA | Monster | 2 | `RD15_M_BEA_NM08` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_NM09` | 추적자 | BEA | Monster | 2 | `RD15_M_BEA_NM09` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_NM10` | 숲 늑대 | BEA | Monster | 2 | `RD15_M_BEA_NM10` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_NM11` | 붉은 늑대 | BEA | Monster | 3 | `RD15_M_BEA_NM11` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_NM12` | 거대 거미 | BEA | Monster | 2 | `RD15_M_BEA_NM12` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_NM13` | 검치호 | BEA | Monster | 2 | `RD15_M_BEA_NM13` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_NM14` | 무리 우두머리 | BEA | Monster | 2 | `RD15_M_BEA_NM14` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_NM15` | 야생 수호자 | BEA | Monster | 2 | `RD15_M_BEA_NM15` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_TP01` | 숲의 군주 | BEA | Monster | 3 | `RD15_M_BEA_TP01` | 3층 TOP | RD-15 R3-D |
| `RD15_C_BEA_TP02` | 베히모스 | BEA | Monster | 3 | `RD15_M_BEA_TP02` | 3층 TOP | RD-15 R3-D |
| `RD15_C_BEA_TP03` | 원초의 야수 | BEA | Monster | 3 | `RD15_M_BEA_TP03` | 3층 TOP | RD-15 R3-D |
| `RD15_C_BEA_SK01` | 물어뜯기 | BEA | Skill | 1 | `EFF.BEA.SK01` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_SK02` | 야성의 감각 | BEA | Skill | 1 | `EFF.BEA.SK02` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_SK03` | 야수의 포효 | BEA | Skill | 2 | `EFF.BEA.SK03` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_SK04` | 사냥 본능 | BEA | Skill | 1 | `EFF.BEA.SK04` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_SK05` | 가죽 강화 | BEA | Skill | 1 | `EFF.BEA.SK05` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_SK06` | 독니 공격 | BEA | Skill | 1 | `EFF.BEA.SK06` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_SK07` | 무리의 돌진 | BEA | Skill | 2 | `EFF.BEA.SK07` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_SK08` | 생존 본능 | BEA | Skill | 1 | `EFF.BEA.SK08` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_GK01` | 성장 촉진 | BEA | Skill | 1 | `EFF.BEA.GK01` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_GK02` | 진화 보호 | BEA | Skill | 1 | `EFF.BEA.GK02` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_GK03` | 야생 각성 | BEA | Skill | 2 | `EFF.BEA.GK03` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_GK04` | 성장의 울림 | BEA | Skill | 1 | `EFF.BEA.GK04` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_GK05` | 무리의 보호 | BEA | Skill | 2 | `EFF.BEA.GK05` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_GK06` | 진화의 발톱 | BEA | Skill | 2 | `EFF.BEA.GK06` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_GK07` | 성장 전승 | BEA | Skill | 1 | `EFF.BEA.GK07` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_BEA_GK08` | 야생의 집결 | BEA | Skill | 1 | `EFF.BEA.GK08` | 클래스 보상 | RD-15 R3-D |
| `RD15_C_HOL_NM01` | 이단 심판관 | HOL | Monster | 1 | `RD15_M_HOL_NM01` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_NM02` | 철퇴병 | HOL | Monster | 1 | `RD15_M_HOL_NM02` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_NM03` | 고위 심판관 | HOL | Monster | 2 | `RD15_M_HOL_NM03` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_NM04` | 빛의 창병 | HOL | Monster | 2 | `RD15_M_HOL_NM04` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_NM05` | 방패병 | HOL | Monster | 2 | `RD15_M_HOL_NM05` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_NM06` | 신성한 수도사 | HOL | Monster | 1 | `RD15_M_HOL_NM06` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_NM07` | 견습 사제 | HOL | Monster | 1 | `RD15_M_HOL_NM07` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_NM08` | 분향의 시종 | HOL | Monster | 1 | `RD15_M_HOL_NM08` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_NM09` | 구원자 | HOL | Monster | 2 | `RD15_M_HOL_NM09` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_NM10` | 성소 수호자 | HOL | Monster | 2 | `RD15_M_HOL_NM10` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_NM11` | 축복받은 성기사 | HOL | Monster | 2 | `RD15_M_HOL_NM11` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_NM12` | 성소 종지기 | HOL | Monster | 1 | `RD15_M_HOL_NM12` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_NM13` | 전장의 부제 | HOL | Monster | 2 | `RD15_M_HOL_NM13` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_NM14` | 순례의 수문장 | HOL | Monster | 2 | `RD15_M_HOL_NM14` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_NM15` | 서임 기사 | HOL | Monster | 2 | `RD15_M_HOL_NM15` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_TP01` | 발키리 | HOL | Monster | 3 | `RD15_M_HOL_TP01` | 3층 TOP | RD-15 R3-E |
| `RD15_C_HOL_TP02` | 대천사 | HOL | Monster | 3 | `RD15_M_HOL_TP02` | 3층 TOP | RD-15 R3-E |
| `RD15_C_HOL_TP03` | 성역 기사 | HOL | Monster | 3 | `RD15_M_HOL_TP03` | 3층 TOP | RD-15 R3-E |
| `RD15_C_HOL_SK01` | 빛의 장막 | HOL | Skill | 1 | `EFF.HOL.SK01` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_SK02` | 징벌의 십자가 | HOL | Skill | 2 | `EFF.HOL.SK02` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_SK03` | 심판의 일격 | HOL | Skill | 1 | `EFF.HOL.SK03` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_SK04` | 최후의 심판 | HOL | Skill | 3 | `EFF.HOL.SK04` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_SK05` | 신의 가호 | HOL | Skill | 3 | `EFF.HOL.SK05` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_SK06` | 성수 봉함 | HOL | Skill | 1 | `EFF.HOL.SK06` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_SK07` | 금빛 사슬 | HOL | Skill | 2 | `EFF.HOL.SK07` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_SK08` | 묵도의 장막 | HOL | Skill | 2 | `EFF.HOL.SK08` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_HK01` | 응급 축도 | HOL | Skill | 1 | `EFF.HOL.HK01` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_HK02` | 봉합의 성언 | HOL | Skill | 2 | `EFF.HOL.HK02` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_HK03` | 나누는 은총 | HOL | Skill | 2 | `EFF.HOL.HK03` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_HK04` | 상흔의 준비 | HOL | Skill | 2 | `EFF.HOL.HK04` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_RK01` | 부활의 기도 | HOL | Skill | 2 | `EFF.HOL.RK01` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_RK02` | 새벽의 호명 | HOL | Skill | 1 | `EFF.HOL.RK02` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_RK03` | 구국의 종소리 | HOL | Skill | 3 | `EFF.HOL.RK03` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_HOL_RK04` | 잃은 이름의 성가 | HOL | Skill | 2 | `EFF.HOL.RK04` | 클래스 보상 | RD-15 R3-E |
| `RD15_C_G10` | 예비 교대병 | COM | Monster | 1 | `RD15_M_G10` | 공통 보스·상점 | RD-15 R4-A |
| `RD15_C_G11` | 쇠뇌 지원병 | COM | Monster | 2 | `RD15_M_G11` | 공통 보스·상점 | RD-15 R4-A |
| `RD15_C_G09` | 전선 방벽병 | COM | Monster | 2 | `RD15_M_G09` | 공통 보스·상점 | RD-15 R4-A |
| `RD15_C_G25` | 중열 보병 | COM | Monster | 2 | `RD15_M_G25` | 공통 보스·상점 | RD-15 R4-A |
| `RD15_C_G26` | 전열 호위병 | COM | Monster | 2 | `RD15_M_G26` | 공통 보스·상점 | RD-15 R4-A |
| `RD15_C_G12` | 포대 운반병 | COM | Monster | 3 | `RD15_M_G12` | 공통 보스·상점 | RD-15 R4-A |
| `RD15_C_G01` | 중갑 수비병 | COM | Monster | 3 | `RD15_M_G01` | 공통 보스·상점 | RD-15 R4-A |
| `RD15_C_G02` | 정밀 사격 | COM | Skill | 2 | `EFF.COM.G02` | 공통 보스·상점 | RD-15 R4-B |
| `RD15_C_G03` | 파편탄 | COM | Skill | 2 | `EFF.COM.G03` | 공통 보스·상점 | RD-15 R4-B |
| `RD15_C_G04` | 방진 | COM | Skill | 2 | `EFF.COM.G04` | 공통 보스·상점 | RD-15 R4-B |
| `RD15_C_G05` | 전열 정비 | COM | Skill | 2 | `EFF.COM.G05` | 공통 보스·상점 | RD-15 R4-B |
| `RD15_C_G06` | 응급 해독 | COM | Skill | 1 | `EFF.COM.G06` | 공통 보스·상점 | RD-15 R4-B |
| `RD15_C_G07` | 재배치 | COM | Skill | 2 | `EFF.COM.G07` | 공통 보스·상점 | RD-15 R4-B |
| `RD15_C_G08` | 예비 자원 | COM | Skill | 1 | `EFF.COM.G08` | 공통 보스·상점 | RD-15 R4-B |
| `RD15_C_G13` | 불씨 조명 | COM | Skill | 1 | `EFF.COM.G13` | 공통 보스·상점 | RD-15 R4-B |
| `RD15_C_G14` | 화상 진정 | COM | Skill | 1 | `EFF.COM.G14` | 공통 보스·상점 | RD-15 R4-B |
| `RD15_C_G15` | 박자 끊기 | COM | Skill | 2 | `EFF.COM.G15` | 공통 보스·상점 | RD-15 R4-B |
| `RD15_C_G16` | 근력 저하 | COM | Skill | 1 | `EFF.COM.G16` | 공통 보스·상점 | RD-15 R4-B |
| `RD15_C_G17` | 급소 표시 | COM | Skill | 1 | `EFF.COM.G17` | 공통 보스·상점 | RD-15 R4-B |
| `RD15_C_G18` | 비상 엄호 | COM | Skill | 2 | `EFF.COM.G18` | 공통 보스·상점 | RD-15 R4-B |
| `RD15_C_G19` | 방어 태세 | COM | Skill | 1 | `EFF.COM.G19` | 공통 보스·상점 | RD-15 R4-B |
| `RD15_C_G22` | 보급 선별 | COM | Skill | 1 | `EFF.COM.G22` | 공통 보스·상점 | RD-15 R4-B |
| `RD15_C_G23` | 예비 패 회수 | COM | Skill | 2 | `EFF.COM.G23` | 공통 보스·상점 | RD-15 R4-B |
| `CUR_001` | 허무 | CUR | Curse | 1 | `EFF.CUR_001` | 전투 생성 | RD-15 R4-C·RD-16 |
| `CUR_002` | 저주의 낙인 | CUR | Curse | 0 | `EFF.CUR_002` | 이벤트 | RD-15 R4-C |
| `CUR_003` | 타락한 의지 | CUR | Curse | 2 | `EFF.CUR_003` | 이벤트 | RD-15 R4-C |
| `CUR_004` | 피의 대가 | CUR | Curse | 0 | `EFF.CUR_004` | 이벤트 | RD-15 R4-C |
| `CUR_005` | 망각 | CUR | Curse | 1 | `EFF.CUR_005` | 이벤트 | RD-15 R4-C |

### 1.1 함정 카드 10종 (IMP-093, 상세 설계 DR-04)

카드 합계는 182 + 10 = **192종**(Monster 90, Skill 97, Curse 5), `EffectDef`는 195 + 10 = **205행**이다. 비용과 효과 수치는 모두 PROVISIONAL이며 MS-08에서 확정한다.

| 정식 ID | 이름 | 클래스 | 구분 | 비용 | 참조 | 획득 풀 | 근거 |
|---|---|---|---|---:|---|---|---|
| `RD15_C_COM_TR01` | 가시 덫 | COM | Skill | 1 | `EFF.COM.TR01` | 공통 보스·상점 | 상세 설계 §6.3.3 (IMP-093, 수치 PROVISIONAL) |
| `RD15_C_COM_TR02` | 버팀목 장치 | COM | Skill | 1 | `EFF.COM.TR02` | 공통 보스·상점 | 상세 설계 §6.3.3 (IMP-093, 수치 PROVISIONAL) |
| `RD15_C_COM_TR03` | 경보 종 | COM | Skill | 1 | `EFF.COM.TR03` | 공통 보스·상점 | 상세 설계 §6.3.3 (IMP-093, 수치 PROVISIONAL) |
| `RD15_C_COM_TR04` | 연막 통 | COM | Skill | 1 | `EFF.COM.TR04` | 공통 보스·상점 | 상세 설계 §6.3.3 (IMP-093, 수치 PROVISIONAL) |
| `RD15_C_BEA_TR01` | 곰덫 | BEA | Skill | 2 | `EFF.BEA.TR01` | 클래스 보상 | 상세 설계 §6.3.3 (IMP-093, 수치 PROVISIONAL) |
| `RD15_C_BEA_TR02` | 독침 함정 | BEA | Skill | 1 | `EFF.BEA.TR02` | 클래스 보상 | 상세 설계 §6.3.3 (IMP-093, 수치 PROVISIONAL) |
| `RD15_C_BEA_TR03` | 몰이 그물 | BEA | Skill | 2 | `EFF.BEA.TR03` | 클래스 보상 | 상세 설계 §6.3.3 (IMP-093, 수치 PROVISIONAL) |
| `RD15_C_BEA_TR04` | 피 냄새 | BEA | Skill | 1 | `EFF.BEA.TR04` | 클래스 보상 | 상세 설계 §6.3.3 (IMP-093, 수치 PROVISIONAL) |
| `RD15_C_BEA_TR05` | 역습 신호 | BEA | Skill | 1 | `EFF.BEA.TR05` | 클래스 보상 | 상세 설계 §6.3.3 (IMP-093, 수치 PROVISIONAL) |
| `RD15_C_BEA_TR06` | 추적 표식 | BEA | Skill | 1 | `EFF.BEA.TR06` | 클래스 보상 | 상세 설계 §6.3.3 (IMP-093, 수치 PROVISIONAL) |

## 2. 아군 몬스터 100종

일반 소환은 카드 사용으로 내는 정의다. 토큰은 효과 생성, 진화 전용은 진화로만 생긴다. 부활 아님은 토큰·융합 결과·진화 전용이다.

| 정식 ID | 이름 | 클래스 | 유형 | HP | ATK | DEF | 카드 | 소환 | 부활 | 풀 | 근거 |
|---|---|---|---|---:|---:|---:|---|---|---|---|---|
| `RD15_M_NEC_SM01` | 해골 병사 | NEC | 시작 | 6 | 2 | 0 | `RD15_C_NEC_SM01` | 예 | 예 | 시작 덱 | RD-15 R3-A |
| `RD15_M_ELE_SM01` | 최하급 원소 정령 | ELE | 시작 | 6 | 2 | 0 | `RD15_C_ELE_SM01` | 예 | 예 | 시작 덱 | RD-15 R3-A |
| `RD15_M_BEA_SM01` | 어린 늑대 | BEA | 시작 | 6 | 2 | 0 | `RD15_C_BEA_SM01` | 예 | 예 | 시작 덱 | RD-15 R3-A |
| `RD15_M_HOL_SM01` | 견습 기사 | HOL | 시작 | 6 | 2 | 0 | `RD15_C_HOL_SM01` | 예 | 예 | 시작 덱 | RD-15 R3-A |
| `RD15_M_NEC_NM01` | 뼈 병사 | NEC | 일반 | 8 | 2 | 0 | `RD15_C_NEC_NM01` | 예 | 예 | 클래스 보상 | RD-15 R3-B |
| `RD15_M_NEC_NM02` | 뼈 창병 | NEC | 일반 | 5 | 4 | 0 | `RD15_C_NEC_NM02` | 예 | 예 | 클래스 보상 | RD-15 R3-B |
| `RD15_M_NEC_NM03` | 뼈 골렘 | NEC | 일반 | 11 | 3 | 1 | `RD15_C_NEC_NM03` | 예 | 예 | 클래스 보상 | RD-15 R3-B |
| `RD15_M_NEC_NM04` | 백골 약탈자 | NEC | 일반 | 8 | 6 | 0 | `RD15_C_NEC_NM04` | 예 | 예 | 클래스 보상 | RD-15 R3-B |
| `RD15_M_NEC_NM05` | 저주받은 해골 | NEC | 일반 | 5 | 2 | 0 | `RD15_C_NEC_NM05` | 예 | 예 | 클래스 보상 | RD-15 R3-B |
| `RD15_M_NEC_NM06` | 역병 쥐 | NEC | 일반 | 6 | 3 | 0 | `RD15_C_NEC_NM06` | 예 | 예 | 클래스 보상 | RD-15 R3-B |
| `RD15_M_NEC_NM07` | 부패한 기사 | NEC | 일반 | 8 | 4 | 1 | `RD15_C_NEC_NM07` | 예 | 예 | 클래스 보상 | RD-15 R3-B |
| `RD15_M_NEC_NM08` | 빈 관 파수꾼 | NEC | 일반 | 9 | 3 | 1 | `RD15_C_NEC_NM08` | 예 | 예 | 클래스 보상 | RD-15 R3-B |
| `RD15_M_NEC_NM09` | 장례 운반자 | NEC | 일반 | 9 | 3 | 1 | `RD15_C_NEC_NM09` | 예 | 예 | 클래스 보상 | RD-15 R3-B |
| `RD15_M_NEC_NM10` | 굶주린 구울 | NEC | 일반 | 5 | 2 | 0 | `RD15_C_NEC_NM10` | 예 | 예 | 클래스 보상 | RD-15 R3-B |
| `RD15_M_NEC_NM11` | 망령 전사 | NEC | 일반 | 5 | 2 | 0 | `RD15_C_NEC_NM11` | 예 | 예 | 클래스 보상 | RD-15 R3-B |
| `RD15_M_NEC_NM12` | 피의 사제 | NEC | 일반 | 9 | 4 | 0 | `RD15_C_NEC_NM12` | 예 | 예 | 클래스 보상 | RD-15 R3-B |
| `RD15_M_NEC_NM13` | 시체 포식자 | NEC | 일반 | 9 | 4 | 1 | `RD15_C_NEC_NM13` | 예 | 예 | 클래스 보상 | RD-15 R3-B |
| `RD15_M_NEC_NM14` | 하급 소환사 | NEC | 일반 | 9 | 3 | 1 | `RD15_C_NEC_NM14` | 예 | 예 | 클래스 보상 | RD-15 R3-B |
| `RD15_M_NEC_NM15` | 송장 매듭꾼 | NEC | 일반 | 9 | 3 | 1 | `RD15_C_NEC_NM15` | 예 | 예 | 클래스 보상 | RD-15 R3-B |
| `RD15_M_NEC_TP01` | 리치 | NEC | TOP | 15 | 4 | 1 | `RD15_C_NEC_TP01` | 예 | 예 | 3층 TOP | RD-15 R3-B · BALANCE-REVISION-01 (E3) |
| `RD15_M_NEC_TP02` | 뼈의 군주 | NEC | TOP | 16 | 4 | 2 | `RD15_C_NEC_TP02` | 예 | 예 | 3층 TOP | RD-15 R3-B · BALANCE-REVISION-01 (E3) |
| `RD15_M_NEC_TP03` | 공포의 군주 | NEC | TOP | 17 | 6 | 1 | `RD15_C_NEC_TP03` | 예 | 예 | 3층 TOP | RD-15 R3-B · BALANCE-REVISION-01 (E3) |
| `RD15_M_NEC_TK01` | 해골 토큰 | NEC | 토큰 | 4 | 2 | 0 | `-` | 효과 생성 | 아니오 | 카드 풀 제외 | RD-15 R3-B |
| `RD15_M_NEC_TK02` | 방어형 해골 | NEC | 토큰 | 5 | 1 | 1 | `-` | 효과 생성 | 아니오 | 카드 풀 제외 | RD-15 R3-B |
| `RD15_M_NEC_TK03` | 역병 해골 | NEC | 토큰 | 3 | 1 | 0 | `-` | 효과 생성 | 아니오 | 카드 풀 제외 | RD-15 R3-B |
| `RD15_M_ELE_NM01` | 잿빛 도깨비 | ELE | 일반 | 7 | 3 | 0 | `RD15_C_ELE_NM01` | 예 | 예 | 클래스 보상 | RD-15 R3-C |
| `RD15_M_ELE_NM02` | 연기 정찰자 | ELE | 일반 | 6 | 4 | 0 | `RD15_C_ELE_NM02` | 예 | 예 | 클래스 보상 | RD-15 R3-C · RD-21 PACKAGE-02 |
| `RD15_M_ELE_NM03` | 석영 방패병 | ELE | 일반 | 9 | 3 | 2 | `RD15_C_ELE_NM03` | 예 | 예 | 클래스 보상 | RD-15 R3-C |
| `RD15_M_ELE_NM04` | 하급 땅의 정령 | ELE | 일반 | 11 | 2 | 1 | `RD15_C_ELE_NM04` | 예 | 예 | 클래스 보상 | RD-15 R3-C |
| `RD15_M_ELE_NM05` | 하급 불의 정령 | ELE | 일반 | 9 | 3 | 0 | `RD15_C_ELE_NM05` | 예 | 예 | 클래스 보상 | RD-15 R3-C |
| `RD15_M_ELE_NM06` | 하급 물의 정령 | ELE | 일반 | 10 | 2 | 1 | `RD15_C_ELE_NM06` | 예 | 예 | 클래스 보상 | RD-15 R3-C |
| `RD15_M_ELE_NM07` | 하급 바람의 정령 | ELE | 일반 | 8 | 3 | 1 | `RD15_C_ELE_NM07` | 예 | 예 | 클래스 보상 | RD-15 R3-C |
| `RD15_M_ELE_NM08` | 불꽃 박쥐 | ELE | 일반 | 6 | 3 | 0 | `RD15_C_ELE_NM08` | 예 | 예 | 클래스 보상 | RD-15 R3-C |
| `RD15_M_ELE_NM09` | 용암 슬라임 | ELE | 일반 | 7 | 2 | 0 | `RD15_C_ELE_NM09` | 예 | 예 | 클래스 보상 | RD-15 R3-C |
| `RD15_M_ELE_NM10` | 불꽃 정령 | ELE | 일반 | 5 | 3 | 0 | `RD15_C_ELE_NM10` | 예 | 예 | 클래스 보상 | RD-15 R3-C |
| `RD15_M_ELE_NM11` | 화염 도마뱀 | ELE | 일반 | 7 | 2 | 0 | `RD15_C_ELE_NM11` | 예 | 예 | 클래스 보상 | RD-15 R3-C |
| `RD15_M_ELE_NM12` | 불꽃 유리공 | ELE | 일반 | 6 | 2 | 0 | `RD15_C_ELE_NM12` | 예 | 예 | 클래스 보상 | RD-15 R3-C |
| `RD15_M_ELE_NM13` | 화염술사 | ELE | 일반 | 8 | 4 | 0 | `RD15_C_ELE_NM13` | 예 | 예 | 클래스 보상 | RD-15 R3-C |
| `RD15_M_ELE_NM14` | 화덕 경비병 | ELE | 일반 | 10 | 2 | 1 | `RD15_C_ELE_NM14` | 예 | 예 | 클래스 보상 | RD-15 R3-C |
| `RD15_M_ELE_NM15` | 열류 조율자 | ELE | 일반 | 8 | 3 | 1 | `RD15_C_ELE_NM15` | 예 | 예 | 클래스 보상 | RD-15 R3-C |
| `RD15_M_ELE_TP01` | 지옥불 드래곤 | ELE | TOP | 14 | 6 | 1 | `RD15_C_ELE_TP01` | 예 | 예 | 3층 TOP | RD-15 R3-C |
| `RD15_M_ELE_TP02` | 용암 거수 | ELE | TOP | 15 | 4 | 2 | `RD15_C_ELE_TP02` | 예 | 예 | 3층 TOP | RD-15 R3-C |
| `RD15_M_ELE_TP03` | 흑요석 골렘 | ELE | TOP | 17 | 5 | 2 | `RD15_C_ELE_TP03` | 예 | 예 | 3층 TOP | RD-15 R3-C · BALANCE-REVISION-01 (E3) |
| `RD15_M_ELE_FS01` | 마그마 정령 | ELE | 융합 결과 | 13 | 5 | 1 | `RD15_C_ELE_FS01` | 손패 융합 후 | 아니오 | 융합 전용 | RD-15 R3-C |
| `RD15_M_ELE_FS02` | 불티 수호자 | ELE | 융합 결과 | 16 | 4 | 2 | `RD15_C_ELE_FS02` | 손패 융합 후 | 아니오 | 융합 전용 | RD-15 R3-C |
| `RD15_M_ELE_FS03` | 잿불 도깨비장 | ELE | 융합 결과 | 12 | 6 | 0 | `RD15_C_ELE_FS03` | 손패 융합 후 | 아니오 | 융합 전용 | RD-15 R3-C |
| `RD15_M_ELE_FS04` | 용암 비늘 | ELE | 융합 결과 | 13 | 3 | 2 | `RD15_C_ELE_FS04` | 손패 융합 후 | 아니오 | 융합 전용 | RD-15 R3-C |
| `RD15_M_ELE_FS05` | 석영 용광로 | ELE | 융합 결과 | 19 | 4 | 2 | `RD15_C_ELE_FS05` | 손패 융합 후 | 아니오 | 융합 전용 | RD-15 R3-C |
| `RD15_M_ELE_FS06` | 유리 용병 | ELE | 융합 결과 | 12 | 5 | 1 | `RD15_C_ELE_FS06` | 손패 융합 후 | 아니오 | 융합 전용 | RD-15 R3-C |
| `RD15_M_ELE_FS07` | 분출하는 화령 | ELE | 융합 결과 | 14 | 7 | 1 | `RD15_C_ELE_FS07` | 손패 융합 후 | 아니오 | 융합 전용 | RD-15 R3-C |
| `RD15_M_BEA_NM01` | 야생 승냥이 | BEA | 일반 | 7 | 3 | 0 | `RD15_C_BEA_NM01` | 예 | 예 | 클래스 보상 | RD-15 R3-D |
| `RD15_M_BEA_NM02` | 사냥개 | BEA | 일반 | 6 | 4 | 0 | `RD15_C_BEA_NM02` | 예 | 예 | 클래스 보상 | RD-15 R3-D · RD-21 PACKAGE-02 |
| `RD15_M_BEA_NM03` | 뿔소 | BEA | 일반 | 12 | 2 | 1 | `RD15_C_BEA_NM03` | 예 | 예 | 클래스 보상 | RD-15 R3-D |
| `RD15_M_BEA_NM04` | 광폭한 곰 | BEA | 일반 | 9 | 5 | 0 | `RD15_C_BEA_NM04` | 예 | 예 | 클래스 보상 | RD-15 R3-D |
| `RD15_M_BEA_NM05` | 독뱀 | BEA | 일반 | 6 | 3 | 0 | `RD15_C_BEA_NM05` | 예 | 예 | 클래스 보상 | RD-15 R3-D |
| `RD15_M_BEA_NM06` | 가시 멧돼지 | BEA | 일반 | 7 | 2 | 0 | `RD15_C_BEA_NM06` | 예 | 예 | 클래스 보상 | RD-15 R3-D |
| `RD15_M_BEA_NM07` | 핏빛 박쥐 | BEA | 일반 | 6 | 3 | 0 | `RD15_C_BEA_NM07` | 예 | 예 | 클래스 보상 | RD-15 R3-D |
| `RD15_M_BEA_NM08` | 철갑 멧돼지 | BEA | 일반 | 9 | 2 | 2 | `RD15_C_BEA_NM08` | 예 | 예 | 클래스 보상 | RD-15 R3-D |
| `RD15_M_BEA_NM09` | 추적자 | BEA | 일반 | 8 | 4 | 1 | `RD15_C_BEA_NM09` | 예 | 예 | 클래스 보상 | RD-15 R3-D |
| `RD15_M_BEA_NM10` | 숲 늑대 | BEA | 일반 | 10 | 3 | 1 | `RD15_C_BEA_NM10` | 예 | 예 | 클래스 보상 | RD-15 R3-D |
| `RD15_M_BEA_NM11` | 붉은 늑대 | BEA | 일반 | 12 | 4 | 1 | `RD15_C_BEA_NM11` | 예 | 예 | 클래스 보상 | RD-15 R3-D |
| `RD15_M_BEA_NM12` | 거대 거미 | BEA | 일반 | 9 | 2 | 1 | `RD15_C_BEA_NM12` | 예 | 예 | 클래스 보상 | RD-15 R3-D |
| `RD15_M_BEA_NM13` | 검치호 | BEA | 일반 | 7 | 4 | 0 | `RD15_C_BEA_NM13` | 예 | 예 | 클래스 보상 | RD-15 R3-D |
| `RD15_M_BEA_NM14` | 무리 우두머리 | BEA | 일반 | 8 | 3 | 1 | `RD15_C_BEA_NM14` | 예 | 예 | 클래스 보상 | RD-15 R3-D |
| `RD15_M_BEA_NM15` | 야생 수호자 | BEA | 일반 | 9 | 3 | 1 | `RD15_C_BEA_NM15` | 예 | 예 | 클래스 보상 | RD-15 R3-D |
| `RD15_M_BEA_TP01` | 숲의 군주 | BEA | TOP | 14 | 6 | 2 | `RD15_C_BEA_TP01` | 예 | 예 | 3층 TOP | RD-15 R3-D |
| `RD15_M_BEA_TP02` | 베히모스 | BEA | TOP | 16 | 3 | 2 | `RD15_C_BEA_TP02` | 예 | 예 | 3층 TOP | RD-15 R3-D |
| `RD15_M_BEA_TP03` | 원초의 야수 | BEA | TOP | 16 | 7 | 1 | `RD15_C_BEA_TP03` | 예 | 예 | 3층 TOP | RD-15 R3-D · BALANCE-REVISION-01 (E3) |
| `RD15_M_BEA_EV01` | 우두머리 늑대 | BEA | 진화 전용 | 15 | 4 | 2 | `-` | 진화만 | 아니오 | 카드 풀 제외 | RD-15 R3-D |
| `RD15_M_BEA_EV02` | 붉은 우두머리 늑대 | BEA | 진화 전용 | 16 | 6 | 2 | `-` | 진화만 | 아니오 | 카드 풀 제외 | RD-15 R3-D |
| `RD15_M_BEA_EV03` | 맹독 거미 | BEA | 진화 전용 | 13 | 3 | 1 | `-` | 진화만 | 아니오 | 카드 풀 제외 | RD-15 R3-D |
| `RD15_M_BEA_EV04` | 고대 검치호 | BEA | 진화 전용 | 11 | 6 | 1 | `-` | 진화만 | 아니오 | 카드 풀 제외 | RD-15 R3-D |
| `RD15_M_BEA_EV05` | 고대 늑대신 | BEA | 진화 전용 | 17 | 7 | 2 | `-` | 진화만 | 아니오 | 카드 풀 제외 | RD-15 R3-D |
| `RD15_M_BEA_EV06` | 태고의 베히모스 | BEA | 진화 전용 | 21 | 4 | 2 | `-` | 진화만 | 아니오 | 카드 풀 제외 | RD-15 R3-D |
| `RD15_M_BEA_EV07` | 야수의 지배자 | BEA | 진화 전용 | 18 | 8 | 2 | `-` | 진화만 | 아니오 | 카드 풀 제외 | RD-15 R3-D |
| `RD15_M_HOL_NM01` | 이단 심판관 | HOL | 일반 | 6 | 3 | 0 | `RD15_C_HOL_NM01` | 예 | 예 | 클래스 보상 | RD-15 R3-E · RD-21 PACKAGE-02 · BALANCE-REVISION-01 (E3) |
| `RD15_M_HOL_NM02` | 철퇴병 | HOL | 일반 | 7 | 2 | 0 | `RD15_C_HOL_NM02` | 예 | 예 | 클래스 보상 | RD-15 R3-E · BALANCE-REVISION-01 (E3) |
| `RD15_M_HOL_NM03` | 고위 심판관 | HOL | 일반 | 7 | 6 | 0 | `RD15_C_HOL_NM03` | 예 | 예 | 클래스 보상 | RD-15 R3-E |
| `RD15_M_HOL_NM04` | 빛의 창병 | HOL | 일반 | 9 | 5 | 0 | `RD15_C_HOL_NM04` | 예 | 예 | 클래스 보상 | RD-15 R3-E |
| `RD15_M_HOL_NM05` | 방패병 | HOL | 일반 | 9 | 2 | 2 | `RD15_C_HOL_NM05` | 예 | 예 | 클래스 보상 | RD-15 R3-E |
| `RD15_M_HOL_NM06` | 신성한 수도사 | HOL | 일반 | 5 | 2 | 1 | `RD15_C_HOL_NM06` | 예 | 예 | 클래스 보상 | RD-15 R3-E |
| `RD15_M_HOL_NM07` | 견습 사제 | HOL | 일반 | 5 | 2 | 0 | `RD15_C_HOL_NM07` | 예 | 예 | 클래스 보상 | RD-15 R3-E |
| `RD15_M_HOL_NM08` | 분향의 시종 | HOL | 일반 | 6 | 2 | 0 | `RD15_C_HOL_NM08` | 예 | 예 | 클래스 보상 | RD-15 R3-E |
| `RD15_M_HOL_NM09` | 구원자 | HOL | 일반 | 8 | 3 | 1 | `RD15_C_HOL_NM09` | 예 | 예 | 클래스 보상 | RD-15 R3-E |
| `RD15_M_HOL_NM10` | 성소 수호자 | HOL | 일반 | 8 | 3 | 1 | `RD15_C_HOL_NM10` | 예 | 예 | 클래스 보상 | RD-15 R3-E |
| `RD15_M_HOL_NM11` | 축복받은 성기사 | HOL | 일반 | 7 | 5 | 0 | `RD15_C_HOL_NM11` | 예 | 예 | 클래스 보상 | RD-15 R3-E |
| `RD15_M_HOL_NM12` | 성소 종지기 | HOL | 일반 | 6 | 2 | 0 | `RD15_C_HOL_NM12` | 예 | 예 | 클래스 보상 | RD-15 R3-E |
| `RD15_M_HOL_NM13` | 전장의 부제 | HOL | 일반 | 8 | 4 | 0 | `RD15_C_HOL_NM13` | 예 | 예 | 클래스 보상 | RD-15 R3-E |
| `RD15_M_HOL_NM14` | 순례의 수문장 | HOL | 일반 | 9 | 2 | 1 | `RD15_C_HOL_NM14` | 예 | 예 | 클래스 보상 | RD-15 R3-E · BALANCE-REVISION-01 (E3) |
| `RD15_M_HOL_NM15` | 서임 기사 | HOL | 일반 | 8 | 4 | 0 | `RD15_C_HOL_NM15` | 예 | 예 | 클래스 보상 | RD-15 R3-E |
| `RD15_M_HOL_TP01` | 발키리 | HOL | TOP | 12 | 8 | 1 | `RD15_C_HOL_TP01` | 예 | 예 | 3층 TOP | RD-15 R3-E |
| `RD15_M_HOL_TP02` | 대천사 | HOL | TOP | 14 | 5 | 2 | `RD15_C_HOL_TP02` | 예 | 예 | 3층 TOP | RD-15 R3-E |
| `RD15_M_HOL_TP03` | 성역 기사 | HOL | TOP | 15 | 4 | 0 | `RD15_C_HOL_TP03` | 예 | 예 | 3층 TOP | RD-15 R3-E · BALANCE-REVISION-01 (E3) |
| `RD15_M_G10` | 예비 교대병 | COM | 공통 | 5 | 2 | 0 | `RD15_C_G10` | 예 | 예 | 공통 보스·상점 | RD-15 R4-A |
| `RD15_M_G11` | 쇠뇌 지원병 | COM | 공통 | 7 | 4 | 0 | `RD15_C_G11` | 예 | 예 | 공통 보스·상점 | RD-15 R4-A |
| `RD15_M_G09` | 전선 방벽병 | COM | 공통 | 8 | 2 | 2 | `RD15_C_G09` | 예 | 예 | 공통 보스·상점 | RD-15 R4-A |
| `RD15_M_G25` | 중열 보병 | COM | 공통 | 8 | 3 | 1 | `RD15_C_G25` | 예 | 예 | 공통 보스·상점 | RD-15 R4-A |
| `RD15_M_G26` | 전열 호위병 | COM | 공통 | 8 | 2 | 1 | `RD15_C_G26` | 예 | 예 | 공통 보스·상점 | RD-15 R4-A |
| `RD15_M_G12` | 포대 운반병 | COM | 공통 | 12 | 3 | 1 | `RD15_C_G12` | 예 | 예 | 공통 보스·상점 | RD-15 R4-A |
| `RD15_M_G01` | 중갑 수비병 | COM | 공통 | 14 | 2 | 2 | `RD15_C_G01` | 예 | 예 | 공통 보스·상점 | RD-15 R4-A |

## 3. 적 25종

아군 `RD15_M_NEC_SM01` 해골 병사 6/2/0과 적 `RD16-N11` 해골 병사 8/2/0은 다른 정의다. 하수인은 같은 일반 적 ID를 다시 쓴다.

| 정식 ID | 이름 | 층 | 구분 | HP | ATK | DEF | 특수 |
|---|---|---:|---|---:|---:|---:|---|
| `RD16-N11` | 해골 병사 | 1 | 일반 | 8 | 2 | 0 | 없음 |
| `RD16-N12` | 시체 벌레 | 1 | 일반 | 10 | 3 | 0 | 한 전투 1기 |
| `RD16-N13` | 뼈 방패 | 1 | 일반 | 8 | 2 | 1 | 도발 |
| `RD16-N21` | 독이끼 | 2 | 일반 | 14 | 4 | 0 | 아군 몬스터 Poison 1 (E3) |
| `RD16-N22` | 이끼 덩굴 | 2 | 일반 | 16 | 7 | 1 | 없음 (E3) |
| `RD16-N23` | 가시 늑대 | 2 | 일반 | 19 | 8 | 0 | 한 전투 1기 (E3) |
| `RD16-N31` | 성소 망령 | 3 | 일반 | 17 | 4 | 0 | Weak 1라운드 (E3) |
| `RD16-N32` | 속박 수도사 | 3 | 일반 | 18 | 7 | 1 | Bind 1라운드 (E3, IMP-064 HP 18) |
| `RD16-N33` | 저주 종 | 3 | 일반 | 13 | 8 | 0 | 저주 생성 없음. 동시 1기 (E3, IMP-064 HP 13) |
| `RD16-N41` | 타락 기사 | 4 | 일반 | 18 | 8 | 1 | 없음 (E3, EXEC-04 HP 20→18) |
| `RD16-N42` | 사슬 사제 | 4 | 일반 | 17 | 4 | 0 | Weak 1라운드 (E3, EXEC-04 HP 18→17) |
| `RD16-N43` | 성전 파수 | 4 | 일반 | 21 | 10 | 0 | 한 전투 1기 (E3, EXEC-04 HP 23→21) |
| `RD16-N51` | 심연 감시 | 5 | 일반 | 23 | 7 | 1 | 없음 (E3) |
| `RD16-N52` | 공허 발톱 | 5 | 일반 | 20 | 8 | 0 | 한 전투 1기 (E3) |
| `RD16-N53` | 절망 신도 | 5 | 일반 | 27 | 4 | 1 | 없음 (E3) |
| `RD16-L1` | 납골 문지기 | 1 | 정예 | 16 | 3 | 1 | 직접 1. 도발. 소환 1 |
| `RD16-L2` | 독림 추적자 | 2 | 정예 | 27 | 4 | 0 | 직접 2. 첫 공격 Poison 1 (E3) |
| `RD16-L3` | 성소 심부름꾼 | 3 | 정예 | 22 | 7 | 1 | 소환 1. 허무 단계 2 (E3, IMP-064 HP 22) |
| `RD16-L4` | 타락 집행관 | 4 | 정예 | 27 | 9 | 1 | Vulnerable 1. 성전 압박 (E3, EXEC-04 HP 30→27) |
| `RD16-L5` | 심연 사냥꾼 | 5 | 정예 | 32 | 4 | 1 | 직접 2 (E3) |
| `RD16-B1` | 묘지 파수꾼 | 1 | 보스 | 28 | 3 | 1 | 하수인 N13. 5단계 소환 |
| `RD16-B2` | 독림의 어미 | 2 | 보스 | 35 | 8 | 1 | 하수인 N21(PD-R8 A). 1·3 Poison 2. 5단계 소환 N21 (E3) |
| `RD16-B3` | 성소의 저주술사 | 3 | 보스 | 40 | 9 | 1 | 하수인 N31,N33. 2·4 허무. 5단계 소환 N31 (E3) |
| `RD16-B4` | 타락한 심판관 | 4 | 보스 | 42 | 10 | 1 | 하수인 N42,N43. 3·6·9 처형. 5단계 소환 N42 (E3, EXEC-04 HP 46→42) |
| `RD16-B5` | 심연의 왕 | 5 | 보스 | 55 | 10 | 1 | 하수인 N51,N52. 페이즈(HP<=25) 광역. 6단계 소환 N51 (E3) |

### 3.1 적 효과 6종 (IMP-041A)

일반·정예 적의 공격 부가 효과다. EnemyDef만 참조한다. 필드 값은 RD-18 §6.12다.

| 효과 ID | 소유 적 | 내용 |
|---|---|---|
| `EFF.ENE.N21` | `RD16-N21` | 직접 공격 대상 아군 몬스터 Poison 1 |
| `EFF.ENE.N31` | `RD16-N31` | 직접 공격 대상 아군 몬스터 Weak 1 |
| `EFF.ENE.N32` | `RD16-N32` | 직접 공격 대상 아군 몬스터 Bind 1 |
| `EFF.ENE.N42` | `RD16-N42` | 직접 공격 대상 아군 몬스터 Weak 1 |
| `EFF.ENE.L2` | `RD16-L2` | 첫 공격 대상 아군 몬스터 Poison 1 |
| `EFF.ENE.L4` | `RD16-L4` | 직접 공격 대상 Vulnerable 1. 성전 압박 `FD.CRUSADE_PRESSURE` |

### 3.2 공식 보스 패턴 5종 및 보스 효과 2종 (IMP-041B)

공식 보스 5종(`RD16-B1`~`RD16-B5`)의 1:1 `BossPatternDef` ID와 보스 전용 `EffectDef` 2종이다. 세부 스키마와 1~10단계 계약은 RD-18 §6.13이다.

| 정식 ID | 종류 | 대상 보스 | 내용 |
|---|---|---|---|
| `BP.BOSS.B1` | `BossPattern` | `RD16-B1` | 1층 묘지 파수꾼 패턴 (`SinglePhase`, 5 소환 `RD16-N13`) |
| `BP.BOSS.B2` | `BossPattern` | `RD16-B2` | 2층 독림의 어미 패턴 (`SinglePhase`, 1·3 `EFF.BOSS.B2_POISON`, 5 소환 `RD16-N21`) |
| `BP.BOSS.B3` | `BossPattern` | `RD16-B3` | 3층 성소의 저주술사 패턴 (`SinglePhase`, 2·4 `CreateBattleCurse` `CUR_001`, 5 소환 `RD16-N31`) |
| `BP.BOSS.B4` | `BossPattern` | `RD16-B4` | 4층 타락한 심판관 패턴 (`SinglePhase`, 3·6·9 `Execute`, 5 소환 `RD16-N42`) |
| `BP.BOSS.B5` | `BossPattern` | `RD16-B5` | 5층 심연의 왕 패턴 (`TwoPhase` HP<=25 `BossPhase`, P1 4 `EFF.BOSS.B5_AOE`, 6 소환 `RD16-N51`, P2 광역 대체) |
| `EFF.BOSS.B2_POISON` | `Effect` | `BP.BOSS.B2` | 직접 공격 대상 아군 몬스터 Poison 2 (`STATUS_POISON`, `OnOwnDirectAttack`, `AttackTargetMonster`) |
| `EFF.BOSS.B5_AOE` | `Effect` | `BP.BOSS.B5` | 페이즈별 전체 광역 기본 피해 4 (`BossPhaseAoEAction`, `LivingAlliesAndPlayerInSpawnOrder`, `EnemyAreaDamageNoCounter`) |

## 4. 전투 편성 25종

전장 순서는 왼쪽이 먼저다. 보스 전체 수는 추가 소환이 성공할 때의 수다. 빈 칸이면 성공 0이고 공격으로 바꾸지 않는다.

| 정식 ID | 층 | 전장 | 대기 | 소환 | 전체 |
|---|---:|---|---|---|---:|
| `ENC.F1.N1` | 1 | N11 | 없음 | 없음 | 1 |
| `ENC.F1.N2` | 1 | N12 | 없음 | 없음 | 1 |
| `ENC.F1.N3` | 1 | N11,N11 | 없음 | 없음 | 2 |
| `ENC.F1.E1` | 1 | L1,N13 | N11 | N11 | 4 |
| `ENC.F1.B1` | 1 | B1+N13 | 없음 | N13 | 3 |
| `ENC.F2.N1` | 2 | N21 | 없음 | 없음 | 1 |
| `ENC.F2.N2` | 2 | N21,N22 | 없음 | 없음 | 2 |
| `ENC.F2.N3` | 2 | N23,N22 | N21,N21 | 없음 | 4 |
| `ENC.F2.E1` | 2 | L2,N21 | N22 | N21 | 4 |
| `ENC.F2.B1` | 2 | B2+N21 | 없음 | N21 | 3 |
| `ENC.F3.N1` | 3 | N31,N33 | 없음 | 없음 | 2 |
| `ENC.F3.N2` | 3 | N32,N31 | N33,N31 | 없음 | 4 |
| `ENC.F3.N3` | 3 | N33,N32 | N31,N31 | 없음 | 4 |
| `ENC.F3.E1` | 3 | L3,N32 | N31 | N33 | 4 |
| `ENC.F3.B1` | 3 | B3+N31,N33 | 없음 | N31 | 4 |
| `ENC.F4.N1` | 4 | N42,N41 | 없음 | 없음 | 2 |
| `ENC.F4.N2` | 4 | N43,N42 | N41,N42 | 없음 | 4 |
| `ENC.F4.N3` | 4 | N41,N43 | N42,N41 | 없음 | 4 |
| `ENC.F4.E1` | 4 | L4,N41 | N42 | N42 | 4 |
| `ENC.F4.B1` | 4 | B4+N42,N43 | 없음 | N42 | 4 |
| `ENC.F5.N1` | 5 | N51,N53 | 없음 | 없음 | 2 |
| `ENC.F5.N2` | 5 | N52,N51 | N53,N51 | 없음 | 4 |
| `ENC.F5.N3` | 5 | N53,N52 | N51,N53 | 없음 | 4 |
| `ENC.F5.E1` | 5 | L5,N51 | N53 | N51 | 4 |
| `ENC.F5.B1` | 5 | B5+N51,N52 | 없음 | N51 | 4 |

## 5. 유물 16종

| 정식 ID | 설계 ID | 이름 | 구분 | 사건 | 대상 | 수치 | 한도 | 성공 | 풀 |
|---|---|---|---|---|---|---|---|---|---|
| `RD17-S01` | S01 | 망자의 왕관 | 시작 | 아군(토큰 포함) 피해 사망·희생 | 다음 유료 몬스터 소환 카드 | 비용 −1 (최소 0) | 전투 | 소환 성공 시 할인 적용 | 제외 (`CLASS.NEC` 고정) |
| `RD17-S02` | S02 | 원소의 핵 | 시작 | 원소 변환·융합 성공 (화상 제외) | 다음 플레이어 턴 Crystal | +1 | 전투 | 다음 턴 예약 +1 | 제외 (`CLASS.ELE` 고정) |
| `RD17-S03` | S03 | 사냥꾼의 증표 | 시작 | 직접 공격·직접 피해 함정 실제 HP 피해 (`3×HP'≤MaxHP` 또는 처치) | 뽑힌 카드 개체 | 드로우 1·비용 −1 | 전투 | 손패 진입 성공 | 제외 (`CLASS.BEA` 고정) |
| `RD17-S04` | S04 | 구원의 성서 | 시작 | 아군 회복·부활 전체 완료 후 | 결손 최대 생존 아군(회복 불가 제외; 전원 만피 시 원래 대상 선두) | HP 4 회복·초과 Shield | 전투 | 실제 회복 또는 Shield ≥ 1 | 제외 (`CLASS.HOL` 고정) |
| `RD17-N01` | N01 | 뼈 부적 | 일반 | 전투 시작 | 플레이어 | Shield 4 | 전투 | 실제 부여 ≥ 1 | 일반 풀 |
| `RD17-N02` | N02 | 메마른 샘 | 일반 | 카드 Crystal 지불 확정 | 그 턴 Crystal | 반환 1 | 전투 | 실제 반환 ≥ 1 | 일반 풀 |
| `RD17-N03` | N03 | 낡은 지도 | 일반 | 카드 사용 확정 | 손패 | 드로우 1 | 전투 | 손패 진입 성공 | 일반 풀 |
| `RD17-N04` | N04 | 가시 반지 | 일반 | 아군 직접 공격 | 그 공격의 기본 피해 | +1 | 라운드 | 수정이 그 공격에 적용 | 일반 풀 |
| `RD17-N05` | N05 | 철 파편 | 일반 | 카드(스킬·소환 시) Shield | 플레이어·아군(다중 시 최선두 적격 1기) | +1 | 라운드 | 실제 증가 ≥ 1 | 일반 풀 |
| `RD17-N06` | N06 | 독안개 병 | 일반 | 아군 Poison 부여 | 그 부여 | +1 | 전투 | 실제 증가 ≥ 1 | 일반 풀 |
| `RD17-N07` | N07 | 재의 주머니 | 일반 | 아군 피해 사망 | 손패 | 드로우 1 | 전투 | 손패 진입 성공 | 일반 풀 |
| `RD17-N08` | N08 | 상점 인장 | 일반 | 상점 갱신 | 미판매 슬롯 | 비용 0 | 방문 | 갱신 실행 | 일반 풀 |
| `RD17-B01` | B01 | 묘지 열쇠 | 보스 | 공식 피해 | 그 공식의 고정 감소 | +1 | 전투 | 감소가 그 사건에 적용 | 보스 풀(1~4층) |
| `RD17-B02` | B02 | 해독 이끼 | 보스 | Poison 틱 전 | Poison 아군 1 | −1 | 전투 | 실제 감소 1 | 보스 풀(1층) |
| `RD17-B03` | B03 | 봉인 주머니 | 보스 | 전투 생성 CUR_001 버림 | 그 1장 | Exhaust | 전투 | 그 카드 Exhaust | 보스 풀(1~2층) |
| `RD17-B04` | B04 | 왕관 파편 | 보스 | 첫 광역 피해 전 | 플레이어 | Shield 4 | 전투 | 실제 부여 ≥ 1 | 보스 풀(1~4층) |

### 5.1 유물 16종 EffectDef 및 층별 자격 등록표 (A-03~A-05, PD-REV-01 A)

`RelicDef`는 `effectId`·`limitScope`·`limitCount`·`successRule`을 소유하며 특수 `HandlerId`를 호출하지 않는다 (`RD-18` §6·§16.3). 일반·보스 유물은 `poolId`·`eligibleFloors`를 소유하고, 시작 유물(`kind=Starter`)은 `poolId`와 `eligibleFloors`를 두지 않는다. `PoolDef`에는 `eligibleFloors`를 중복 정의하지 않는다.

| 유물 ID | `EffectDef` ID | `kind` | `applicationMode` | `amount` | `triggerEvent` | `targetScope` | `sourceFilter` | 한도 (`limitScope`/`limitCount`/`successRule`) | 추가 참조·제약 | `eligibleFloors` (`RelicDef`) |
|---|---|---|---|---:|---|---|---|---|---|---|
| `RD17-S01` | `EFF.RELIC.S01` | `CardCostReduction` | `Grant` | 1 | `AllyDeathOrSacrifice` | `NextPaidMonsterSummon` | `AllyMonsterIncludingToken` | `Combat` / 1 / `DiscountAppliedToSummonSuccess` | `CLASS.NEC` 고정(`startRelicId`), 최소 비용 0 | 없음 (`Starter`) |
| `RD17-S02` | `EFF.RELIC.S02` | `CrystalGain` | `Grant` | 1 | `ElementTransformOrFusionSucceeded` | `PlayerNextTurnCrystal` | `TransformOrFusionNotBurn` | `Combat` / 1 / `NextTurnCrystalReserved` | `CLASS.ELE` 고정(`startRelicId`), 다음 턴 예약 | 없음 (`Starter`) |
| `RD17-S03` | `EFF.RELIC.S03` | `Draw` | `Grant` | 1 | `EnemyActualHpDamageAfterHit` | `PlayerHandDrawnCard` | `DirectAttackOrDirectDamageTrapOnly` | `Combat` / 1 / `CardEnteredHand` | `CLASS.BEA` 고정(`startRelicId`), `drawnCardCostReduction=1`, `hpThresholdNumerator=1`, `hpThresholdDenominator=3` | 없음 (`Starter`) |
| `RD17-S04` | `EFF.RELIC.S04` | `Heal` | `Grant` | 4 | `AfterAllAllyHealOrReviveResolved` | `MostDamagedHealableAllyTieByOrder` | `AllyHealOrReviveNotSelfRelic` | `Combat` / 1 / `ActualHealOrShieldAtLeastOne` | `CLASS.HOL` 고정(`startRelicId`), `overflow=Shield`, `MaxShield=99`, 자기 재귀 금지 | 없음 (`Starter`) |
| `RD17-N01` | `EFF.RELIC.N01` | `Shield` | `Grant` | 4 | `BattleStartAfterCrusadePressure` | `Player` | `System` | `Combat` / 1 / `ActualShieldGainAtLeastOne` | `MaxShield=99` | `[1,2,3,4,5]` |
| `RD17-N02` | `EFF.RELIC.N02` | `CrystalRefund` | `Grant` | 1 | `CardCrystalPaidConfirmed` | `PlayerCurrentTurnCrystal` | `PaidCardCostGtZero` | `Combat` / 1 / `ActualCrystalRefundAtLeastOne` | 다음 턴 이월 없음 | `[1,2,3,4,5]` |
| `RD17-N03` | `EFF.RELIC.N03` | `Draw` | `Grant` | 1 | `CardPlayConfirmed` | `PlayerHand` | `AnyConfirmedCardPlay` | `Combat` / 1 / `CardEnteredHand` | `HandLimit=10` | `[1,2,3,4,5]` |
| `RD17-N04` | `EFF.RELIC.N04` | `DirectAttackModify` | `ModifyDelta` | 1 | `AllyDirectAttackBaseDamage` | `AttackBaseDamage` | `AllyDirectAttackOnly` | `Round` / 1 / `BaseDamageModifierApplied` | 반격·반사·광역 제외 | `[1,2,3,4,5]` |
| `RD17-N05` | `EFF.RELIC.N05` | `Shield` | `ModifyDelta` | 1 | `CardShieldGrant` | `PlayerOrFirstEligibleAlly` | `CardSkillOrSummonOnly` | `Round` / 1 / `ActualShieldDeltaAtLeastOne` | `MaxShield=99`, Δ=0 미소비 | `[1,2,3,4,5]` |
| `RD17-N06` | `EFF.RELIC.N06` | `ApplyStatus` | `ModifyDelta` | 1 | `AllyPoisonGrant` | `PoisonGrantEvent` | `AllyPoisonSourceOnly` | `Combat` / 1 / `ActualPoisonDeltaAtLeastOne` | `statusId=STATUS_POISON`, 상한 20 | `[1,2,3,4,5]` |
| `RD17-N07` | `EFF.RELIC.N07` | `Draw` | `Grant` | 1 | `AllyDamageDeath` | `PlayerHand` | `DamageDeathNotSacrifice` | `Combat` / 1 / `CardEnteredHand` | 희생 제외, `HandLimit=10` | `[1,2,3,4,5]` |
| `RD17-N08` | `EFF.RELIC.N08` | `ShopRefreshFree` | `Grant` | 0 | `ShopRefresh` | `UnsoldShopSlots` | `OfficialShopVisit` | `Visit` / 1 / `ShopRefreshExecuted` | 실패 갱신 미소비 (`IMP-031`) | `[1,2,3,4,5]` |
| `RD17-B01` | `EFF.RELIC.B01` | `IncomingFlatReduction` | `ModifyDelta` | 1 | `IncomingFormulaDamage` | `PlayerOrAllyIncomingHit` | `EnemyFormulaHitOnly` | `Combat` / 1 / `FlatReductionApplied` | `minFinalDamage=1`, 미리보기·제외 피해 미적용 | `[1,2,3,4]` |
| `RD17-B02` | `EFF.RELIC.B02` | `RemoveStatus` | `Grant` | 1 | `BeforeAllyPoisonTick` | `HighestPoisonAllyTieByOrder` | `AllyPoisonStackGtZero` | `Combat` / 1 / `ActualPoisonReducedByOne` | `statusId=STATUS_POISON`, 플레이어 제외 | `[1]` |
| `RD17-B03` | `EFF.RELIC.B03` | `Exhaust` | `Grant` | 1 | `BattleCreatedCurseEnterDiscard` | `CreatedCurseCard` | `BattleCreatedCur001Only` | `Combat` / 1 / `CurseCardExhausted` | `curseCardId=CUR_001`, 런 덱 저주 제외 | `[1,2]` |
| `RD17-B04` | `EFF.RELIC.B04` | `Shield` | `Grant` | 4 | `BeforeEnemyAreaDamage` | `Player` | `EnemyAreaDamageAlivePlayer` | `Combat` / 1 / `ActualShieldGainAtLeastOne` | `MaxShield=99`, 취소 광역·HP 0 제외 | `[1,2,3,4]` |

### 5.2 시작 유물 4종 정식 등록 이력 (BALANCE-REVISION-01 `UD-02 A`·`PD-REV-01 A` → `IMP-109` `#424`)

> `PD-REV-01 A`(2026-12-25)로 확정된 시작 유물 4종(`RD17-S01`~`S04`)과 효과 4종(`EFF.RELIC.S01`~`S04`)은 `IMP-109`(`#424`, `REG-01`) 구현에서 §5·§5.1 정식 등록표로 편입 완료했다(등록표 ID 합계 581 → 589). 세부 규칙은 `RD-17` §3.5를 따른다.

## 6. 융합 7·진화 8

| ID | 종류 | 재료 또는 원본 | 결과 |
|---|---|---|---|
| `FUS.ELE.01` | 융합 | `RD15_M_ELE_NM10` + `RD15_M_ELE_NM09` | `RD15_M_ELE_FS01` 마그마 정령 |
| `FUS.ELE.02` | 융합 | `RD15_M_ELE_NM05` + `RD15_M_ELE_NM04` | `RD15_M_ELE_FS02` 불티 수호자 |
| `FUS.ELE.03` | 융합 | `RD15_M_ELE_NM01` + `RD15_M_ELE_NM08` | `RD15_M_ELE_FS03` 잿불 도깨비장 |
| `FUS.ELE.04` | 융합 | `RD15_M_ELE_NM11` + `RD15_M_ELE_NM09` | `RD15_M_ELE_FS04` 용암 비늘 |
| `FUS.ELE.05` | 융합 | `RD15_M_ELE_NM03` + `RD15_M_ELE_NM14` | `RD15_M_ELE_FS05` 석영 용광로 |
| `FUS.ELE.06` | 융합 | `RD15_M_ELE_NM12` + `RD15_M_ELE_NM06` | `RD15_M_ELE_FS06` 유리 용병 |
| `FUS.ELE.07` | 융합 | `RD15_M_ELE_NM05` + `RD15_M_ELE_NM13` | `RD15_M_ELE_FS07` 분출하는 화령 |
| `EVO.BEA.00` | 진화 | `RD15_M_BEA_SM01` | RD15_M_BEA_NM10 90% / RD15_M_BEA_NM11 10% (어린 늑대 첫 전이) |
| `EVO.BEA.01` | 진화 | `RD15_M_BEA_NM10` | RD15_M_BEA_EV01 (숲 늑대) |
| `EVO.BEA.02` | 진화 | `RD15_M_BEA_NM11` | RD15_M_BEA_EV02 (붉은 늑대) |
| `EVO.BEA.03` | 진화 | `RD15_M_BEA_NM12` | RD15_M_BEA_EV03 (거대 거미) |
| `EVO.BEA.04` | 진화 | `RD15_M_BEA_NM13` | RD15_M_BEA_EV04 (검치호) |
| `EVO.BEA.05` | 진화 | `RD15_M_BEA_TP01` | RD15_M_BEA_EV05 (숲의 군주) |
| `EVO.BEA.06` | 진화 | `RD15_M_BEA_TP02` | RD15_M_BEA_EV06 (베히모스) |
| `EVO.BEA.07` | 진화 | `RD15_M_BEA_TP03` | RD15_M_BEA_EV07 (원초의 야수) |

## 7. 그 밖 확정 정의

| 정식 ID | 이름 | 근거 |
|---|---|---|
| `CLASS.NEC` | 피의 의식 | RD-15 4클래스 · 시작 유물 `RD17-S01` (`startRelicId`, `PD-REV-01 A`, IMP-109/#424 반영) |
| `CLASS.ELE` | 원소 부여 | RD-15 4클래스 · 시작 유물 `RD17-S02` (`startRelicId`, `PD-REV-01 A`, IMP-109/#424 반영) |
| `CLASS.BEA` | 성장 | RD-15 4클래스 · 시작 유물 `RD17-S03` (`startRelicId`, `PD-REV-01 A`, IMP-109/#424 반영) |
| `CLASS.HOL` | 신성한 빛 | RD-15 4클래스 · 시작 유물 `RD17-S04` (`startRelicId`, `PD-REV-01 A`, IMP-109/#424 반영) |
| `DIFF.NORMAL` | 일반 | RD-13 D01 · IMP-033B A-03 사용자 승인. MVP 유일 난이도, 적 수치 배율 항등 |
| `STATUS_BURN` | Burn | RD-10. Taunt 상태는 등록하지 않음 |
| `STATUS_POISON` | Poison | RD-10. Taunt 상태는 등록하지 않음 |
| `STATUS_WEAK` | Weak | RD-10. Taunt 상태는 등록하지 않음 |
| `STATUS_VULNERABLE` | Vulnerable | RD-10. Taunt 상태는 등록하지 않음 |
| `STATUS_SHIELD` | Shield | RD-10. Taunt 상태는 등록하지 않음 |
| `STATUS_BIND` | Bind | RD-10. Taunt 상태는 등록하지 않음 |
| `STATUS_STUN` | Stun | RD-10. Taunt 상태는 등록하지 않음 |
| `STATUS_CANNOT_HEAL` | 회복 불가 | RD-10. Taunt 상태는 등록하지 않음 |
| `FD.CRUSADE_PRESSURE` | 성전 압박 | RD-16 §11 |
| `EVT_DEVIL_PACT` | 악마 계약 | RD-12 · RD-21 PACKAGE-05 확정 (MaxHP −8, ≥30) |
| `EVT_BLOOD_ALTAR` | 피의 제단 | RD-12 · DEC-05 유지 (① 현재 HP 8) |
| `EVT_CURSED_CHEST` | 저주 상자 | RD-12 · RD-21 PACKAGE-05 확정 (① CUR_003 40%, ② +20G) |
| `EVT_SOUL_PRISON` | 영혼 감옥 | RD-12 · RD-21 PACKAGE-05 확정 (① 50/50 N3, ② 회복 12) |
| `EVT_WANDER_MERCHANT` | 방랑 상인 | RD-12 · RD-21 PACKAGE-05 확정 (① −20G, ② HP 4) |
| `EVT_FORGOTTEN_SHRINE` | 잊힌 제단 | RD-12 · RD-21 PACKAGE-05 확정 (① 회복 12, ② 제거+15G) |
| `EVT_DARK_WAGER` | 어둠의 내기 | RD-12 · RD-21 PACKAGE-05 확정 (① 50/50 회복16/+20G vs −10, ② 50/50) |
| `EVT_GRAVE_WHISPER` | 묘지의 속삭임 | RD-12 · RD-21 PACKAGE-05 확정 (② 회복 10) |
| `FLOOR.1` | 1층 | RD-11 |
| `NODE.F1.P1` | 1층 1번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F1.P2` | 1층 2번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F1.P3` | 1층 3번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F1.P4` | 1층 4번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F1.P5` | 1층 5번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F1.P6` | 1층 6번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F1.P7` | 1층 7번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F1.P8` | 1층 8번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F1.P9` | 1층 9번 칸 템플릿 | 런 노드 ID와 별개 |
| `FLOOR.2` | 2층 | RD-11 |
| `NODE.F2.P1` | 2층 1번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F2.P2` | 2층 2번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F2.P3` | 2층 3번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F2.P4` | 2층 4번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F2.P5` | 2층 5번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F2.P6` | 2층 6번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F2.P7` | 2층 7번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F2.P8` | 2층 8번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F2.P9` | 2층 9번 칸 템플릿 | 런 노드 ID와 별개 |
| `FLOOR.3` | 3층 | RD-11 |
| `NODE.F3.P1` | 3층 1번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F3.P2` | 3층 2번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F3.P3` | 3층 3번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F3.P4` | 3층 4번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F3.P5` | 3층 5번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F3.P6` | 3층 6번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F3.P7` | 3층 7번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F3.P8` | 3층 8번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F3.P9` | 3층 9번 칸 템플릿 | 런 노드 ID와 별개 |
| `FLOOR.4` | 4층 | RD-11 |
| `NODE.F4.P1` | 4층 1번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F4.P2` | 4층 2번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F4.P3` | 4층 3번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F4.P4` | 4층 4번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F4.P5` | 4층 5번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F4.P6` | 4층 6번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F4.P7` | 4층 7번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F4.P8` | 4층 8번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F4.P9` | 4층 9번 칸 템플릿 | 런 노드 ID와 별개 |
| `FLOOR.5` | 5층 | RD-11 |
| `NODE.F5.P1` | 5층 1번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F5.P2` | 5층 2번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F5.P3` | 5층 3번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F5.P4` | 5층 4번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F5.P5` | 5층 5번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F5.P6` | 5층 6번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F5.P7` | 5층 7번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F5.P8` | 5층 8번 칸 템플릿 | 런 노드 ID와 별개 |
| `NODE.F5.P9` | 5층 9번 칸 템플릿 | 런 노드 ID와 별개 |
| `POOL.START.NEC` | NEC 시작 덱 | RD-12·RD-15·RD-17 |
| `POOL.START.ELE` | ELE 시작 덱 | RD-12·RD-15·RD-17 |
| `POOL.START.BEA` | BEA 시작 덱 | RD-12·RD-15·RD-17 |
| `POOL.START.HOL` | HOL 시작 덱 | RD-12·RD-15·RD-17 |
| `POOL.CLASS.NEC` | NEC 보상 | RD-12·RD-15·RD-17 |
| `POOL.CLASS.ELE` | ELE 보상 | RD-12·RD-15·RD-17 |
| `POOL.CLASS.BEA` | BEA 보상 | RD-12·RD-15·RD-17 |
| `POOL.CLASS.HOL` | HOL 보상 | RD-12·RD-15·RD-17 |
| `POOL.COMMON` | 공통 카드 | RD-12·RD-15·RD-17 |
| `POOL.TOP.NEC` | NEC TOP | RD-12·RD-15·RD-17 |
| `POOL.TOP.ELE` | ELE TOP | RD-12·RD-15·RD-17 |
| `POOL.TOP.BEA` | BEA TOP | RD-12·RD-15·RD-17 |
| `POOL.TOP.HOL` | HOL TOP | RD-12·RD-15·RD-17 |
| `POOL.RELIC.NORMAL` | 일반 유물 | RD-12·RD-15·RD-17 |
| `POOL.RELIC.BOSS` | 보스 유물 | RD-12·RD-15·RD-17 |
| `POOL.NODE_BUFF` | 노드 버프 공통 풀 | NB1. 피의 제단 ①·②, 상점·휴식의 기존 획득이 참조 |

## 8. 노드 버프 3종

기간 확률과 중첩 규칙은 행마다 복사하지 않는다. 기간은 B01, 중첩은 F65·B03, 전투 시작 순서는 NBP4다. 정적 정의와 런 인스턴스의 잔여 기간은 다르다.

| 정식 ID | 이름 | 효과 | 대상 | 수치 | 시점 | 풀 | 제단 |
|---|---|---|---|---:|---|---|---|
| `NB.ALLY_ATK` | 전열의 기세 | `AllyAtkAdd` 유효 ATK. 기본 능력치는 유지 | 살아 있는 아군 전체 | +1 | 전투 진입과 소환·부활·융합·토큰·진화에서 재평가 | `POOL.NODE_BUFF` | ①·② |
| `NB.FIRST_CRYSTAL` | 여분의 수정 | 현재 Crystal 가산. 기본 3을 덮어쓰지 않음 | 플레이어 | +1 | 전투의 첫 플레이어 턴, K02 다음 | `POOL.NODE_BUFF` | ①·② |
| `NB.PLAYER_SHIELD` | 얇은 장막 | 플레이어 Shield. 상한 99. 철 파편 없음 | 플레이어 | 4 | 전투 시작. 성전 압박 다음, 유물 전 | `POOL.NODE_BUFF` | ①·② |
