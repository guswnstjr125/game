# 같은 시드 목록으로 5개 정책을 병렬 실행한다.
# 출력은 QA 저장과 사용자 저장 밖이어야 한다.
param(
    [Parameter(Mandatory = $true)][string]$OutDir,
    [int]$Count = 10,
    [int]$MaxFloor = 1,
    [long]$Seed = 2026
)

$ErrorActionPreference = "Stop"
$full = [System.IO.Path]::GetFullPath($OutDir)
$blocked = @(
    [System.IO.Path]::GetFullPath("C:\DarkLegion-QA"),
    [System.IO.Path]::GetFullPath((Join-Path $env:USERPROFILE "AppData\LocalLow\DefaultCompany\DarkLegion")),
    [System.IO.Path]::GetFullPath((Join-Path $env:USERPROFILE "AppData\LocalLow\DarkLegion\DarkLegion"))
)
# 연결 폴더(junction·심볼릭 링크)를 거친 경로는 실제 위치로 풀어서 비교한다. 폴더를 만들기 전에 확인한다.
function Resolve-RealPath([string]$path) {
    for ($links = 0; $links -lt 32; $links++) {
        $at = [System.IO.Path]::GetPathRoot($path)
        $next = $null
        foreach ($part in $path.Substring($at.Length).Split([char[]]'\', [System.StringSplitOptions]::RemoveEmptyEntries)) {
            $at = Join-Path $at $part
            $item = Get-Item -LiteralPath $at -Force -ErrorAction SilentlyContinue
            if ($item -and $item.LinkType -and $item.Target) {
                $target = [System.IO.Path]::Combine((Split-Path -Parent $at), @($item.Target)[0])
                $next = [System.IO.Path]::GetFullPath($target.TrimEnd('\') + '\' + $path.Substring($at.Length).TrimStart('\'))
                break
            }
        }
        if (-not $next) { return $path }
        $path = $next
    }
    return $null
}
$realFull = Resolve-RealPath $full
if (-not $realFull) {
    Write-Error "출력 경로의 연결 폴더를 풀 수 없습니다: $full"
    exit 3
}
foreach ($root in @($blocked) + @($blocked | ForEach-Object { Resolve-RealPath $_ } | Where-Object { $_ })) {
    foreach ($candidate in @($full, $realFull)) {
        if ($candidate.Equals($root, [System.StringComparison]::OrdinalIgnoreCase) -or
            $candidate.StartsWith($root.TrimEnd('\') + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
            Write-Error "QA 저장과 사용자 저장에는 쓰지 않습니다: $full"
            exit 3
        }
    }
}
New-Item -ItemType Directory -Force -Path $full | Out-Null
$dll = Join-Path (Resolve-Path (Join-Path $PSScriptRoot "..")).Path "tools\dotnet\DarkLegion.Sim\bin\Release\net8.0\DarkLegion.Sim.dll"
if (-not (Test-Path $dll)) {
    $dll = Join-Path (Get-Location) "tools\dotnet\DarkLegion.Sim\bin\Release\net8.0\DarkLegion.Sim.dll"
}
if (-not (Test-Path $dll)) {
    Write-Error "빌드된 시뮬레이터가 없습니다: $dll"
    exit 3
}
$policies = @("nec-bot", "common-v1", "class-v1", "greedy", "random")
$procs = @()
$commands = @()
foreach ($pol in $policies) {
    $json = Join-Path $full "$pol.json"
    $csv = Join-Path $full "$pol.csv"
    $log = Join-Path $full "$pol.log"
    $err = Join-Path $full "$pol.err"
    $arg = @(
        $dll, "--class", "ALL", "--seed", "$Seed", "--count", "$Count",
        "--scope", "floor", "--max-floor", "$MaxFloor", "--policy", $pol, "--metrics",
        "--output", $json, "--csv", $csv
    )
    $commands += ($arg -join " ")
    $procs += Start-Process -FilePath "dotnet" -ArgumentList $arg -RedirectStandardOutput $log -RedirectStandardError $err -PassThru -WindowStyle Hidden
}
Wait-Process -InputObject $procs
$results = @()
$toolError = $false
for ($i = 0; $i -lt $policies.Count; $i++) {
    $procs[$i].Refresh()
    $code = $procs[$i].ExitCode
    $tail = ""
    $log = Join-Path $full ($policies[$i] + ".log")
    if (Test-Path $log) {
        $lines = Get-Content $log -Tail 1
        if ($lines) { $tail = [string]$lines }
    }
    if ($null -eq $code -and $tail -match "exit=(\d+)") { $code = [int]$Matches[1] }
    if ($code -eq 3) { $toolError = $true }
    $results += [ordered]@{
        policy = $policies[$i]
        exitCode = $code
        totals = $tail
        command = $commands[$i]
    }
}
$manifest = [ordered]@{
    seedStart = $Seed
    seedEnd = $Seed + $Count - 1
    countPerClass = $Count
    classes = @("NEC", "ELE", "BEA", "HOL")
    policies = $policies
    maxFloor = $MaxFloor
    scope = "floor"
    metrics = $true
    expectedRuns = 4 * $Count * $policies.Count
    results = $results
}
$manifest | ConvertTo-Json -Depth 6 | Set-Content -Encoding utf8 (Join-Path $full "manifest.json")
if ($toolError) { exit 3 }
exit 0
