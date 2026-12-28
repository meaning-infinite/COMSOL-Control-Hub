#requires -Version 5.1
param([switch]$Exe)
# Use the real BAT, desktop form and restart logic in an isolated installation.
# Keep test windows invisible, and never load models or invoke a solver.
$ErrorActionPreference='Stop'
if (![Environment]::UserInteractive) { Write-Output 'SKIP desktop session unavailable'; return }
$repo=Split-Path -Parent $PSScriptRoot
$base=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$root=Join-Path $base ('TEMP_desktop_'+[guid]::NewGuid().ToString('N'))
$app=Join-Path $root '控制中台 with spaces'
$models=Join-Path $root '空模型目录'
$old=@{}
$hostProcess=$null
$quit=Join-Path $root 'quit'
try {
    foreach ($key in 'LOCALAPPDATA','COMSOL_EXPORT_RESTORE','COMSOL_TUI_DESKTOP','COMSOL_EXPORT_NORESIZE','TERM_PROGRAM','SSH_TTY','SSH_CONNECTION','WT_SESSION') {
        $old[$key]=[Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key,$null)
    }
    $env:LOCALAPPDATA=Join-Path $root 'local'
    $env:WT_SESSION=[guid]::NewGuid().ToString()
    $state=Join-Path $env:LOCALAPPDATA 'comsol-export\state'
    foreach ($dir in $state,$app,$models) { [void][IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText((Join-Path $state 'tui-settings.json'),'{"CheckOffline":false,"CheckOnline":false}')
    foreach ($item in 'ComsolHub.exe','run.bat','cli.ps1','driver','assets','modules','recipes') {
        Copy-Item -LiteralPath (Join-Path $repo $item) -Destination $app -Recurse
    }
    $batch=Join-Path $root 'fake comsolbatch.exe'
    [IO.File]::WriteAllBytes($batch,[byte[]]@())
    $cs=Join-Path $app 'driver\TerminalWindow.cs'
    $source=[IO.File]::ReadAllText($cs).Replace('Text = Product;', 'Opacity=0; ShowInTaskbar=false; Text = Product;').Replace('timer.Start(); Activate();','timer.Start();')
    $source=$source.Replace('protected override void OnShown(', 'protected override bool ShowWithoutActivation {get{return true;}} protected override void OnShown(')
    $source=$source.Replace('public bool StartWindow() {', '[DllImport("shell32.dll", ExactSpelling=true)] static extern int GetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] out string id); public static string TestIdentity(){string id; return GetCurrentProcessExplicitAppUserModelID(out id)==0?id:"";} public bool StartWindow() {')
    [IO.File]::WriteAllText($cs,$source)
    # Exercise one update restart after the launcher exits. Record the actual
    # child console handle without querying or closing any other window.
    $probe=@'
        if ($script:DesktopTicket) {
            # If the CMD owner already exited, its event no longer exists.
            Confirm-TerminalDesktop ([guid]::NewGuid().ToString('N'))
            $handle=[ComsolCli.Terminal].GetMethod('GetConsoleWindow',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,@())
            $name=if ($restart) { 'second.json' } else { 'first.json' }
            Write-TerminalJson (Join-Path $Root $name) @{
                appId=[ComsolCli.Terminal]::TestIdentity();process=$PID;ticket=$ticket;restore=$restart;console=$handle.ToInt64()
                models=$Models;batch=$comsolBatch;cores=$Cores;heap=$Heap;open=$opened
            }
            Confirm-TerminalDesktop $script:DesktopTicket
            $limit=[datetime]::UtcNow.AddSeconds(20)
            $signal=Join-Path $Root $(if ($restart) {'quit'} else {'restart'})
            while (![IO.File]::Exists($signal) -and [datetime]::UtcNow -lt $limit) { Start-Sleep -Milliseconds 50 }
            if (!$restart -and [IO.File]::Exists($signal)) { $updates.Restart=$true }
            else { $ui.Key('Q',0,$false,$false) }
        }
'@
    $ps=Join-Path $app 'driver\ConsoleUi.ps1'
    $source=[IO.File]::ReadAllText($ps).Replace('if ($script:DesktopTicket) { Confirm-TerminalDesktop $script:DesktopTicket }',$probe)
    if (!$source.Contains('first.json')) { throw 'Desktop handoff probe was not installed' }
    $source=$source.Replace('if (-not $opened -and -not $ui.Start())','if (-not $opened) { throw "Desktop handoff failed" }; if (-not $opened -and -not $ui.Start())')
    [IO.File]::WriteAllText($ps,$source,[Text.Encoding]::UTF8)
    # A fallback to an interactive prompt would hang an invisible test host.
    $cli=Join-Path $app 'cli.ps1'
    $code=[IO.File]::ReadAllText($cli)
    $code=$code.Replace('trap {', 'trap { [IO.File]::AppendAllText((Join-Path $env:LOCALAPPDATA "errors.txt"), "$PID $_ $($_.ScriptStackTrace) "); exit 1;')
    [IO.File]::WriteAllText($cli,$code,[Text.Encoding]::UTF8)
    $launcher=Join-Path $app 'driver\Launch.bat'
    [IO.File]::WriteAllText($launcher,[IO.File]::ReadAllText($launcher).Replace('pause','rem pause'),[Text.Encoding]::ASCII)
    $argsLine='/d /s /c ""{0}" -Models "{1}" -ComsolPath "{2}" -Cores 3 -Heap 768m"' -f (Join-Path $app 'run.bat'),$models,$batch
    if ($Exe) {
        [IO.File]::WriteAllText((Join-Path $state 'config.psd1'),("@{ ComsolBatch='$batch'; Models='$models' }"),[Text.Encoding]::UTF8)
        $hostProcess=Start-Process -FilePath (Join-Path $app 'ComsolHub.exe') -WindowStyle Hidden -WorkingDirectory $base -PassThru
    } else {
        $hostProcess=Start-Process -FilePath $env:ComSpec -ArgumentList $argsLine -WindowStyle Hidden -WorkingDirectory $app -PassThru
    }
    if (!$hostProcess.WaitForExit(30000) -or $hostProcess.ExitCode -ne 0) {throw 'The launcher did not exit after desktop startup'}
    foreach ($name in 'first','second') {
        $file=Join-Path $root ($name+'.json')
        $limit=[datetime]::UtcNow.AddSeconds(15)
        while (![IO.File]::Exists($file) -and [datetime]::UtcNow -lt $limit) { Start-Sleep -Milliseconds 100 }
        $info=ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($file))
        $child=Get-Process -Id $info.process -ErrorAction Stop
        $null=$child.Handle
        if ($info.console -ne 0 -or !$info.open -or $child.HasExited -or $info.models -ne $models -or
            $info.batch -ne $batch -or (!$Exe -and ($info.cores -ne 3 -or $info.heap -ne '768m'))) { throw "Bad $name desktop handoff" }
        if ($info.appId -notmatch '^MeaningInfinite[.]ComsolHub[.]Session[a-f0-9]{32}$') {throw 'Missing process AppUserModelID'}
        if ($name -eq 'first') {
            $firstId=$info.appId
            $ticket=$info.ticket
            [IO.File]::WriteAllText((Join-Path $root 'restart'),'')
            Write-Output 'PASS launcher exited, independent desktop is alive with no attached console'
        } else {
            if ($info.appId -eq $firstId) {throw 'Taskbar session identity reused'}
            Write-Output 'PASS separate taskbar identities read back from Windows'
            if ($ticket -ne $info.restore -or $info.ticket -eq $ticket) {throw 'Lost desktop restart ticket'}
            [IO.File]::WriteAllText($quit,'')
            Write-Output 'PASS independent restart restores the session and parameters without CMD'
        }
        if (!$child.WaitForExit(20000) -or $child.ExitCode -ne 0) {throw "Desktop failed to exit: $name $($child.Id) status=$($child.HasExited) code=$($child.ExitCode)"}
        $child.Dispose()
    }
} catch {
    $details=Join-Path $env:LOCALAPPDATA 'errors.txt'
    if (Test-Path $details) { Write-Output ([IO.File]::ReadAllText($details)) }
    throw
} finally {
    foreach ($key in $old.Keys) { [Environment]::SetEnvironmentVariable($key,$old[$key]) }
    if ($hostProcess) { $hostProcess.Dispose() }
    $path=[IO.Path]::GetFullPath($root)
    if ([IO.Path]::GetDirectoryName($path) -eq $base -and [IO.Path]::GetFileName($path) -match '^TEMP_desktop_[0-9a-f]{32}$' -and [IO.Directory]::Exists($path)) {
        Remove-Item -LiteralPath $path -Force -Recurse -ErrorAction SilentlyContinue
    }
}
