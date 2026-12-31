$runner=Join-Path $PSScriptRoot '..\.build\DesktopRun11.exe'
function Invoke-DesktopTest([string]$FileName,[string]$Mode) {
    # Separate desktops still compete for global shortcuts and the same probe executables.
    $gate=[Threading.Mutex]::new($false,'Local\Zametki.DesktopChecks')
    $acquired=$false
    try {
        try { $acquired=$gate.WaitOne([TimeSpan]::FromMinutes(35)) }
        catch [Threading.AbandonedMutexException] { $acquired=$true }
        if(!$acquired){throw 'Timed out waiting for another desktop test to finish'}
        Invoke-DesktopTestCore $FileName $Mode
    } finally {
        if($acquired){$gate.ReleaseMutex()}
        $gate.Dispose()
    }
}
function Invoke-DesktopTestCore([string]$FileName,[string]$Mode) {
    $source=Join-Path $PSScriptRoot 'Host\DesktopRun.cs'
    if(!(Test-Path -LiteralPath $runner) -or (Get-Item $source).LastWriteTimeUtc -gt (Get-Item $runner).LastWriteTimeUtc) {
        New-Item -ItemType Directory -Force -Path (Split-Path $runner -Parent) | Out-Null
        & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /platform:x64 /codepage:65001 "/out:$runner" $source
        if($LASTEXITCODE){throw 'Isolated desktop launcher build failed'}
    }
    if($Mode -in '--clip-native','--clip-peer'){
        New-Item -Path $env:ZAMETKI_TEST_HOME -ItemType Directory -Force | Out-Null
        $probe=Join-Path $PSScriptRoot 'Host\ProbeEditor.cs'
        $output=Join-Path $PSScriptRoot '..\.build\ProbeEditor.exe'
        & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /codepage:65001 "/out:$output" /r:System.Windows.Forms.dll /r:System.Drawing.dll $probe
        if($LASTEXITCODE){throw 'Private editor build failed'}
    }
    if($Mode -in '--clip-tray','--outside-before','--smoke'){
        New-Item -Path $env:ZAMETKI_TEST_HOME -ItemType Directory -Force | Out-Null
        $probe=Join-Path $PSScriptRoot 'Host\OutsideProbe.cs'
        $output=Join-Path $PSScriptRoot '..\.build\OutsideProbe.exe'
        & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /codepage:65001 "/out:$output" /r:System.Windows.Forms.dll /r:System.Drawing.dll $probe
        if($LASTEXITCODE){throw 'Outside editor build failed'}
    }
    & $runner $FileName $Mode
    if($LASTEXITCODE){throw "Isolated run failed $Mode, exit $LASTEXITCODE"}
}
