#requires -Version 7.4
[CmdletBinding(DefaultParameterSetName='Rolling')]
param(
    [Parameter(ParameterSetName='Rolling')][switch]$Last24h,
    [Parameter(ParameterSetName='Week',Mandatory)][switch]$Last7d,
    [Parameter(ParameterSetName='Day',Mandatory)][string]$Date,
    [Parameter(ParameterSetName='Range',Mandatory)][string]$From,
    [Parameter(ParameterSetName='Range',Mandatory)][string]$To,
    [string]$CodexHome = $env:CODEX_HOME,
    [string]$TimeZone = 'local',
    [string]$Now,
    [switch]$Json
)
$ErrorActionPreference = 'Stop'
if (-not ('PulseHistory' -as [type])) {
    $source = Join-Path $PSScriptRoot '../source'
    Add-Type -Path @((Join-Path $source 'Journal.cs'), (Join-Path $source 'History.cs'))
}
$mode = switch ($PSCmdlet.ParameterSetName) {
    'Rolling' { 'last24h' }
    'Week' { 'last7d' }
    'Day' { 'date' }
    'Range' { 'range' }
}
if ($Date) { $From = $Date }
if ($CodexHome) { $CodexHome = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($CodexHome) }
$r = [PulseHistory]::Query($CodexHome,$mode,$From,$To,$TimeZone,$Now)
if ($Json) {
    $r | ConvertTo-Json -Depth 6 -Compress
    return
}
"Local log tokens | $mode | $($r.window) | $TimeZone | as of $($r.as_of)"
'Not subscription quota. Blank counters indicate incomplete coverage.'
$rows = @($r.daily) + @($r.models) + @($r.total)
$rows | Format-Table @{n='Day';e={$_.date ?? 'SUM'}},@{n='Model';e={$_.model ?? 'ALL'}},
    @{n='Input';e={$_.input_tokens}},@{n='CacheRead';e={$_.cached_input_tokens}},
    @{n='Output';e={$_.output_tokens}},@{n='Reason';e={$_.reasoning_output_tokens}},
    @{n='Total';e={$_.total_tokens}},@{n='CacheWrite';e={$_.cache_write_input_tokens}} -AutoSize |
    Out-String -Width 4096
$r.diagnostics.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }
