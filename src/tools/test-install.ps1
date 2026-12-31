# Installs, updates and removes the real app in a test folder, and tests portable use. Nothing goes to the internet
# and the real Start menu, Installed apps and Start with Windows are not touched. Windows appear for a moment: don't click.
# Exit code 0 = passed. The cases can run at the same time.
#   -Exe   the release exe    -Newer  the same app, built with a higher version number
param([Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$Newer, [ValidateSet('install', 'choices', 'portable', 'upgrade')][string]$Case = 'install')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$base = Join-Path ([IO.Path]::GetTempPath()) "sharemanager-test-$(Get-Random)"
$id = "data-$(Get-Random)"; $data = "$base\$id"; $own = "$base\download\shares.exe"
$installed = "$data installed\Roos Works Share Manager.exe"; $link = "$data shortcut.lnk"
$reg = "HKCU:\Software\RoosWorksShareManagerTest\$id"; $name = 'Roos Works Share Manager'
New-Item -ItemType Directory -Force $data, (Split-Path $own) | Out-Null
Copy-Item $Exe $own
Set-Content "$own`:Zone.Identifier" "[ZoneTransfer]`r`nZoneId=3"   # as if it was downloaded
$script:failed = 0
function Test-That($what, $ok) { "$(if ($ok) { 'ok   ' } else { 'FAIL ' }) $Case - $what"; if (-not $ok) { $script:failed++ } }
$A = [Windows.Automation.AutomationElement]; $T = [Windows.Automation.TreeScope]
function Find-Property($p, $v) { New-Object Windows.Automation.PropertyCondition($p, $v) }
# Not through the shell, because Windows then asks whether you trust a downloaded file.
function Open-App($file, $arguments = '') { $i = New-Object Diagnostics.ProcessStartInfo($file, $arguments); $i.UseShellExecute = $false; [Diagnostics.Process]::Start($i) }
function Get-App { Get-Process shares, $name -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$base*" } }
function Wait-For([scriptblock]$what, $seconds = 12) { $end = (Get-Date).AddSeconds($seconds); do { $r = & $what; if ($r) { return $r }; Start-Sleep -Milliseconds 200 } while ((Get-Date) -lt $end) }
function Get-Window { foreach ($p in Get-App) { $w = $A::RootElement.FindFirst($T::Children, (Find-Property $A::ProcessIdProperty $p.Id)); if ($w) { $w } } }
function Get-Item2($n) { foreach ($w in @(Get-Window)) { $w.FindFirst($T::Descendants, (Find-Property $A::NameProperty $n)) } }
function Get-Switch($n) { foreach ($w in @(Get-Window)) { $w.FindFirst($T::Descendants, (New-Object Windows.Automation.AndCondition((Find-Property $A::NameProperty $n), (Find-Property $A::ControlTypeProperty ([Windows.Automation.ControlType]::CheckBox))))) } }
function Test-On($n) { (Wait-For { Get-Switch $n }).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'On' }
function Push-Switch($n) { (Wait-For { Get-Switch $n }).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle(); Start-Sleep -Milliseconds 400 }
function Push-Item($n) {
    $e = Wait-For { Get-Item2 $n }; if (-not $e) { throw "Not on the screen: '$n'" }
    $p = $null
    if ($e.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref]$p)) { $p.Invoke() } else { $e.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select() }
    Start-Sleep -Milliseconds 300
}
function Close-Window { @(Wait-For { Get-Window })[0].GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close(); Start-Sleep 2 }
function Get-Run { (Get-ItemProperty "$reg\Run" -ErrorAction SilentlyContinue).$name }
function Get-Entry { Get-ItemProperty "$reg\Uninstall\$name" -ErrorAction SilentlyContinue }
function Save-Settings($extra) { "{$extra`"Language`":`"en`",`"Drives`":[{`"Letter`":`"V`",`"Name`":`"Test`",`"Path`":`"\\\\localhost\\C`$`",`"Mode`":`"Watch`",`"External`":true}]}" | Out-File "$data\settings.json" -Encoding ascii }   # External: is never really connected
$row = 'V: Test, Not connected'
$portable = 'Portable. Nothing is installed. The app only runs while its window is open.'
$env:SHAREMANAGER_TEST_ROOT = $data
try {
    if ($Case -eq 'install') {
        Save-Settings ''
        $null = Open-App $own; Push-Item 'Next'
        Test-That 'both switches are on by default' ((Test-On 'Run in the background') -and (Test-On 'Start with Windows'))
        Push-Item 'Install'
        Test-That 'the installed copy takes over and shows the drives' ((Wait-For { Get-Item2 $row }) -and @(Get-App).Count -eq 1 -and (Get-App).Path -eq $installed)
        Test-That 'same file, without the download mark' ((Get-FileHash $installed).Hash -eq (Get-FileHash $Exe).Hash -and -not (Get-Item $installed -Stream Zone.Identifier -ErrorAction SilentlyContinue))
        Test-That "starts with Windows: $(Get-Run)" ((Get-Run) -eq "`"$installed`" --tray")
        $e = Get-Entry; Test-That "in Installed apps: $($e.DisplayName) $($e.DisplayVersion), $($e.EstimatedSize) KB" ($e.DisplayName -eq $name -and $e.DisplayVersion -and $e.UninstallString -eq "`"$installed`" --uninstall")
        $s = (New-Object -ComObject WScript.Shell).CreateShortcut($link); Test-That 'shortcut in the Start menu' ((Test-Path $link) -and $s.TargetPath -eq $installed)
        Close-Window; Test-That 'closing the window: stays in the background' (@(Get-App).Count -eq 1 -and -not (Get-Window))
        $null = Open-App $own; Test-That 'opening the download again shows the installed app' ((Wait-For { Get-Item2 $row }) -and @(Get-App).Path -eq $installed)
        Get-App | Stop-Process -Force; Start-Sleep 1
        $null = Open-App $own; Test-That 'also when it was not running' ((Wait-For { Get-Item2 $row }) -and (Wait-For { @(Get-App).Count -eq 1 }) -and (Get-App).Path -eq $installed)
        Get-App | Stop-Process -Force; Start-Sleep 1
        Copy-Item $Newer $installed; $null = Open-App $installed '--tray'
        Test-That 'after an update: new version in Installed apps, starts without a window' ((Wait-For { (Get-Entry).DisplayVersion -eq ((Get-Item $Newer).VersionInfo.FileVersion -replace '\.0$') }) -and -not (Get-Window))
        $temp = @(Get-ChildItem $env:TEMP -Directory -Filter 'RoosWorksShareManager-update-*').FullName
        $u = Open-App $installed '--uninstall --quiet'; $done = $u.WaitForExit(30000)
        Test-That 'uninstall stops the running app' ($done -and -not (Get-App))
        Test-That 'uninstall leaves nothing: files, settings, shortcut, registry' (-not (Test-Path (Split-Path $installed)) -and -not (Test-Path $data) -and -not (Test-Path $link) -and -not (Get-Entry) -and -not (Get-Run))
        Get-ChildItem $env:TEMP -Directory -Filter 'RoosWorksShareManager-update-*' | Where-Object { $temp -notcontains $_.FullName } | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    }
    if ($Case -eq 'choices') {
        Save-Settings ''
        $null = Open-App $own; Push-Item 'Next'; Push-Switch 'Start with Windows'; Push-Item 'Install'
        Test-That 'installed without Start with Windows' ((Wait-For { Get-Item2 $row }) -and (Wait-For { @(Get-App).Count -eq 1 }) -and -not (Get-Run))
        Push-Item 'Settings'; Test-That 'Settings shows the choice' (-not (Test-On 'Start with Windows') -and (Test-On 'Run in the background'))
        Push-Switch 'Start with Windows'; Test-That 'can be turned on later' (Get-Run)
        Push-Switch 'Run in the background'; Test-That 'background off also turns off Start with Windows' (-not (Get-Run) -and -not (Test-On 'Start with Windows') -and -not (Get-Switch 'Start with Windows').Current.IsEnabled)
        Close-Window; Test-That 'background off: closing the window stops the app' (-not (Get-App))
        $null = Open-App $installed; Push-Item 'Settings'; Test-That 'remembered after a restart' (-not (Test-On 'Run in the background'))
        Push-Switch 'Run in the background'; Close-Window; Test-That 'background on again: stays' (@(Get-App).Count -eq 1)
    }
    if ($Case -eq 'portable') {
        Save-Settings ''
        $null = Open-App $own; Push-Item 'Next'; Push-Item $portable; Push-Item 'Start'
        Test-That 'portable starts from its own place' ((Wait-For { Get-Item2 $row }) -and (Get-App).Path -eq $own)
        Test-That 'nothing was installed' (-not (Test-Path "$data installed") -and -not (Test-Path $link) -and -not (Test-Path $reg))
        Test-That 'the list says it only checks while open' (Wait-For { Get-Item2 'Checked while the app is open' })
        Close-Window; Test-That 'closing the window stops the app, also with a watched drive' (-not (Get-App))
        $p = Open-App $own '--tray'; Test-That 'never starts in the background' ($p.WaitForExit(10000))
        $null = Open-App $own; Test-That 'does not ask again' (Wait-For { Get-Item2 $row })
        Push-Item 'Settings'; Test-That 'no background switches' (-not (Get-Switch 'Run in the background') -and -not (Get-Switch 'Start with Windows'))
        Push-Item 'Install on this PC'; Test-That 'install later: both switches on' ((Test-On 'Run in the background') -and (Test-On 'Start with Windows'))
        Push-Item 'Install'; Test-That 'install later works and keeps the drives' ((Wait-For { @(Get-App).Path -eq $installed }) -and (Wait-For { Get-Item2 $row }) -and (Get-Run))
    }
    if ($Case -eq 'upgrade') {
        # Someone who used 0.9: no choice made yet, and Start with Windows points to the old file.
        Save-Settings '"Welcomed":true,'
        New-Item "$reg\Run" -Force | Out-Null; Set-ItemProperty "$reg\Run" $name "`"$own`" --tray"
        $null = Open-App $own '--tray'; Start-Sleep 3
        Test-That 'starts quietly and keeps watching until the choice' (@(Get-App).Count -eq 1 -and -not (Get-Window))
        $null = Open-App $own; Test-That 'opening the window asks' (Wait-For { Get-Item2 'Install or use portable?' })
        Close-Window; Test-That 'closed without an answer: keeps watching' (@(Get-App).Count -eq 1)
        $null = Open-App $own; Push-Item 'Install'
        Test-That 'installed, drives kept, starts the new place' ((Wait-For { Get-Item2 $row }) -and (Get-Run) -eq "`"$installed`" --tray")
        Get-App | Stop-Process -Force; Start-Sleep 1
        Save-Settings '"Welcomed":true,'; Set-ItemProperty "$reg\Run" $name "`"$own`" --tray"; Remove-Item (Split-Path $installed) -Recurse -Force
        $null = Open-App $own; $null = Wait-For { Get-Item2 'Install or use portable?' }; Push-Item $portable; Push-Item 'Start'
        Test-That 'portable instead: no longer starts with Windows' ((Wait-For { Get-Item2 $row }) -and -not (Get-Run))
    }
}
catch { Test-That "script: $_ (line $($_.InvocationInfo.ScriptLineNumber)) $($_.ScriptStackTrace -replace '\s+', ' ')" $false; foreach ($w in Get-Window) { "      on the screen: " + (($w.FindAll($T::Descendants, (Find-Property $A::ControlTypeProperty ([Windows.Automation.ControlType]::Text))) | Select-Object -First 12 | ForEach-Object { $_.Current.Name }) -join ' | ') } }
finally {
    $env:SHAREMANAGER_TEST_ROOT = $null
    Get-App | Stop-Process -Force; Start-Sleep -Milliseconds 500
    Remove-Item $base, $reg -Recurse -Force -ErrorAction SilentlyContinue
}
exit $script:failed
