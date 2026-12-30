$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$dist=Join-Path $PSScriptRoot 'dist'
$work=Join-Path $PSScriptRoot '.build'
New-Item $dist,$work -Force -ItemType Directory | Out-Null
if(!(Test-Path '.\Zametki\mark.ico')){& '.\tools\Icon.ps1'}
dotnet publish .\Zametki\Zametki.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:QA=false -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=false -p:DebugType=none -o "$work\publish"
if($LASTEXITCODE){throw 'Publish failed'}
Copy-Item -LiteralPath "$work\publish\Zametki.exe" -Destination "$dist\Zametki.exe" -Force
$source=[IO.File]::OpenRead("$dist\Zametki.exe")
$file=[IO.File]::Create("$work\Payload.gz")
$gzip=New-Object IO.Compression.GZipStream($file,[IO.Compression.CompressionLevel]::Optimal)
try{$source.CopyTo($gzip)}finally{$gzip.Dispose();$source.Dispose();$file.Dispose()}
Get-Content -Path ".\LICENSE",".\Licenses\*.txt" -Encoding UTF8 | Set-Content -LiteralPath "$work\Notices.txt" -Encoding UTF8
$compiler="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$options=@('/nologo','/target:winexe','/platform:x64','/optimize+','/codepage:65001','/win32icon:Zametki\mark.ico','/r:Microsoft.CSharp.dll','/r:System.Windows.Forms.dll')
& $compiler @options '/define:REMOVE' "/out:$work\Uninstall.exe" 'Installer\Setup.cs'
if($LASTEXITCODE){throw 'Uninstaller compile failed'}
& $compiler @options "/resource:$work\Uninstall.exe,Uninstaller" "/resource:$work\Notices.txt,Notices" "/resource:$work\Payload.gz,Payload" "/out:$dist\Zametki-Setup.exe" 'Installer\Setup.cs'
if($LASTEXITCODE){throw 'Installer compile failed'}
. "$PSScriptRoot\Tests\Desktop.ps1"
$savedProfile=$env:ZAMETKI_TEST_HOME
try {
 $env:ZAMETKI_TEST_HOME=Join-Path $work ('smoke-'+[Guid]::NewGuid().ToString("N"))
 Invoke-DesktopTest "$dist\Zametki-Setup.exe" '--verify'
 Invoke-DesktopTest "$dist\Zametki.exe" '--smoke'
}finally{ $env:ZAMETKI_TEST_HOME=$savedProfile }
Copy-Item -Path ".\Licenses" -Destination $dist -Recurse -Force
Copy-Item -LiteralPath ".\LICENSE" -Destination $dist -Force
Get-FileHash "$dist\*.exe" | ForEach-Object {"$($_.Hash)  $([IO.Path]::GetFileName($_.Path))"} | Set-Content "$dist\SHA256.txt" -Encoding ASCII
Get-ChildItem "$dist\*.exe" | Select-Object Name,Length