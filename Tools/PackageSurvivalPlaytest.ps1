param([Parameter(Mandatory=$true)][string]$ClientSource,[Parameter(Mandatory=$true)][string]$ServerSource,[switch]$Zip,[switch]$IncludeTestClock,[switch]$IncludeWeatherTrace,[ValidateRange(0,1000)][int]$WorldScale=0,[switch]$FreshWorld)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$clientSourcePath=(Resolve-Path -LiteralPath $ClientSource).Path
$serverSourcePath=(Resolve-Path -LiteralPath $ServerSource).Path
if(Test-Path -LiteralPath (Join-Path $clientSourcePath 'graphics-probe-only')){throw 'Package the normal client, not a graphics diagnostic fixture'}
$targets=@(@{name='Client';source=$clientSourcePath;exe='SyntheticFront.exe'},@{name='Server';source=$serverSourcePath;exe='SyntheticFrontServer.exe'})
foreach($target in $targets){
    $dataName=[IO.Path]::GetFileNameWithoutExtension($target.exe)+'_Data'
    $requiredFiles=@($target.exe,'UnityPlayer.dll')
    if(Test-Path -LiteralPath (Join-Path $target.source 'CoreCLR') -PathType Container){
        $target.assembly='Managed/Assembly-CSharp.dll'
        $requiredFiles+='CoreCLR/native/coreclr.dll'
    }else{
        $target.assembly=$dataName+'/Managed/Assembly-CSharp.dll'
    }
    foreach($required in ($requiredFiles+$target.assembly)){
        if(!(Test-Path -LiteralPath (Join-Path $target.source $required) -PathType Leaf)){throw "Incomplete $($target.name) build: $required"}
    }
}
$clientAssembly=Join-Path $clientSourcePath ($targets[0].assembly)
if([Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($clientAssembly)).Contains('SurvivalSessionProbe')){throw 'The client contains opt-in session diagnostics; use the normal client build'}
if($IncludeWeatherTrace -and ![Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($clientAssembly)).Contains('WeatherHistory')){throw 'Weather recording requires a WeatherTraceClient build'}
$packageName='Playtest-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')
$freshSave=$FreshWorld -or (Test-Path -LiteralPath (Join-Path (Split-Path -Parent $clientSourcePath) 'fresh-playtest-world') -PathType Leaf)
$playtestWorld=$packageName.ToLowerInvariant()
$publishRoot=Join-Path $taskRoot 'Builds'
$published=[IO.Path]::GetFullPath((Join-Path $publishRoot $packageName))
$output=[IO.Path]::GetFullPath((Join-Path $taskRoot ('TestResults/Builds/Packaging/'+$packageName)))
$workspacePrefix=$taskRoot.TrimEnd([IO.Path]::DirectorySeparatorChar)+[IO.Path]::DirectorySeparatorChar
if(!$published.StartsWith($workspacePrefix,[StringComparison]::OrdinalIgnoreCase) -or !$output.StartsWith($workspacePrefix,[StringComparison]::OrdinalIgnoreCase)){throw 'Playtest packaging paths must stay inside the project'}
if((Test-Path -LiteralPath $output) -or (Test-Path -LiteralPath $published)){throw 'Playtest output already exists'}
[IO.Directory]::CreateDirectory($output)|Out-Null
$protocol=[regex]::Match((Get-Content -LiteralPath (Join-Path $taskRoot 'Assets/MassiveArmy/Runtime/Industrial/IndustrialMultiplayer.cs') -Raw),'const int Protocol=(\d+)');if(!$protocol.Success){throw 'Could not identify the source protocol'}
$content=[regex]::Match((Get-Content -LiteralPath (Join-Path $taskRoot 'Assets/MassiveArmy/Runtime/Industrial/IndustrialMultiplayer.cs') -Raw),'const string Content="([^"]+)"');if(!$content.Success){throw 'Could not identify the source content version'}
$manifest=@{protocol=[int]$protocol.Groups[1].Value;content=$content.Groups[1].Value;createdUtc=[DateTime]::UtcNow.ToString('o');intendedUse='Two-player development playtest';capacity='100-player and full gameplay capacity are unvalidated';performance='Survival 60 FPS acceptance is unvalidated; RTS/army benchmarks are retired';artifacts=@()}
foreach($target in $targets){
    $destination=Join-Path $output $target.name;[IO.Directory]::CreateDirectory($destination)|Out-Null
    $dataName=[IO.Path]::GetFileNameWithoutExtension($target.exe)+'_Data'
    $runtimeDlls=@(Get-ChildItem -LiteralPath $target.source -Filter '*.dll' -File|ForEach-Object {$_.Name})
    foreach($name in (@($target.exe,'UnityCrashHandler64.exe','MonoBleedingEdge','CoreCLR','Managed','D3D12','survival-only','world-preset.example.json',$dataName)+$runtimeDlls)){$source=Join-Path $target.source $name;if(Test-Path -LiteralPath $source){Copy-Item -LiteralPath $source -Destination $destination -Recurse}}
    Copy-Item -LiteralPath (Join-Path $taskRoot 'Documentation/MULTIPLAYER_PLAYTEST.md') -Destination (Join-Path $destination 'README.md')
    Copy-Item -LiteralPath (Join-Path $taskRoot 'Documentation/SHARED_WORLD_PRESETS.md') -Destination $destination
    $validation=Join-Path $taskRoot 'Documentation/SURVIVAL_NATURE_VALIDATION.md'
    if(Test-Path -LiteralPath $validation){
        $validationText=Get-Content -LiteralPath $validation -Raw
        $preview=[regex]::Match($validationText,'!\[Rendered forest benchmark\]\(([^)]+)\)')
        if($preview.Success){$previewPath=Join-Path (Split-Path -Parent $validation) $preview.Groups[1].Value;if(Test-Path -LiteralPath $previewPath){Copy-Item -LiteralPath $previewPath -Destination (Join-Path $destination 'forest-preview.png');$validationText=$validationText.Replace($preview.Groups[1].Value,'forest-preview.png')}}
        $validationText|Set-Content -LiteralPath (Join-Path $destination 'SURVIVAL_NATURE_VALIDATION.md') -Encoding utf8
    }
    if($target.name -eq 'Client' -and $IncludeWeatherTrace){Copy-Item -LiteralPath (Join-Path $taskRoot 'Tools/MultiplayerChecks/RunWeatherTrace.bat') -Destination (Join-Path $destination 'RunWeatherTrace.bat')}
    if($target.name -eq 'Client'){
        $launcherSource=Join-Path $taskRoot 'Tools/Launchers/RunSinglePlayer.bat'
        $launcherDestination=Join-Path $destination 'RunSinglePlayer.bat'
        $clientArgs=''
        if($freshSave){$clientArgs=" -survival-world $playtestWorld"}
        if($WorldScale -gt 0){
            $slot=if($freshSave){"$playtestWorld-${WorldScale}x"}else{"large-test-$WorldScale"}
            $clientArgs=" -survival-world $slot -planet-size-multiplier $WorldScale"
        }
        if($clientArgs){
            $launcher=Get-Content -LiteralPath $launcherSource -Raw
            $launcher.Replace(' %*', $clientArgs+' %*') | Set-Content -LiteralPath $launcherDestination -Encoding ascii -NoNewline
        }else{
            Copy-Item -LiteralPath $launcherSource -Destination $launcherDestination
        }
    }
    if($target.name -eq 'Server'){
        $config=Get-Content -LiteralPath (Join-Path $taskRoot 'Server/server.example.json') -Raw|ConvertFrom-Json
        $config.maxPlayers=2;$config.displayName='Friends Survival';$config.worldId='friends-survival';$config.instanceId='friends-1';$config.savePath=''
        if($WorldScale -gt 0){$config.systemSizeMultiplier=$WorldScale;$config.worldId="friends-survival-$($WorldScale)x";$config.instanceId="friends-$($WorldScale)x";$config.displayName="Friends Survival $($WorldScale)x"}
        if($freshSave){$config.worldId=$playtestWorld;$config.instanceId=$playtestWorld;$config.displayName='Seeded Settlements Playtest'}
        if($IncludeTestClock){$config.allowTestTimeControls=$true}
        $config|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $destination 'server.defaults.json') -Encoding utf8
        $launchers=Join-Path $taskRoot 'Tools/Launchers'
        Copy-Item -LiteralPath (Join-Path $launchers 'RunServer.bat'),(Join-Path $launchers 'RunServer.ps1') -Destination $destination
    }
    $assembly=Join-Path $destination $target.assembly
    $manifest.artifacts+=@{name=$target.name;executable=$target.exe;assemblySha256=(Get-FileHash -LiteralPath $assembly -Algorithm SHA256).Hash;executableSha256=(Get-FileHash -LiteralPath (Join-Path $destination $target.exe) -Algorithm SHA256).Hash}
}
$manifest|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $output 'build-manifest.json') -Encoding utf8
foreach($target in $targets){Copy-Item -LiteralPath (Join-Path $output 'build-manifest.json') -Destination (Join-Path $output ($target.name+'/build-manifest.json'))}
if($Zip){
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    foreach($target in $targets){
        $archive=Join-Path $output ($target.name+'.zip')
        [IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $output $target.name),$archive,[IO.Compression.CompressionLevel]::Optimal,$true)
        $hash=(Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
        "$hash  $($target.name).zip"|Set-Content -LiteralPath ($archive+'.sha256') -Encoding ascii
    }
}
# Publish only after the package and any requested archives are complete.
[IO.Directory]::CreateDirectory($publishRoot)|Out-Null
Move-Item -LiteralPath $output -Destination $published
Write-Output $published
