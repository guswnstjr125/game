# PM 잔여 검수

- PM-F01. ON 실제 getter는 PID 21832 프레임 2676에서 1, OFF는 같은 PID 프레임 2908에서 0, OFF 재실행은 PID 9356 프레임 1에서 0입니다. 해당 ON 시점 JSON과 S03 ON 설정 이미지 원본은 보존되지 않았습니다. 기존 PlayMode의 설정 저장·적용 단언, [저장 UI 소스](https://github.com/guswnstjr125/game/blob/2135ae273840387fef105f1768c08b74e466c7c4/DarkLegion/Assets/_Project/Scripts/UI/RunScreenController.Settings.cs), OFF·재실행 JSON은 저장 경로의 보완 증거입니다. 해당 시점의 디스크 기록은 미확인입니다.
- PM-F02. HKCU/Software/DarkLegion/DarkLegion. 기존 세션 값 4개가 변경됐습니다. 카운터 63→68은 Player 5회 실행과 일치합니다. 세 식별값은 비공개입니다. FIX-03에서 보호 대상 게임 저장 및 설정 해시가 일치했습니다. 다른 프로그램 및 시스템 전체 영향은 계측하지 않았습니다. 수동 레지스트리 변경·복원은 없었습니다. 이 기록은 화면 설정 승인 범위를 벗어났으며 PM 검수 및 사용자 판단이 남습니다.
- 후보 2135ae273840387fef105f1768c08b74e466c7c4, Unity 6000.3.29f1 Windows x64 Mono. 각 232개 파일 해시가 FIX-03 전후 일치했습니다. 상호 차이는 Assembly-CSharp.dll과 boot.config의 자동 build-guid이며 패치는 기존 적용 후 실제 getter를 읽습니다. 공식 PR에는 계측이 없습니다. inheritance에 빌드 옵션과 파일별 해시가 있습니다.
- ON 안내를 닫고 입력을 재개한 사실은 기존 관찰 기록에 있습니다. 별도 ON 닫기 이미지는 보존되지 않았습니다. 기존 보스 원본은 46c5de69이며 보스 화면 경로는 S05 조건식 수정 범위에 포함되지 않습니다.
