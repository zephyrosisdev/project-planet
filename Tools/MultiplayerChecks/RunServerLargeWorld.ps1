param(
    [string]$Config=(Join-Path $PSScriptRoot 'server.json'),
    [ValidateRange(1,1000)][double]$Multiplier=100,
    [string]$ServerExe=(Join-Path $PSScriptRoot 'SyntheticFrontServer.exe'),
    [switch]$PrepareOnly,
    [switch]$EnableHunger
)

$ErrorActionPreference='Stop'
$logPath=$null
try {
    if([double]::IsNaN($Multiplier)-or[double]::IsInfinity($Multiplier)){throw 'Multiplier must be finite'}
    $source=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Config)
    $folder=Split-Path -Parent $source
    $logPath=Join-Path $folder 'server-startup.log'
    $tag=$Multiplier.ToString('R',[Globalization.CultureInfo]::InvariantCulture).Replace('.','_')
    $suffix='-large-'+$tag
    $output=Join-Path $folder (([IO.Path]::GetFileNameWithoutExtension($source))+'.large-'+$tag+'.json')
    $sourceExists=Test-Path -LiteralPath $source -PathType Leaf
    $existing=Test-Path -LiteralPath $output -PathType Leaf

    if(!$PrepareOnly -and !(Test-Path -LiteralPath $ServerExe -PathType Leaf)){
        throw "Dedicated server executable missing: $ServerExe. Keep the executable and its companion files together."
    }
    $defaultConfigName=[IO.Path]::GetFileName($source) -ieq 'server.json'
    if(!$sourceExists -and !$existing -and $defaultConfigName){
        $defaults=Join-Path $folder 'server.defaults.json'
        if(Test-Path -LiteralPath $defaults -PathType Leaf){
            # A bundled template seeds a fresh installation without replacing live settings.
            [IO.File]::Copy($defaults,$source,$false)
            $sourceExists=$true
        }
    }
    if(!$sourceExists -and (!$existing -or !$defaultConfigName)){
        throw "Server configuration missing: $source. Extract the complete Server.zip and run RunServer.bat. Keep your server configuration files when updating."
    }

    if($sourceExists){
        $settings=Get-Content -Raw -LiteralPath $source | ConvertFrom-Json
        foreach($key in 'worldId','instanceId'){
            if($settings.$key -notmatch '^[A-Za-z0-9_-]+$' -or ($settings.$key+$suffix).Length -gt 64){
                throw "Choose a shorter letters/numbers/hyphens/underscores $key in the source config"
            }
        }
        $world=$settings.worldId+$suffix
        $instance=$settings.instanceId+$suffix
    }

    if($existing){
        $launch=Get-Content -Raw -LiteralPath $output | ConvertFrom-Json
        if([double]$launch.systemSizeMultiplier -ne $Multiplier -or
            ($sourceExists -and ($launch.worldId -ne $world -or $launch.instanceId -ne $instance))){
            throw "The existing large-world configuration at $output differs from the requested world or scale. It was left untouched. Check the world and instance IDs before retrying."
        }
        if(!$sourceExists){Write-Host "Using existing configuration $output"}
    }else{
        $launch=$settings
        $launch.worldId=$world
        $launch.instanceId=$instance
        $launch.savePath=''
        $launch.displayName=$settings.displayName+' - Large '+$Multiplier+'x'
        $launch | Add-Member -NotePropertyName systemSizeMultiplier -NotePropertyValue $Multiplier -Force
        $launch | Add-Member -NotePropertyName hungerEnabled -NotePropertyValue $false -Force
        $launch | Add-Member -NotePropertyName thirstEnabled -NotePropertyValue $false -Force
    }

    if($sourceExists){
        $launch | Add-Member -NotePropertyName adminPlayerIds -NotePropertyValue $settings.adminPlayerIds -Force
    }
    $launch | Add-Member -NotePropertyName allowTestTimeControls -NotePropertyValue $true -Force
    $launch | Add-Member -NotePropertyName testTimeScale -NotePropertyValue 1 -Force
    if($Multiplier -eq 100 -and $null -eq $launch.PSObject.Properties['terrainReliefMultiplier']){
        $launch | Add-Member -NotePropertyName terrainReliefMultiplier -NotePropertyValue 6.6
    }
    foreach($need in 'hungerEnabled','thirstEnabled'){
        if($null -eq $launch.PSObject.Properties[$need]){
            $launch | Add-Member -NotePropertyName $need -NotePropertyValue $false
        }
    }
    $launch | ConvertTo-Json -Depth 16 | Set-Content -LiteralPath $output -Encoding utf8
    if($PrepareOnly){Write-Output $output;exit 0}

    $startup="Starting world $($launch.worldId) at $Multiplier`x planet scale. Terrain relief target: $($launch.terrainReliefMultiplier) (0 keeps the saved value)."
    Write-Host $startup
    $extra=@()
    if($EnableHunger){$extra+='-enable-hunger'}
    Write-Host ("Hunger enabled: "+($launch.hungerEnabled -or $EnableHunger)+". Thirst enabled: "+$launch.thirstEnabled)
    Write-Host 'Test clock enabled at 1x. Use numpad + / - in the client to change speed, up to 8x.'
    Write-Host "Startup log: $logPath"

    # Windows PowerShell can surface native stderr as an error record. Keep streaming it
    # and report the actual exit code once Unity finishes.
    $ErrorActionPreference='Continue'
    $LASTEXITCODE=$null
    & $ServerExe -batchmode -nographics -server-config $output -logFile - @extra 2>&1 | Tee-Object -FilePath $logPath -ErrorAction Stop
    $result=$LASTEXITCODE
    $ErrorActionPreference='Stop'
    if($null -eq $result){throw "Windows could not run the dedicated server executable at $ServerExe"}
    if($result -ne 0){
        $message="Dedicated server exited with code $result. See $logPath."
        Write-Host $message -ForegroundColor Red
        Add-Content -LiteralPath $logPath -Value $message
    }
    exit $result
}catch {
    $message="Server startup failed: $($_.Exception.Message)"
    Write-Host $message -ForegroundColor Red
    if(!$PrepareOnly -and $logPath -and (Test-Path -LiteralPath (Split-Path -Parent $logPath) -PathType Container)){
        try{Set-Content -LiteralPath $logPath -Value $message -Encoding utf8}catch{Write-Host "Could not write startup log: $($_.Exception.Message)"}
    }
    exit 1
}
