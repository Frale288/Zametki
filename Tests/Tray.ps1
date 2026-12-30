param([string]$PreviousProfile,[string]$Folder)
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
. "$PSScriptRoot\Desktop.ps1"
if(!$Folder){$Folder='tray-'+[Guid]::NewGuid().ToString('N')}
if($Folder -notmatch '^[a-zA-Z0-9_-]+$'){throw 'Invalid folder'}
$root=Join-Path (Get-Location) ('.tests\'+$Folder)
if(Test-Path -LiteralPath $root){throw 'Use a fresh test folder'}
New-Item -ItemType Directory -Path $root | Out-Null
dotnet publish Zametki -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:QA=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=false -o "$root\app"
if($LASTEXITCODE){throw 'QA build failed'}
$env:ZAMETKI_SCREENS=Join-Path (Get-Location) 'Screens\tray'
function Invoke-TrayScenario([string]$caseName,[string]$mode){
    $env:ZAMETKI_TEST_HOME=Join-Path $root $caseName
    try{Invoke-DesktopTest "$root\app\Zametki.exe" $mode}
    finally{
        if(Test-Path "$env:ZAMETKI_TEST_HOME\checks.log"){
            Get-Content "$env:ZAMETKI_TEST_HOME\checks.log" -Encoding UTF8 -Tail 6
        }
    }
}
if($PreviousProfile){
    $path=(Resolve-Path -LiteralPath $PreviousProfile).Path
    if(!$path.StartsWith((Resolve-Path '.tests').Path+'\', [StringComparison]::OrdinalIgnoreCase)){throw 'Use the synthetic 1.1.0 test fixture'}
    New-Item "$root\upgrade" -ItemType Directory | Out-Null
    foreach($part in 'library.db','settings.json','Clipboard'){Copy-Item -LiteralPath (Join-Path $path $part) -Destination "$root\upgrade" -Recurse}
    Invoke-TrayScenario 'upgrade' '--clip-tray-upgrade'
}
Invoke-TrayScenario 'matrix' '--clip-tray'
Invoke-TrayScenario 'matrix' '--clip-tray-resume'
Invoke-TrayScenario 'scenarios' '--clip-tests'
Invoke-TrayScenario 'scenarios' '--clip-resume'
Invoke-TrayScenario 'peer' '--clip-peer'
Invoke-TrayScenario 'notes' '--checks'
Invoke-TrayScenario 'draft' '--draft-stop'
Invoke-TrayScenario 'draft' '--resume'
Write-Output $root