param(
    [string]$Config,
    [switch]$EnableHunger,
    [switch]$DisableHunger,
    [switch]$DisableThirst,
    [switch]$EnableTestClock
)

$ErrorActionPreference = 'Stop'
$launchConfig = $null
try {
    $serverExe = Join-Path $PSScriptRoot 'SyntheticFrontServer.exe'
    if (!(Test-Path -LiteralPath $serverExe -PathType Leaf)) {
        throw "Dedicated server executable missing: $serverExe"
    }

    if (!$Config) {
        $Config = Join-Path $PSScriptRoot 'server.json'
        $defaults = Join-Path $PSScriptRoot 'server.defaults.json'
        if (!(Test-Path -LiteralPath $Config) -and (Test-Path -LiteralPath $defaults -PathType Leaf)) {
            [IO.File]::Copy($defaults, $Config, $false)
        }
    }
    $configPath = (Resolve-Path -LiteralPath $Config).ProviderPath
    Set-Location -LiteralPath $PSScriptRoot

    $configFolder = Split-Path -Parent $configPath
    $logPath = Join-Path $configFolder 'server-startup.log'
    $effectiveConfig = $configPath
    if ($DisableHunger -or $DisableThirst -or $EnableTestClock) {
        $settings = Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json
        if ($settings -isnot [pscustomobject]) { throw "Expected a JSON object in $configPath" }
        if ($DisableHunger) { $settings | Add-Member -NotePropertyName hungerEnabled -NotePropertyValue $false -Force }
        if ($DisableThirst) { $settings | Add-Member -NotePropertyName thirstEnabled -NotePropertyValue $false -Force }
        if ($EnableTestClock) { $settings | Add-Member -NotePropertyName allowTestTimeControls -NotePropertyValue $true -Force }
        # Keep relative preset paths in the original config directory.
        $launchConfig = Join-Path $configFolder ('.server-launch-' + [guid]::NewGuid().ToString('N') + '.json')
        [IO.File]::WriteAllText($launchConfig, ($settings | ConvertTo-Json -Depth 100))
        $effectiveConfig = $launchConfig
    }
    $serverArgs = @('-batchmode', '-nographics', '-server-config', $effectiveConfig, '-logFile', '-')
    if ($EnableHunger) { $serverArgs += '-enable-hunger' }
    Write-Host "Starting dedicated server with $configPath"
    Write-Host "Startup log: $logPath"

    # Unity can write to stderr during normal startup. Stream both outputs and use its exit code.
    $ErrorActionPreference = 'Continue'
    $LASTEXITCODE = $null
    & $serverExe @serverArgs 2>&1 | Tee-Object -FilePath $logPath -ErrorAction Stop
    $result = $LASTEXITCODE
    if ($null -eq $result) { throw "Windows could not start $serverExe" }
    if ($result -ne 0) { Write-Host "Dedicated server exited with code $result. See $logPath." }
    exit $result
} catch {
    Write-Host "Server startup failed: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
} finally {
    if ($launchConfig) { Remove-Item -LiteralPath $launchConfig -ErrorAction SilentlyContinue }
}
