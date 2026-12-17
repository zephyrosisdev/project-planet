[CmdletBinding()]
param(
    [string]$Client = 'Builds/WindowsClient/SyntheticFront.exe',
    [string]$OutputDirectory,
    [ValidateRange(1,100000)][int]$Count = 100,
    [ValidateRange(60,900)][int]$TimeoutSeconds = 300,
    [switch]$OnFirst
)

$ErrorActionPreference = 'Stop'
$clientPath = (Resolve-Path -LiteralPath $Client).Path
if (!$OutputDirectory) {
    $root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
    $outputName = 'standalone-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,6)
    $OutputDirectory = Join-Path $root (Join-Path 'TestResults/Planetary/ProceduralSettlements' $outputName)
}
$output = [IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($output) | Out-Null

function Invoke-SettlementVariant([string]$Label) {
    $reportPath = Join-Path $output "$Label.json"
    $logPath = Join-Path $output "$Label.log"
    if ((Test-Path -LiteralPath $reportPath) -or (Test-Path -LiteralPath $logPath)) {
        throw "The $Label report or log already exists in $output. Use a fresh output directory."
    }
    $arguments = @('-batchmode','-logFile',('"' + $logPath + '"'),
        '-survival-settlement-benchmark',('"' + $reportPath + '"'),$Label,$Count)
    $player = Start-Process -FilePath $clientPath -WorkingDirectory ([IO.Path]::GetDirectoryName($clientPath)) `
        -ArgumentList $arguments -WindowStyle Hidden -PassThru
    try {
        if (!$player.WaitForExit($TimeoutSeconds * 1000)) {
            $player.Kill()
            throw "The $Label player run exceeded $TimeoutSeconds seconds. See $logPath."
        }
        if (!(Test-Path -LiteralPath $reportPath)) {
            throw "The $Label player exited with code $($player.ExitCode) before writing its report. See $logPath."
        }
        $report = Get-Content -Raw -LiteralPath $reportPath | ConvertFrom-Json
        if ($player.ExitCode -ne 0 -or $report.status -ne 'PASS') {
            throw "The $Label fixture failed. See $reportPath and $logPath."
        }
        return $report
    } finally {
        $player.Dispose()
    }
}

if ($OnFirst) {
    $settlements = Invoke-SettlementVariant 'on'
    $control = Invoke-SettlementVariant 'off'
} else {
    $control = Invoke-SettlementVariant 'off'
    $settlements = Invoke-SettlementVariant 'on'
}
foreach ($key in 'seed','targetSite','requested','gpu','gpuApi') {
    if ($control.$key -ne $settlements.$key) { throw "The standalone pair differs on $key." }
}
if ($control.scenarios.Count -ne $settlements.scenarios.Count) { throw 'Scenario counts differ.' }

$rows = foreach ($baseline in $control.scenarios) {
    $sample = @($settlements.scenarios | Where-Object name -eq $baseline.name)
    if ($sample.Count -ne 1) { throw "No unique settlement sample for $($baseline.name)." }
    $sample = $sample[0]
    [pscustomobject]@{
        scenario = $baseline.name
        controlMedianMs = $baseline.medianMs
        settlementMedianMs = $sample.medianMs
        controlP95Ms = $baseline.p95Ms
        settlementP95Ms = $sample.p95Ms
        controlP99Ms = $baseline.p99Ms
        settlementP99Ms = $sample.p99Ms
        controlPeakUnityAllocatedBytes = $baseline.peakUnityAllocatedBytes
        settlementPeakUnityAllocatedBytes = $sample.peakUnityAllocatedBytes
        controlPeakManagedBytes = $baseline.peakManagedBytes
        settlementPeakManagedBytes = $sample.peakManagedBytes
        controlGraphicsDriverBytes = $baseline.graphicsDriverBytes
        settlementGraphicsDriverBytes = $sample.graphicsDriverBytes
    }
}
[pscustomobject]@{ gpu=$settlements.gpu; scope=$settlements.scope; requested=$Count; sites=$settlements.sites; onFirst=$OnFirst.IsPresent; scenarios=@($rows) } |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $output 'comparison.json')
$rows | Format-Table scenario,controlMedianMs,settlementMedianMs,controlP95Ms,settlementP95Ms -AutoSize
Write-Output "Raw measurements and logs are in $output"

