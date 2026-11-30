param(
    [Parameter(Mandatory)][string]$Sts2Dir,
    [Parameter(Mandatory)][string]$PackageDir,
    [ValidateSet('standard', 'dread', 'blitz', 'resume', 'shop')][string]$Mode = 'standard',
    [string]$Seed,
    [string]$Profile,
    [string]$ResultsDir = ([IO.Path]::GetTempPath())
)

$ErrorActionPreference = 'Stop'
if (!$Seed) { $Seed = if ($Mode -eq 'standard') { 'TYPINGQA10' } else { '1' } }
$Sts2Dir = (Resolve-Path -LiteralPath $Sts2Dir).Path
$PackageDir = (Resolve-Path -LiteralPath $PackageDir).Path
if ($Mode -eq 'resume' -and !$Profile) { throw 'Resume requires a copy of an offline QA profile (default/1).' }
if ($Profile) { $Profile = (Resolve-Path -LiteralPath $Profile).Path }
$work = (New-Item -ItemType Directory -Path (Join-Path $ResultsDir ("typing-$Mode-" + [guid]::NewGuid()))).FullName
$game = (New-Item -ItemType Directory -Path (Join-Path $work 'game')).FullName
Write-Output "QA directory $work"

try {
    foreach ($name in @('data_sts2_windows_x86_64','SlayTheSpire2.exe','SlayTheSpire2.pck','release_info.json','crashpad_handler.exe')) {
        Copy-Item -LiteralPath (Join-Path $Sts2Dir $name) -Destination $game -Recurse
    }
    Get-ChildItem -LiteralPath $Sts2Dir -File -Filter '*.dll' | Copy-Item -Destination $game
    $typing = New-Item -ItemType Directory -Path "$game/mods/typing" -Force
    Copy-Item -LiteralPath "$PackageDir/typing.dll","$PackageDir/typing.json" -Destination $typing.FullName
    $probe = New-Item -ItemType Directory -Path "$game/mods/TypingRunCheck"
    & dotnet build "$PSScriptRoot/TypingRunCheck.csproj" -c Release "-p:Sts2Dir=$Sts2Dir" -p:NuGetAudit=false
    if ($LASTEXITCODE -ne 0) { throw 'QA probe build failed' }
    Copy-Item -LiteralPath "$PSScriptRoot/bin/Release/net9.0/TypingRunCheck.dll" -Destination $probe.FullName
    @{id='TypingRunCheck';name='Isolated run check';version='1.0.0';author='QA';has_dll=$true;has_pck=$false;affects_gameplay=$false} |
        ConvertTo-Json | Set-Content "$($probe.FullName)/TypingRunCheck.json"
    @'
[application]
config/use_custom_user_dir=true
config/custom_user_dir_name="TypingFullRunQA"
[sentry]
config/dsn=""
config/auto_init=false
'@ | Set-Content "$game/override.cfg"

    $save = New-Item -ItemType Directory -Path "$work/appdata/TypingFullRunQA/default/1" -Force
    if ($Profile) {
        Copy-Item -LiteralPath "$Profile/modded" -Destination $save.FullName -Recurse
    }
    $entries = foreach ($id in 'typing','TypingRunCheck') { @{ id=$id; is_enabled=$true; source='mods_directory' } }
    @{ schema_version=8; language='eng'; fullscreen=$false; fps_limit=60; volume_master=0; skip_intro_logo=$true;
       seen_ea_disclaimer=$true; mod_settings=@{ mods_enabled=$true; mod_list=@($entries) } } |
        ConvertTo-Json -Depth 6 | Set-Content "$($save.FullName)/settings.save"
    $log = Join-Path $work 'game.log'
    $trace = Join-Path $work 'trace.log'
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = Join-Path $game 'SlayTheSpire2.exe'
    $start.WorkingDirectory = $game
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    foreach ($var in 'APPDATA','LOCALAPPDATA','TEMP','TMP') {
        $start.Environment[$var] = (New-Item -ItemType Directory -Force (Join-Path $work $var.ToLowerInvariant())).FullName
    }
    $start.Environment.Remove('SteamAppId') | Out-Null
    $start.Environment.Remove('SteamGameId') | Out-Null
    $start.Environment['SENTRY_DSN'] = ''
    $start.Environment['TYPING_QA_MODE'] = $Mode
    $start.Environment['TYPING_QA_SEED'] = $Seed
    $start.Environment['TYPING_QA_TRACE'] = $trace
    foreach ($arg in @('--headless','--audio-driver','Dummy','--force-steam=off','--log-file',$log)) { $start.ArgumentList.Add($arg) }
    $p = [Diagnostics.Process]::Start($start)
    try {
        if (!$p.WaitForExit(27 * 60000)) {
            $p.Kill($true)
            $p.WaitForExit()
            throw 'Game did not finish within 27 minutes'
        }
        $marker = switch ($Mode) {
            'resume' { 'TYPING_RESUME_PASS' }
            'shop' { 'TYPING_SHOP_PASS' }
            default { 'Victory! Run completed and returned to main menu' }
        }
        if ($p.ExitCode -ne 0 -or !(Select-String -LiteralPath $log -SimpleMatch $marker -Quiet)) { throw "Run failed. See $log" }
        Write-Output "Passed $Mode. See $log"
    } finally { $p.Dispose() }
} finally {
    if ((Resolve-Path -LiteralPath $game).Path -eq [IO.Path]::Combine($work, 'game')) {
        Remove-Item -LiteralPath $game -Recurse -Force
    }
}
