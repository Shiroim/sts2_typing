param(
    [Parameter(Mandatory)][string]$Sts2Dir,
    [Parameter(Mandatory)][string]$Godot,
    [Parameter(Mandatory)][string]$TypingDll,
    [string]$ModConfigDll,
    [string]$ResultsDir = (Join-Path ([IO.Path]::GetTempPath()) ("typing-checks-" + [guid]::NewGuid()))
)

$ErrorActionPreference = 'Stop'
$Sts2Dir = (Resolve-Path -LiteralPath $Sts2Dir).Path
$Godot = (Resolve-Path -LiteralPath $Godot).Path
$TypingDll = (Resolve-Path -LiteralPath $TypingDll).Path
if ($ModConfigDll) { $ModConfigDll = (Resolve-Path -LiteralPath $ModConfigDll).Path }
$ResultsDir = (New-Item -ItemType Directory -Force $ResultsDir).FullName

function Test-Suite($name, $project, $marker, $configDll) {
    $path = Split-Path -Parent (Join-Path $PSScriptRoot $project)
    $log = Join-Path $ResultsDir "$name.log"
    if (Test-Path -LiteralPath $log) { $log = Join-Path $ResultsDir ("$name-" + [guid]::NewGuid() + '.log') }
    $loadedDll = Join-Path $path '.godot/mono/temp/bin/Debug/typing.dll'
    if ((Get-FileHash -LiteralPath $loadedDll).Hash -ne (Get-FileHash -LiteralPath $TypingDll).Hash) {
        throw "$name copied a different typing.dll"
    }
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = $Godot
    $start.UseShellExecute = $false
    $start.WorkingDirectory = $path
    $start.Environment['APPDATA'] = (New-Item -ItemType Directory -Force (Join-Path $ResultsDir "$name-profile")).FullName
    $start.Environment.Remove('TYPING_TEST_MODCONFIG_DLL') | Out-Null
    if ($configDll) { $start.Environment['TYPING_TEST_MODCONFIG_DLL'] = $configDll }
    foreach ($arg in @('--headless', '--path', $path, '--log-file', $log, '--quit-after', '1500')) {
        $start.ArgumentList.Add($arg)
    }
    $process = [Diagnostics.Process]::Start($start)
    try {
        if (!$process.WaitForExit(120000)) {
            $process.Kill($true)
            $process.WaitForExit()
            throw "$name timed out. See $log"
        }
        if ($process.ExitCode -ne 0 -or !(Select-String -LiteralPath $log -Pattern "^$marker$" -Quiet)) {
            throw "$name failed. See $log"
        }
    } finally { $process.Dispose() }
}

$suites = @(
    @{ Name='ui'; Project='ui/UiChecks.csproj'; Marker='UI_CHECKS_PASS' },
    @{ Name='network'; Project='network/TypingNetworkRegression.csproj'; Marker='TYPING_NETWORK_PASS' },
    @{ Name='items'; Project='items/ItemsChecks.csproj'; Marker='TYPING_ITEMS_PASS' }
)
foreach ($suite in $suites) {
    & dotnet build (Join-Path $PSScriptRoot $suite.Project) "-p:Sts2Dir=$Sts2Dir" "-p:TypingDll=$TypingDll" -p:NuGetAudit=false
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $($suite.Project)" }
    Test-Suite $suite.Name $suite.Project $suite.Marker
    if ($suite.Name -eq 'ui' -and $ModConfigDll) {
        Test-Suite 'ui-modconfig' $suite.Project $suite.Marker $ModConfigDll
    }
}
Write-Output "Passed all requested suites. Logs in $ResultsDir"
