# MS-07 CLOSURE-QA-01 FIX-03

PM REVIEW REQUIRED — MS-07 CLOSURE-QA-01 FIX-03 EVIDENCE INCOMPLETE

실제 S05 및 S03 동작 검증은 통과했습니다. 보호 항목에 예외 범위 밖 Unity 자동 기록이 남았고 S03 ON 시점의 설정 JSON 개별 원본은 보존하지 못했습니다. S03 ON의 실제 엔진 적용은 PID 및 프레임이 표시된 getter 로그로 검증했습니다.

summary.md에 사용자 승인, 후보 해시, 실제 결과 및 원격 증거를 기록했습니다. Windows 대화형 세션에서 정상 마우스 입력으로 조작했습니다. TEMP/TMP를 S05-ON, S05-OFF, S03별 새 폴더로 지정하고 -darkLegionQa로 실제 저장 하위 경로 DarkLegion-Player-QA/6cb99920을 사용했습니다. 재실행 시 해당 시나리오 경로를 유지했습니다. 기존 PlayMode 18/18, Core 3,254/0/1, Design 2,560/0 및 원격 CI를 계승했습니다. S01, S02, S04, S06은 기존 증거를 계승합니다.

## 보호 비교

- 게임 저장 및 설정의 보호 경로 파일 해시 전후 일치. 사용자 작업 트리와 원격 브랜치 목록 전후 일치. Player 후보 각각 232개 파일 해시 전후 일치. 기존 증거 ZIP 5개 해시 전후 일치. 보호 Ruleset 28813968 active.
- HKCU Software/DarkLegion/DarkLegion 화면 설정의 정상 변경 7종. Width 1280 → 2560, Height 720 → 1440, Fullscreen mode 3 → 1, Window X 89 → 0, Window Y 80 → 0, Native RefreshRate numerator 60000 → 60, denominator 1001 → 1. 기존 신규 QA 설정의 Borderless 기본값으로 시작한 정상 Player 기록입니다.
- 별도 Unity 자동 변경 4종. unity.player_session_count 63 → 68, unity.player_sessionid와 unity_connect.mega_session_id 및 unity_connect.session_id 갱신. 실제 세션 식별값은 제외했습니다. 신규 실행 5회와 세션 수 증가가 일치합니다. 화면 설정 승인 범위 밖이므로 보호 실패로 기록하며 수동 복원은 수행하지 않았습니다. 재발 방지를 위해 후속 실행은 별도 승인 QA 계정에서 세션 값을 격리하거나 PM과 사용자에게 자동 기록 범위 판단을 받는 것이 필요합니다. 제품 결함이나 게임 저장 손상은 관측되지 않았습니다. MS-07 승인 판단은 PM·사용자에게 남습니다.
- 시스템·드라이버 설정 변경 작업 없음. 제품·시험·공식 데이터 변경, 재빌드, 새 CI, Commit 및 Push 없음.

## 증거

graphics-new에 실제 캡처 10종을 저장했습니다. OFF 전투 캡처 왼쪽에는 커서가 가리킨 예상 피해 툴팁이 표시됩니다. 자동 안내 본문과 다른 UI이며 이후 설정 진입·수동 안내·재활성화를 정상 수행했습니다. 기존 화면 7종은 FIX01/graphics에 포함했고 보스 원본 기준은 46c5de69입니다. 최종 그래픽 독립 검수는 PM 대기입니다.

S03 로그와 종료 코드, OFF·재실행 원본 설정을 포함합니다. ON 시점 JSON은 EVIDENCE GAP이며 기대값을 복제해 원본으로 사용하지 않았습니다. 필요 시 격리 QA 계정에서 ON 적용 직후 settings.json을 읽기 전용으로 보관하는 집중 검증만 수행하면 됩니다. 기존 전체 런, 기존 예외, HOLD 및 후속 책임은 유지합니다.
