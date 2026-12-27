# Installs, updates and uninstalls PDF Tool for the current user, without showing any windows.
# It changes your own PATH and Start menu, then puts them back. Meant for GitHub Actions.
param([string]$Setup, [string]$Exe)
$ErrorActionPreference = 'Stop'
$Setup = (Resolve-Path $Setup).Path
$folder = Join-Path $env:LOCALAPPDATA 'Programs\PDF Tool'
$shortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\PDF Tool.lnk'
if (Test-Path $folder) { throw "PDF Tool is already installed in $folder. Uninstall it first." }

function Check([string]$What, [bool]$Ok) {
    if (-not $Ok) { throw "FAILED: $What" }
    Write-Host "ok  $What"
}
function RunQuietly([string]$File, [string[]]$More) {
    $process = Start-Process $File -ArgumentList (@('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') + $More) -Wait -PassThru
    Check "$(Split-Path $File -Leaf) $More returns 0" ($process.ExitCode -eq 0)
}
# Unexpanded, so that a changed %VARIABLE% entry would be noticed.
function UserPath { "$((Get-Item 'HKCU:\Environment').GetValue('Path', '', 'DoNotExpandEnvironmentNames'))".TrimEnd(';') }
function TimesOnPath { @((UserPath) -split ';' | Where-Object { $_ -eq $folder }).Count }

$before = UserPath

RunQuietly $Setup
Check 'installs the same program as the portable one' ((Get-FileHash "$folder\pdftool.exe").Hash -eq (Get-FileHash $Exe).Hash)
Check 'installs the licenses' ((Test-Path "$folder\licenses\THIRD-PARTY.md") -and (Get-ChildItem "$folder\licenses\*-OFL.txt").Count -eq 5)
Check 'adds a Start menu shortcut' (Test-Path $shortcut)
Check 'is on the PATH once' ((TimesOnPath) -eq 1)
$help = & "$folder\pdftool.exe" help
Check 'the installed program runs' ($LASTEXITCODE -eq 0 -and $help[0] -match 'PDF Tool')

RunQuietly $Setup
Check 'installing again keeps one PATH entry' ((TimesOnPath) -eq 1)
RunQuietly $Setup '/TASKS=""'
Check 'turning the PATH option off removes the entry' ((UserPath) -eq $before)
RunQuietly $Setup '/TASKS="path"'
Check 'turning it on again adds it' ((TimesOnPath) -eq 1)

RunQuietly "$folder\unins000.exe"
Check 'uninstalling removes the program' (-not (Test-Path "$folder\pdftool.exe"))
Check 'uninstalling removes the shortcut' (-not (Test-Path $shortcut))
Check 'uninstalling leaves the PATH as it was' ((UserPath) -eq $before)
exit 0
