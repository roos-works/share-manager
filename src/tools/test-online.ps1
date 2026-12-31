# Tests usage reports, bug reports and updates with the real app and a small server on this PC. Nothing goes to the internet.
# A window appears for a moment: don't click. Exit code 0 = passed. The two cases can run at the same time.
#   -Exe   the release exe    -Newer  the same app, built with a higher version number
#   -Case  good: usage report, bug report, update    bad: damaged update, no server
param([Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$Newer, [ValidateSet('good', 'bad')][string]$Case = 'good')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$root = Join-Path ([IO.Path]::GetTempPath()) "sharemanager-test-$(Get-Random)"
$data = "$root\data-$(Get-Random)"; $target = "$root\my folder\shares-$Case.exe"
New-Item -ItemType Directory -Force (Split-Path $target), $data | Out-Null
'{"Language":"en"}' | Out-File "$data\settings.json" -Encoding ascii
Copy-Item $Exe $target
$new = (Get-Item $Newer).VersionInfo.FileVersion -replace '\.0$'; $old = (Get-Item $Exe).VersionInfo.FileVersion -replace '\.0$'
$hash = (Get-FileHash $Newer).Hash; if ($Case -eq 'bad') { $hash = '0' * 64 }
$json = @{ version = $new; file = 'App.exe'; sha256 = $hash; notes = @('Test') } | ConvertTo-Json
$script:failed = 0
function Test-That($what, $ok) { "$(if ($ok) { 'ok   ' } else { 'FAIL ' }) $Case - $what"; if (-not $ok) { $script:failed++ } }

$url = "http://localhost:$(Get-Random -Minimum 20000 -Maximum 60000)/"
$got = [Collections.ArrayList]::Synchronized((New-Object Collections.ArrayList))
$listener = New-Object Net.HttpListener; $listener.Prefixes.Add($url); $listener.Start()
$server = [PowerShell]::Create().AddScript({
    param($listener, $got, $json, $file)
    while ($listener.IsListening) {
        try { $c = $listener.GetContext() } catch { return }
        $path = $c.Request.Url.AbsolutePath
        if ($c.Request.HttpMethod -eq 'POST') { [void]$got.Add("$path $((New-Object IO.StreamReader($c.Request.InputStream)).ReadToEnd())"); $c.Response.StatusCode = 204 }
        else { $b = if ($path -like '*.json') { [Text.Encoding]::UTF8.GetBytes($json) } else { [IO.File]::ReadAllBytes($file) }; $c.Response.OutputStream.Write($b, 0, $b.Length) }
        $c.Response.Close()
    }
}).AddArgument($listener).AddArgument($got).AddArgument($json).AddArgument($Newer)
[void]$server.BeginInvoke()

$A = [Windows.Automation.AutomationElement]; $T = [Windows.Automation.TreeScope]
function Find-Property($p, $v) { New-Object Windows.Automation.PropertyCondition($p, $v) }
function Get-App { Get-Process "shares-$Case" -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $target } }
function Wait-For([scriptblock]$what, $seconds = 12) { $end = (Get-Date).AddSeconds($seconds); do { $r = & $what; if ($r) { return $r }; Start-Sleep -Milliseconds 200 } while ((Get-Date) -lt $end) }
function Get-Item2($name) { foreach ($p in Get-App) { $w = $A::RootElement.FindFirst($T::Children, (Find-Property $A::ProcessIdProperty $p.Id)); if ($w) { $w.FindFirst($T::Descendants, (Find-Property $A::NameProperty $name)) } } }
function Test-Text($like) { foreach ($p in Get-App) { $w = $A::RootElement.FindFirst($T::Children, (Find-Property $A::ProcessIdProperty $p.Id)); if ($w) { return [bool]($w.FindAll($T::Descendants, (Find-Property $A::ControlTypeProperty ([Windows.Automation.ControlType]::Text))) | Where-Object { $_.Current.Name -like $like }) } } }
function Push-Item($name) {
    $e = Wait-For { Get-Item2 $name }; if (-not $e) { throw "Not on the screen: '$name'" }
    $p = $null
    if ($e.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref]$p)) { $p.Invoke() } else { $e.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select() }
}
$env:SHAREMANAGER_TEST_ROOT = $data; $env:SHAREMANAGER_TEST_SERVER = $url
try {
    $clock = [Diagnostics.Stopwatch]::StartNew(); Start-Process $target
    Test-That 'first start shows the welcome page' (Wait-For { Get-Item2 'Welcome to Share Manager' })
    Test-That 'the welcome page explains the usage report' (Wait-For { Test-Text '*sends a small usage report*' })
    Start-Sleep 4; Test-That 'nothing is sent before Start is pressed' ($got.Count -eq 0)
    if ($Case -eq 'bad') { $listener.Stop() }
    Push-Item 'Next'
    Push-Item 'Portable. Nothing is installed. The app only runs while its window is open.'
    Test-That 'nothing is sent before the last question' ($got.Count -eq 0)
    Push-Item 'Start'
    if ($Case -eq 'good') {
        Test-That 'one usage report after Start' ((Wait-For { $got.Count }) -eq 1)
        Test-That "it has exactly the agreed fields: $($got[0])" ($got[0] -match ('^/v1/checkin \{"app":"share-manager","install":"[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f-]{21}","version":"' + [regex]::Escape($old) + '","os":"Windows [A-Za-z0-9 ]+"\}$'))
        Push-Item 'Settings'
        Test-That 'the full text is under Settings' (Wait-For { Test-Text '*random number that belongs*' })
        Push-Item 'Report a problem'
        $box = Wait-For { Get-Item2 'What went wrong? What did you expect?' }
        $edit = @(Get-App)[0] | ForEach-Object { $A::RootElement.FindFirst($T::Children, (Find-Property $A::ProcessIdProperty $_.Id)).FindFirst($T::Descendants, (Find-Property $A::ControlTypeProperty ([Windows.Automation.ControlType]::Edit))) }
        $edit.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('It "broke"'); Start-Sleep -Milliseconds 300
        Push-Item 'Send'
        Test-That 'bug report: thanks the user' (Wait-For { Get-Item2 'Sent. Thank you!' })
        Test-That "bug report has exactly the agreed fields: $($got[1])" ($got[1] -match ('^/v1/bugreport \{"app":"share-manager","version":"' + [regex]::Escape($old) + '","os":"Windows [A-Za-z0-9 ]+","text":"It \\u0022broke\\u0022"\}$'))
        Push-Item "Update to $new"
        Test-That 'the new version starts by itself and reports once' (Wait-For { $got.Count -eq 3 } 25)
        Test-That 'the exe was replaced, in the same place' ((Get-FileHash $target).Hash -eq $hash)
        Test-That 'new version: same number' ($got[2] -eq $got[0].Replace("`"version`":`"$old`"", "`"version`":`"$new`""))
        Test-That 'no leftover file next to the exe' (@(Get-ChildItem (Split-Path $target)).Count -eq 1)
        Test-That 'the welcome page does not come back' (Wait-For { Get-Item2 'Nothing connected yet' })
        Start-Sleep 1; Test-That 'up to date: no update button' (-not (Get-Item2 "Update to $new"))
        Push-Item 'Check for updates'; Test-That 'checking says you have the newest version' (Wait-For { Get-Item2 'You have the newest version.' })
        Push-Item 'Guide'; Test-That 'that message goes away on another page' (-not (Get-Item2 'You have the newest version.'))
    } else {
        Test-That "without internet it works normally" (Wait-For { Get-Item2 'Nothing connected yet' })
        Push-Item 'Check for updates'
        Test-That 'checking without internet gives a clear message' (Wait-For { Test-Text 'Could not reach*' } 25)
        Push-Item 'Settings'; Push-Item 'Report a problem'; $null = Wait-For { Get-Item2 'Send' }
        $edit = @(Get-App)[0] | ForEach-Object { $A::RootElement.FindFirst($T::Children, (Find-Property $A::ProcessIdProperty $_.Id)).FindFirst($T::Descendants, (Find-Property $A::ControlTypeProperty ([Windows.Automation.ControlType]::Edit))) }
        $value = $edit.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern); $value.SetValue('keep me'); Start-Sleep -Milliseconds 300
        Push-Item 'Send'
        Test-That 'bug report without internet: says so' (Wait-For { Test-Text "Sending didn't work*" } 25)
        Test-That 'bug report without internet: the text stays' ($value.Current.Value -eq 'keep me')
        $listener = New-Object Net.HttpListener; $listener.Prefixes.Add($url); $listener.Start()
        $server.Dispose(); $server = [PowerShell]::Create().AddScript({ param($l, $json, $file) while ($l.IsListening) { try { $c = $l.GetContext() } catch { return }; $b = if ($c.Request.Url.AbsolutePath -like '*.json') { [Text.Encoding]::UTF8.GetBytes($json) } else { [IO.File]::ReadAllBytes($file) }; $c.Response.OutputStream.Write($b, 0, $b.Length); $c.Response.Close() } }).AddArgument($listener).AddArgument($json).AddArgument($Newer); [void]$server.BeginInvoke()
        Push-Item 'Back'; Push-Item 'Check for updates'; Push-Item "Update to $new"
        Test-That 'a damaged download is refused, with a message' (Wait-For { Test-Text '*damaged*' })
        Test-That 'the exe did not change' ((Get-FileHash $target).Hash -eq (Get-FileHash $Exe).Hash)
    }
}
catch { Test-That "script: $_" $false }
finally {
    $env:SHAREMANAGER_TEST_ROOT = $env:SHAREMANAGER_TEST_SERVER = $null
    Get-App | Stop-Process -Force; $listener.Close(); $server.Dispose(); Start-Sleep -Milliseconds 500
    Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
}
exit $script:failed
