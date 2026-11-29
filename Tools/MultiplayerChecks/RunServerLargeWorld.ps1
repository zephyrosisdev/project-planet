param([string]$Config=(Join-Path $PSScriptRoot 'server.json'),[ValidateRange(1,1000)][double]$Multiplier=100,[string]$ServerExe=(Join-Path $PSScriptRoot 'SyntheticFrontServer.exe'),[switch]$PrepareOnly,[switch]$EnableHunger)
$ErrorActionPreference='Stop'
if([double]::IsNaN($Multiplier)-or[double]::IsInfinity($Multiplier)){throw 'Multiplier must be finite'}
$source=(Resolve-Path -LiteralPath $Config).Path
$settings=Get-Content -Raw -LiteralPath $source|ConvertFrom-Json
$tag=$Multiplier.ToString('R',[Globalization.CultureInfo]::InvariantCulture).Replace('.','_')
$suffix='-large-'+$tag
foreach($key in @('worldId','instanceId')){if($settings.$key -notmatch '^[A-Za-z0-9_-]+$' -or ($settings.$key+$suffix).Length -gt 64){throw "Choose a shorter letters/numbers/hyphens/underscores $key in the source config"}}
$world=$settings.worldId+$suffix;$instance=$settings.instanceId+$suffix
$output=Join-Path (Split-Path -Parent $source) (([IO.Path]::GetFileNameWithoutExtension($source))+'.large-'+$tag+'.json')
if(Test-Path -LiteralPath $output){
    $existing=Get-Content -Raw -LiteralPath $output|ConvertFrom-Json
    if($existing.worldId -ne $world -or $existing.instanceId -ne $instance -or $existing.savePath -ne '' -or [double]$existing.systemSizeMultiplier -ne $Multiplier){throw 'Existing large-world configuration differs; it was left untouched. Use a separate source configuration for a different world.'}
}else{
    $settings.worldId=$world;$settings.instanceId=$instance;$settings.savePath='';$settings.displayName=($settings.displayName+' · Large '+$Multiplier+'x');$settings|Add-Member -NotePropertyName systemSizeMultiplier -NotePropertyValue $Multiplier -Force
    $settings|Add-Member -NotePropertyName hungerEnabled -NotePropertyValue $false -Force
    $settings|Add-Member -NotePropertyName thirstEnabled -NotePropertyValue $false -Force
    # Resolve the preset relative to the original config, which shares this directory.
    $settings|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $output -Encoding utf8
}
$launch=Get-Content -Raw -LiteralPath $output|ConvertFrom-Json
$launch|Add-Member -NotePropertyName allowTestTimeControls -NotePropertyValue $true -Force
$launch|Add-Member -NotePropertyName testTimeScale -NotePropertyValue 1 -Force
if($Multiplier -eq 100 -and $null -eq $launch.PSObject.Properties['terrainReliefMultiplier']){
    $launch|Add-Member -NotePropertyName terrainReliefMultiplier -NotePropertyValue 6.6
}
foreach($need in @('hungerEnabled','thirstEnabled')){
    if($null -eq $launch.PSObject.Properties[$need]){
        $launch|Add-Member -NotePropertyName $need -NotePropertyValue $false
    }
}
$launch|ConvertTo-Json -Depth 16|Set-Content -LiteralPath $output -Encoding utf8
if($PrepareOnly){Write-Output $output;exit 0}
if(!(Test-Path -LiteralPath $ServerExe)){throw 'Dedicated server executable missing'}
Write-Host "Starting world $world at $Multiplier`x planet scale. Terrain relief target: $($launch.terrainReliefMultiplier) (0 keeps the saved value)."
$extra=@()
if($EnableHunger){$extra+='-enable-hunger'}
Write-Host ("Hunger enabled: "+($launch.hungerEnabled -or $EnableHunger)+". Thirst enabled: "+$launch.thirstEnabled)
Write-Host 'Test clock enabled at 1x. Use numpad + / - in the client to change speed, up to 8x.'
& $ServerExe -batchmode -nographics -server-config $output -logFile - @extra
exit $LASTEXITCODE
