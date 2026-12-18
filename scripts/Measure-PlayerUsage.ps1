param(
    [Parameter(Mandatory = $true)][ValidatePattern('^[A-Za-z0-9._-]+$')][string]$Label,
    [ValidateRange(2, 300)][int]$Seconds = 30,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot '..\artifacts\Performance' }
$player = @(Get-Process -Name BiliLite -ErrorAction Stop)
if ($player.Count -ne 1) { throw 'Exactly one BiliLite process must be running.' }
$rootId = $player[0].Id
$processIds = @($rootId)
$allProcesses = @(Get-CimInstance Win32_Process | Select-Object ProcessId, ParentProcessId)
do {
    $before = $processIds.Count
    $processIds = @($processIds + @($allProcesses | Where-Object { $processIds -contains $_.ParentProcessId } | ForEach-Object { [int]$_.ProcessId }) | Sort-Object -Unique)
} while ($before -ne $processIds.Count)
$logicalProcessors = [Environment]::ProcessorCount
$dwmIds = @(Get-Process dwm -ErrorAction SilentlyContinue | ForEach-Object Id)
$rows = [System.Collections.Generic.List[object]]::new()
$previousCpu = $null
$previousTime = $null

# GPU counters include the player and its WebView children. DWM is separate because
# XAML composition can run there; it also includes unrelated desktop activity.
Get-Counter -Counter '\GPU Engine(*)\Utilization Percentage', '\GPU Process Memory(*)\Dedicated Usage', '\GPU Process Memory(*)\Shared Usage' -SampleInterval 1 -MaxSamples ($Seconds + 1) | ForEach-Object {
    $sample = $_
    $processes = @($processIds | ForEach-Object { Get-Process -Id $_ -ErrorAction SilentlyContinue })
    $cpu = ($processes | Measure-Object CPU -Sum).Sum
    $gpu3d = 0.0; $gpuDecode = 0.0; $dwm3d = 0.0; $dedicated = 0.0; $shared = 0.0
    foreach ($counter in $sample.CounterSamples) {
        if ($counter.Status -ne 0 -or $counter.InstanceName -notmatch '^pid_(\d+)_') { continue }
        $counterProcessId = [int]$Matches[1]
        if ($counter.InstanceName -match '_engtype_3d$' -and $dwmIds -contains $counterProcessId) { $dwm3d += $counter.CookedValue }
        if ($processIds -notcontains $counterProcessId) { continue }
        if ($counter.Path -match 'utilization percentage$') {
            if ($counter.InstanceName -match '_engtype_3d$') { $gpu3d += $counter.CookedValue }
            if ($counter.InstanceName -match '_engtype_videodecode$') { $gpuDecode += $counter.CookedValue }
        } elseif ($counter.Path -match 'dedicated usage$') { $dedicated += $counter.CookedValue }
        elseif ($counter.Path -match 'shared usage$') { $shared += $counter.CookedValue }
    }
    if ($null -ne $previousCpu) {
        $elapsed = ($sample.Timestamp - $previousTime).TotalSeconds
        $rows.Add([pscustomobject]@{
            Time = $sample.Timestamp.ToString('o')
            CpuPercent = 100 * ($cpu - $previousCpu) / $elapsed / $logicalProcessors
            Gpu3dPercent = $gpu3d
            GpuDecodePercent = $gpuDecode
            Dwm3dPercent = $dwm3d
            WorkingSetMB = ($processes | Measure-Object WorkingSet64 -Sum).Sum / 1MB
            PrivateBytesMB = ($processes | Measure-Object PrivateMemorySize64 -Sum).Sum / 1MB
            GpuDedicatedMB = $dedicated / 1MB
            GpuSharedMB = $shared / 1MB
        })
    }
    $previousCpu = $cpu
    $previousTime = $sample.Timestamp
}

$summary = [ordered]@{}
foreach ($metric in @('CpuPercent', 'Gpu3dPercent', 'GpuDecodePercent', 'Dwm3dPercent', 'WorkingSetMB', 'PrivateBytesMB', 'GpuDedicatedMB', 'GpuSharedMB')) {
    $values = @($rows | ForEach-Object { $_.$metric } | Sort-Object)
    $summary[$metric] = [ordered]@{
        Mean = [Math]::Round(($values | Measure-Object -Average).Average, 3)
        P95 = [Math]::Round($values[[Math]::Max(0, [Math]::Ceiling($values.Count * 0.95) - 1)], 3)
        Max = [Math]::Round($values[-1], 3)
    }
}
$result = [ordered]@{
    Label = $Label
    Version = (Get-AppxPackage -Name '5422.502643927C6AD').Version
    ProcessIds = $processIds
    LogicalProcessors = $logicalProcessors
    Samples = $rows.Count
    Summary = $summary
    Rows = $rows
}
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$path = Join-Path $OutputDirectory ($Label + '.json')
$result | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $path -Encoding UTF8
$summary | ConvertTo-Json -Depth 4
Write-Output "Saved: $path"
