param([string]$Out='.tests\run',[int]$Cold=11,[switch]$SkipSeed,[switch]$SkipBench,[switch]$SingleFile,[switch]$NotesOnly)
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$root=[IO.Path]::GetFullPath((Join-Path (Get-Location) $Out))
if(!(Test-Path -LiteralPath $root)){New-Item $root -ItemType Directory | Out-Null}
if($SingleFile){
 dotnet publish Zametki -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:QA=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=false -o "$root\app"
}else{dotnet build Zametki -c Release -p:QA=true -o "$root\app"}
if($LASTEXITCODE){throw 'build failed'}
function Invoke-Check([string]$Profile,[string]$Mode) {
  $env:ZAMETKI_TEST_HOME=Join-Path $root $Profile
  . "$PSScriptRoot\Desktop.ps1"
  try { Invoke-DesktopTest "$root\app\Zametki.exe" $Mode } catch { if(Test-Path "$env:ZAMETKI_TEST_HOME\failed.log"){Get-Content "$env:ZAMETKI_TEST_HOME\failed.log" -Encoding UTF8}; throw }
  Get-Content -LiteralPath "$env:ZAMETKI_TEST_HOME\checks.log" -Encoding UTF8 -Tail 1
}
$crash='draft-'+[Guid]::NewGuid().ToString("N")
Invoke-Check $crash '--draft-stop'
Invoke-Check $crash '--resume'
Invoke-Check ("cases-"+[Guid]::NewGuid().ToString("N")) '--checks'
if(!$SkipBench){
 $dataset=if($NotesOnly){'notes'}else{'mixed'}
 $env:ZAMETKI_NOTES_ONLY=if($NotesOnly){'1'}else{'0'}
 if(!$SkipSeed){Invoke-Check $dataset '--seed'}
 for($i=0;$i -lt $Cold;$i++){Invoke-Check $dataset '--cold'}
 Invoke-Check $dataset '--bench'
 Get-Content "$root\$dataset\checks.log" -Encoding UTF8
}
