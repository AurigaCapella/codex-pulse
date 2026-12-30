#requires -Version 7.4
# Run in a fresh PowerShell process. No Windows UI or real Codex home required.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$files = Get-ChildItem (Join-Path $root 'source') -Filter '*.cs' -File

$temp = [IO.Directory]::CreateTempSubdirectory("pulse-fixture-")
try {
    $generated = Join-Path $temp.FullName 'DashboardAssets.cs'
    [IO.File]::WriteAllText($generated, (& "$root/source/Assets.ps1"))
    Add-Type -Path (@($files.FullName) + $generated) -CompilerOptions '/unsafe'
    $data = @'
{"timestamp":"2026-12-29T15:59:57Z","type":"session_meta","payload":{"id":"fixture"}}
{"timestamp":"2026-12-29T15:59:58Z","type":"turn_context","payload":{"turn_id":"A","model":"requested"}}
{"timestamp":"2026-12-29T15:59:59Z","type":"event_msg","payload":{"type":"token_count","info":{"last_token_usage":{"total_tokens":5},"total_token_usage":{"total_tokens":105}}}}
{"timestamp":"2026-12-29T16:00:00Z","type":"token_usage_record","payload":{"turn_id":"A","response_id":"r1","response_model":"actual","usage":{"total_tokens":7},"thread_token_usage":{"total_tokens":112}}}
{"timestamp":"2026-12-29T16:00:01Z","type":"event_msg","payload":{"type":"token_count","info":{"last_token_usage":{"total_tokens":7},"total_token_usage":{"total_tokens":112}}}}
{"timestamp":"2026-12-29T16:00:02Z","type":"event_msg","payload":{"type":"token_count","info":{"last_token_usage":{"total_tokens":4},"total_token_usage":{"total_tokens":116}}}}
'@
    foreach ($dir in 'sessions','archived_sessions') {
        $sub = $temp.CreateSubdirectory($dir)
        [IO.File]::WriteAllText((Join-Path $sub.FullName 'rollout-test.jsonl'),$data + [char]10)
    }
    $scriptPath = Join-Path $root 'tools/Get-PulseUsage.ps1'
    $opts = @{CodexHome=$temp.FullName;TimeZone='+08:00';Now='2026-12-30T04:00:00Z';Json=$true}
    $one = & $scriptPath @opts -Date '2026-12-30' | ConvertFrom-Json
    $all = & $scriptPath @opts -Last24h | ConvertFrom-Json
    $week = & $scriptPath @opts -Last7d | ConvertFrom-Json
    $range = & $scriptPath @opts -From '2026-12-29' -To '2026-12-30' | ConvertFrom-Json
    if ($one.total.total_tokens -ne 11 -or $one.models.Count -ne 2 -or
        $one.models[0].model -ne 'actual' -or $one.models[0].total_tokens -ne 7 -or
        $one.diagnostics.duplicates -lt 4 -or $all.total.total_tokens -ne 16 -or
        $week.total.total_tokens -ne 16 -or $range.total.total_tokens -ne 16) { throw 'Unexpected report' }
    'Managed compilation and four synthetic windows passed.'
} finally {
    $temp.Delete($true)
}
