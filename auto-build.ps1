# Watches the source files and, after every change, closes WinTune, builds it and starts it again.
# Started by auto-build.bat (as administrator). Close the window to stop it.
$ErrorActionPreference = 'Continue'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'
$env:VSLANG = '1033'
$env:PreferredUILang = 'en-US'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root
$src = Join-Path $root 'src'
$log = Join-Path $root 'build.log'
$status = Join-Path $root 'build-status.txt'

function Get-Stamp {
    $files = Get-ChildItem -Path $src -Recurse -File -Include *.cs, *.xaml, *.csproj, *.json, *.props -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -notmatch '\\(obj|bin)\\' }
    ($files | Measure-Object -Property LastWriteTimeUtc -Maximum).Maximum.Ticks.ToString() + '/' + $files.Count
}

function Build-And-Start {
    Write-Host ''
    Write-Host ('[' + (Get-Date -Format 'HH:mm:ss') + '] Change found. Closing WinTune and building...') -ForegroundColor Cyan
    # WinTune can take a moment to release dist\WinTune.exe: up to 3 attempts.
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        Get-Process -Name 'WinTune' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 2
        & dotnet publish 'src\WinTune\WinTune.csproj' -c Release -r win-x64 --self-contained true `
            -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o 'dist' *> $log
        if ($LASTEXITCODE -eq 0) { break }
        Write-Host ('Attempt ' + $attempt + ' failed.') -ForegroundColor DarkYellow
    }
    if ($LASTEXITCODE -ne 0) {
        'FAILED ' + (Get-Date -Format 's') | Set-Content $status
        Write-Host 'Build FAILED. Errors:' -ForegroundColor Red
        Select-String -Path $log -Pattern 'error' | Select-Object -First 8 | ForEach-Object { Write-Host $_.Line }
        return
    }

    'OK ' + (Get-Date -Format 's') | Set-Content $status
    Write-Host 'Build OK. Starting WinTune.' -ForegroundColor Green
    Start-Process -FilePath (Join-Path $root 'dist\WinTune.exe')
}

Write-Host 'WinTune auto-build is running. Every change in the src folder rebuilds and restarts WinTune.' -ForegroundColor Yellow
Write-Host 'Close this window to stop.'
$last = Get-Stamp
Build-And-Start
$last = Get-Stamp

while ($true) {
    Start-Sleep -Seconds 2
    $now = Get-Stamp
    if ($now -ne $last) {
        # Wait until the files stop changing (several files are written one after another).
        do {
            $last = $now
            Start-Sleep -Seconds 3
            $now = Get-Stamp
        } while ($now -ne $last)
        Build-And-Start
        $last = Get-Stamp
    }
}
