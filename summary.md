## FIX-03 Windows 검증 및 PM 독립 검수 요청

사용자 승인에 따라 개발 PC의 기존 Windows 계정에서 DarkLegion 게임 전용 화면 레지스트리의 정상 기록만 허용하고, 별도 TEMP/TMP 및 -darkLegionQa로 세 QA 상태를 분리했습니다. 기존 2135ae27 Windows x64 Mono 공식 후보와 계측 후보를 재사용했습니다. 각각 232개 파일 SHA-256이 전후 일치했습니다. 공통 EXE f06dfa52ee526df882a71502f7868a98fc019f9e9696e4cc6eea00e964f9f1df, 공식 DLL f127996c06c1c82da8ce1b6506d14d891ff1f05221c9eb43af07f6b4fdfe9bfa, QA DLL d5f322f4e0bbd5537553dd3fb41ab615db7f653d5d9f885e34ecdae376fb21a2. QA만 기존 적용 직후 actual getter를 기록합니다.

- S05 실제 GUI PASS. ON에서 사령술사 첫 맵 최초 제안 및 ‘맵과 이동’ 본문 표시·닫기. OFF를 저장해 정상 종료 후 같은 격리 경로로 재실행했고, 동일 첫 맵과 첫 전투에서 자동 제안·본문 없이 진입했습니다. settings.json의 enabled=false, offered=false, seen=[] 보존. OFF에서 수동 ‘크리스탈’ 안내 열람·닫기 확인. ON 재활성화 후 전투 ‘카드 사용’ 안내 표시, 정상 입력 확인.
- S03 엔진 실제값 PASS. 실제 getter 로그는 아래와 같습니다. OFF 저장 및 재실행 JSON도 false입니다. ON 상태의 별도 중간 JSON은 보존되지 않았습니다. 실제 ON 적용은 로그로 확인합니다.
- 두 후보의 다섯 실행 모두 정상 종료 코드 0. 기존 화면 원본 7종 및 신규 안내 화면 10종을 로컬 검수 ZIP에 포함합니다. 보스 원본은 이전 기준선 46c5de69입니다.
- 사용자 저장 및 설정 파일, 작업 트리, 기존 ZIP 5개, 기존 원격 브랜치가 전후 일치했습니다. DarkLegion 전용 Screenmanager 화면 값 7종 외에 Unity 세션 관련 값 4종이 자동 변경됐습니다. 해당 4종은 화면 기록 승인 범위 밖으로 분류했으며 수동 복원은 수행하지 않았습니다. PM 판단이 필요합니다.
- 원격 Core/Design 성공을 그대로 계승했습니다. PR Draft/OPEN, Issue OPEN, HOLD 유지.

```text
[QA-VSYNC] phase=apply pid=21832 frame=2676 requested=True actual=1
[QA-VSYNC] phase=apply pid=21832 frame=2908 requested=False actual=0
[QA-VSYNC] phase=startup pid=9356 frame=1 requested=False actual=0
```
