param([string]$Name='after')
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$dir=Join-Path (Get-Location) ('.tests\gallery-'+$Name)
$env:ZAMETKI_SCREENS=Join-Path (Get-Location) ('Screens\'+$Name)
$env:ZAMETKI_TEST_HOME=Join-Path $dir ([Guid]::NewGuid().ToString("N"))
dotnet build .\Zametki -c Release -p:QA=true -o "$dir\app"
if($LASTEXITCODE){throw 'build failed'}
. "$PSScriptRoot\Desktop.ps1"
Invoke-DesktopTest "$dir\app\Zametki.exe" '--screens'
Get-Content "$env:ZAMETKI_TEST_HOME\checks.log" -Tail 1
