param([switch]$Benchmark,[switch]$Gallery,[string]$OldTestProfile,[string]$OutFolder)
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
. "$PSScriptRoot\Desktop.ps1"
if(!$OutFolder){$OutFolder='clipboard-'+[Guid]::NewGuid().ToString("N")}
if($OutFolder -notmatch '^[a-zA-Z0-9_-]+$'){throw 'Use a new folder name'}
$root=Join-Path (Get-Location) ('.tests\'+$OutFolder)
if(Test-Path -LiteralPath $root){throw 'Use a fresh QA directory'}
New-Item $root -ItemType Directory -Force | Out-Null
dotnet publish Zametki -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:QA=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=false -o "$root\app"
if($LASTEXITCODE){throw 'QA build failed'}
function Invoke-BoardCase([string]$profile,[string]$mode) {
    $env:ZAMETKI_TEST_HOME=Join-Path $root $profile
    try { Invoke-DesktopTest "$root\app\Zametki.exe" $mode }
    finally { if(Test-Path "$env:ZAMETKI_TEST_HOME\checks.log"){Get-Content "$env:ZAMETKI_TEST_HOME\checks.log" -Encoding UTF8 -Tail 10} }
}
if($OldTestProfile){
    $path=(Resolve-Path -LiteralPath $OldTestProfile).Path
    if(!$path.StartsWith((Resolve-Path '.tests').Path+'\', [StringComparison]::OrdinalIgnoreCase)){throw 'Only isolated .tests fixtures are accepted'}
    New-Item "$root\upgrade" -ItemType Directory | Out-Null
    foreach($part in 'library.db','settings.json'){Copy-Item -LiteralPath (Join-Path $path $part) -Destination "$root\upgrade"}
    Invoke-BoardCase 'upgrade' '--clip-upgrade'
}
New-Item "$root\collision" -ItemType Directory | Out-Null
Set-Content -LiteralPath "$root\collision\settings.json" -Value '{"Keys":{"global":"Ctrl+Alt+V"}}' -Encoding ASCII
Invoke-BoardCase 'collision' '--clip-collision'
Invoke-BoardCase 'write' '--clip-write'
Invoke-BoardCase 'history' '--clip-history'
Invoke-BoardCase 'history' '--clip-history-resume'
Invoke-BoardCase 'scenarios' '--clip-tests'
Invoke-BoardCase 'scenarios' '--clip-resume'
Invoke-BoardCase 'peer' '--clip-peer'
if($Gallery){
    $env:ZAMETKI_SCREENS=Join-Path (Get-Location) 'Screens\clipboard'
    Invoke-BoardCase 'screens' '--clip-screens'
}
if($Benchmark){
    foreach($sample in '100k','million','mixed'){Invoke-BoardCase $sample ('--clip-bench-'+$sample)}
}
Write-Output $root
