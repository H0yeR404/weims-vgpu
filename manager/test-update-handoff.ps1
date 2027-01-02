# SPDX-License-Identifier: GPL-2.0-or-later
# Exercises the real helper with mocked process boundaries; never invokes an installer.
param([string]$OutputDirectory = (Join-Path $env:TEMP ('weims-handoff-' + [guid]::NewGuid().ToString('N'))))
$ErrorActionPreference='Stop'
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
function Invoke-MockHandoff([string]$JobFile) {
    # The updater lock belongs to this fixture, even when Manager is running.
    $previous = $env:LOCALAPPDATA
    try {
        $env:LOCALAPPDATA = Join-Path $OutputDirectory 'mock-appdata'
        & "$PSScriptRoot/Weims.Manager/update-manager.ps1" -JobFile $JobFile
    } finally {
        $env:LOCALAPPDATA = $previous
    }
}
$global:weimsTestDestination = Join-Path $OutputDirectory 'mock installed'
$global:weimsTestLaunches = [Collections.Generic.List[object]]::new()
$installer = Join-Path $OutputDirectory 'mock-installer.exe'
Set-Content -LiteralPath $installer -Value 'not executable: mock fixture'
$jobFile = Join-Path $OutputDirectory 'job.json'
$now = [DateTime]::Now
@{pid=$PID; started=$now.ToUniversalTime().Ticks.ToString(); installer=$installer; sha256=(Get-FileHash $installer).Hash; destination=$global:weimsTestDestination; data=$OutputDirectory} | ConvertTo-Json | Set-Content $jobFile
Set-Content ($jobFile+'.commit') 'install'
$global:weimsTestManager=[pscustomobject]@{StartTime=$now;HasExited=$false}
$global:weimsTestManager | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value {param($timeout) return $true}
function Get-Process {
    param($Id,$Name,$ErrorAction)
    if ($Id) { return $global:weimsTestManager }
    if ($Name -contains 'qemu-system-x86_64' -and $Name -contains 'qemu-system-aarch64') { $global:weimsTestBoth = $true }
    if ($Name -contains 'Weims.Broker') {
        $global:weimsTestOtherBroker = $true
        return [pscustomobject]@{Path=(Join-Path $OutputDirectory 'stable/Weims.Broker.exe')}
    }
}
function Start-Process {
 param($FilePath,$ArgumentList,[switch]$PassThru,[switch]$Wait)
 $global:weimsTestLaunches.Add(@{file=$FilePath;arguments=$ArgumentList})
 if ($PassThru) {
  New-Item -ItemType Directory -Force $global:weimsTestDestination | Out-Null
  Set-Content -LiteralPath (Join-Path $global:weimsTestDestination 'Weims.Manager.exe') -Value 'mock manager'
  return [pscustomobject]@{ExitCode=0}
 }
}
Invoke-MockHandoff $jobFile
if ($global:weimsTestLaunches.Count -ne 2) {throw 'Installer and relaunch expected'}
if ($global:weimsTestLaunches[0].arguments -notlike '*/SILENT*/DIR="*mock installed"*') {throw 'Silent install arguments with spaced paths lost'}
if ($global:weimsTestLaunches[1].arguments -ne ('--data-dir "'+$OutputDirectory+'"')) {throw 'Profile not preserved during restart'}
if ([IO.File]::ReadAllText((Join-Path $global:weimsTestDestination 'profile-directory.txt')) -ne $OutputDirectory) {throw 'Profile not persisted for later shortcut launches'}
if (!(Test-Path ($jobFile+'.ready'))) {throw 'Readiness signal absent'}
$global:weimsTestLaunches.Clear()
$global:weimsTestManager.HasExited = $true
$cancelJob = Join-Path $OutputDirectory ('cancel-' + [guid]::NewGuid().ToString('N') + '.json')
Copy-Item -LiteralPath $jobFile -Destination $cancelJob
Invoke-MockHandoff $cancelJob
if ($global:weimsTestLaunches.Count -ne 0) {throw 'Uncommitted handoff must not install after manager exits'}
# Going back from a preview to a stable release: the stable channel is kept and the preview app uninstalled.
$preview = Join-Path $OutputDirectory 'mock preview'
New-Item -ItemType Directory -Force $preview | Out-Null
Set-Content -LiteralPath (Join-Path $preview 'Weims.Manager.exe') -Value 'mock preview manager'
$global:weimsTestUninstaller = Join-Path $preview 'unins000.exe'
Set-Content -LiteralPath $global:weimsTestUninstaller -Value 'mock uninstaller'
function Start-Process {
 param($FilePath,$ArgumentList,[switch]$PassThru,[switch]$Wait)
 $global:weimsTestLaunches.Add(@{file=$FilePath;arguments=$ArgumentList})
 if ($FilePath -eq $global:weimsTestUninstaller) { Remove-Item -LiteralPath (Join-Path (Split-Path $FilePath) 'Weims.Manager.exe'); return }
 if ($PassThru) {
  New-Item -ItemType Directory -Force $global:weimsTestDestination | Out-Null
  Set-Content -LiteralPath (Join-Path $global:weimsTestDestination 'Weims.Manager.exe') -Value 'mock manager'
  return [pscustomobject]@{ExitCode=0}
 }
}
$global:weimsTestManager.HasExited = $false
Set-Content -LiteralPath (Join-Path $OutputDirectory 'update-channel.txt') -Value 'preview' -NoNewline
$backJob = Join-Path $OutputDirectory ('back-' + [guid]::NewGuid().ToString('N') + '.json')
@{pid=$PID; started=$now.ToUniversalTime().Ticks.ToString(); installer=$installer; sha256=(Get-FileHash $installer).Hash; destination=$global:weimsTestDestination; data=$OutputDirectory; remove=$global:weimsTestUninstaller; channel='stable'} | ConvertTo-Json | Set-Content $backJob
Set-Content ($backJob+'.commit') 'install'
Invoke-MockHandoff $backJob
if ($global:weimsTestLaunches.Count -ne 3 -or $global:weimsTestLaunches[1].file -ne $global:weimsTestUninstaller -or $global:weimsTestLaunches[1].arguments -notlike '*/VERYSILENT*') {throw 'Installer, then the preview uninstaller, then relaunch expected'}
if ([IO.File]::ReadAllText((Join-Path $OutputDirectory 'update-channel.txt')) -ne 'stable') {throw 'Stable channel not kept after going back from a preview'}
if ((Get-Content -LiteralPath ($backJob + '.log') -Raw) -notlike '*preview app was uninstalled*') {throw 'Uninstallation of the preview not reported'}
if (!$global:weimsTestBoth -or !$global:weimsTestOtherBroker) {throw 'Missing dual QEMU or foreign broker check'}
Write-Output '11 handoff checks passed. Installer and process-launch boundaries were mocked; no software installed.'
