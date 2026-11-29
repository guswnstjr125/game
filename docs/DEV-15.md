# DEV-15 Windows 빌드 데이터 자동 배포

Unity의 Windows 플레이어 빌드는 실행 파일 옆 DesignData에 내보내기 JSON 32개를 복사한다. 빌드 전 필수 파일을 검사하며 누락 경로와 파일명을 오류로 알린다. 에디터와 Windows 플레이어의 런타임 읽기 경로는 기존과 같다. DesignData 원본을 갱신해야 할 때는 저장소 루트에서 python tools/export_game_data.py를 실행한다.

## 빌드 및 배포

Unity 6000.3.29f1에서 Windows x64를 선택하고 저장소 외부의 새 출력 폴더로 빌드한다. 배치 실행 예시는 다음과 같다.

```powershell
$editor = 'C:\Program Files\Unity\Hub\Editor\6000.3.29f1\Editor\Unity.exe'
$project = 'C:\dl-dev10-12\DarkLegion'
$output = Join-Path $env:TEMP ('DarkLegion-Win64-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $output | Out-Null
& $editor -batchmode -quit -projectPath $project -buildTarget Win64 -buildWindows64Player (Join-Path $output 'DarkLegion.exe') -logFile (Join-Path $output 'build.log')
```

Windows에서 Unity 배치 작업이 끝나면 빌드 로그, 실행 파일 및 DesignData 폴더를 확인한다. 배포 시 실행 파일, Unity가 생성한 데이터와 런타임 파일 및 DesignData 폴더가 포함된 출력 폴더를 함께 전달한다.

## 검증과 인수인계

PowerShell에서 Unity 빌드 API 대역을 연결해 실제 배포 콜백을 실행했다. 내보내기 목록 및 출력 파일 32개의 이름과 SHA-256이 일치했고, 필수 JSON 누락 오류와 비Windows 건너뛰기를 확인했다.

다음 작업에서 Windows x64를 새 출력 폴더에 빌드해 Unity가 후처리를 실제 호출하는지 확인한다. 수동 복사 없이 플레이어를 격리된 TEMP 및 TMP와 -darkLegionQa로 실행해 첫 저장과 이어하기를 확인한다. 이번에는 Unity 전체 테스트, Windows 재빌드와 실제 실행을 이관했다.
