#requires -Version 5.1
param([string]$Gallery,[int]$Dpi=96)
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
$ScriptDir=$repo
$cli=[IO.File]::ReadAllText((Join-Path $repo 'cli.ps1'))
if ($cli -notmatch "\`$script:CliVersion = '(v[^']+)'") {throw 'Missing CLI version'}
$script:CliVersion=$Matches[1]
$Root=Join-Path ([IO.Path]::GetTempPath()) ('TEMP_hub_team_'+[guid]::NewGuid().ToString('N'))
$StateDir=Join-Path $Root 'state'
$QueueFile=Join-Path $StateDir 'queue.json'
[void][IO.Directory]::CreateDirectory($StateDir)
function Assert-Team($test,[string]$why){if(!$test){throw $why}}
try {
    foreach ($file in 'CpuPlacement','ConsoleUi','Workspace','Team','TeamControl','TeamDesktop') {. (Join-Path $repo "driver/$file.ps1")}
    Import-CliRuntime -Desktop
    Initialize-CpuGroups
    Initialize-WorkspaceTypes
    $groups=[ComsolCli.TeamGroup[]]@(
        [ComsolCli.TeamGroup]@{Id=0;Logical=64;Physical=32},
        [ComsolCli.TeamGroup]@{Id=1;Logical=32;Physical=16})
    Assert-Team ($groups[0].Slots -eq 2 -and $groups[1].Slots -eq 1) 'slot boundary'
    $now=[datetime]::UtcNow.Ticks
    function New-FakeTask($owner,$key,$group=0) {
        [ComsolCli.TeamTask]@{Owner=$owner;Key=$key;Group=$group;Status='pending';Created=$now-1000}
    }
    function Test-Plan($list) {[ComsolCli.TeamPlan]::Order($list,$groups,$now,12,2,0)}
    $abc=@((New-FakeTask A a1),(New-FakeTask A a2),(New-FakeTask B b1),(New-FakeTask B b2))
    $plan=@(Test-Plan $abc)
    Assert-Team (($plan.Key -join ',') -eq 'a1,b1,a2,b2') 'member rotation'
    Assert-Team (@($plan | Where-Object Ready).Count -eq 2) 'normal capacity'
    $a=New-FakeTask A a;$a.Status='running';$a.Remaining=1500;$a.NeedsExport=$true;$a.Cores=16
    $b=New-FakeTask B b;$b.Status='running';$b.Remaining=2400;$b.Cores=16
    $p=Test-Plan @($a,$b,(New-FakeTask C c))
    Assert-Team (!$p.Ready -and $p.Delay -eq 1500 -and $p.UnknownExport) 'ETA + export'
    $u=New-FakeTask C c;$u.Urgent=$now
    $p=Test-Plan @($a,$b,$u)
    Assert-Team ($p.Ready -and $p.Rule -eq '加急并行') 'burst'
    $a.Exclusive=$true
    $u=New-FakeTask C c;$u.Urgent=$now
    Assert-Team (!(Test-Plan @($a,$u)).Ready) 'exclusive'
    $a.Exclusive=$false
    $a.Start=$now-100;$a.Urgent=1;$b.Start=$now-200;$b.Urgent=1
    $rush=New-FakeTask D d;$rush.Urgent=$now
    $ordered=@(Test-Plan @($a,$b,$rush,(New-FakeTask C c)))
    Assert-Team ($ordered[0].Key -eq 'c') 'burst fairness'
    $log=Join-Path $Root 'solve.log'
    [IO.File]::WriteAllText($log,"求解的自由度数：776724。"+[Environment]::NewLine)
    Assert-Team ([ComsolCli.DofReader]::Read($log) -eq '776,724') 'Chinese DOF'
    [IO.File]::AppendAllText($log,"Number of degrees of freedom solved for: 123456 (plus 3 internal DOFs)."+[Environment]::NewLine)
    Assert-Team ([ComsolCli.DofReader]::Read($log) -like '123,456*3 内部') 'English DOF'
    foreach ($invalid in @('', 'relative', $StateDir, $Root)) {
        $failed=$false
        try {Initialize-TeamRoot $invalid}catch{$failed=$true}
        Assert-Team $failed 'reject missing, relative, state and non-empty roots'
    }
    $fakeBatch=@(foreach ($version in '62','64') {
        $folder=Join-Path $Root "COMSOL$version\Multiphysics\bin\win64"
        [void][IO.Directory]::CreateDirectory($folder)
        $exe=Join-Path $folder 'comsolbatch.exe'
        [IO.File]::WriteAllText($exe,'fake')
        $exe
    })
    function Find-Comsol([switch]$Quiet) {$fakeBatch}
    $script:ComsolReleases=Get-ComsolInventory $fakeBatch[1]
    Assert-Team ($script:ComsolReleases.Count -eq 2 -and (Resolve-JobBatch '6.2' $fakeBatch[1]) -eq $fakeBatch[0] -and (Resolve-JobBatch '6.4' $fakeBatch[0]) -eq $fakeBatch[1] -and (Resolve-JobBatch '' $fakeBatch[1]) -eq $fakeBatch[1]) 'per submission version and default'
    foreach ($invalid in '6.3',$fakeBatch[0]) {
        $failed=$false
        try {Resolve-JobBatch $invalid $fakeBatch[1]}catch{$failed=$true}
        Assert-Team $failed 'never silently fall back or accept client paths'
    }
    # Exercise the actual 5.1 launch arguments and diagnostic channel in a
    # non-elevated process. The child can only open a synthetic test script.
    if (!$Gallery) {
        $fixture=Join-Path $Root "TEMP_Sam's setup.ps1"
        foreach ($case in 'missing','restricted','service','exit','success','login') {
            $expected=@{missing=29;restricted=29;service=34;exit=1;success=0;login=0}[$case]
            if ($case -ne 'missing') {
                $body='param($Mode,$ClientPid,$Report,[switch]$Passwordless)'+[Environment]::NewLine
                if ($expected -eq 34) {$body+='$Report.Stage=34;$Report.Step="注册服务";throw [ComponentModel.Win32Exception]::new(1069)'}
                if ($expected -eq 1) {$body+='exit 1'}
                if ($expected -eq 0) {$body+='if ((Get-ExecutionPolicy -Scope Process) -ne "RemoteSigned") {exit 90}'}
                if ($case -eq 'login') {$body+=';if (!$Passwordless -or $Mode -ne "Connect") {exit 92}'}
                if ($case -eq 'success') {$body+=';if ($Passwordless) {exit 93}'}
                [IO.File]::WriteAllText($fixture,$body,[Text.Encoding]::UTF8)
            }
            $name='Local\HubSetup-'+[guid]::NewGuid().ToString('N')
            $map=New-TeamDiagnosticMap $name
            $diag=@{}
            try {
                $arguments=New-TeamInstallerArguments $fixture $name ($case -eq 'login')
                # Reproduce the old launch with a Restricted parent. Never inject
                # the test runner's own execution policy into the child.
                if ($case -eq 'restricted') {$arguments=$arguments.Replace('-ExecutionPolicy RemoteSigned ','')}
                $si=[Diagnostics.ProcessStartInfo]::new((Join-Path $PSHOME powershell.exe),$arguments)
                $si.UseShellExecute=$false;$si.CreateNoWindow=$true
                $si.EnvironmentVariables['PSExecutionPolicyPreference']='Restricted'
                $child=[Diagnostics.Process]::Start($si)
                try {$child.WaitForExit();$diag.ExitCode=$child.ExitCode} finally {$child.Dispose()}
                Read-TeamDiagnosticMap $map $diag
            } finally {$map.Dispose()}
            Assert-Team ($diag.ExitCode -eq $expected) "installer status $expected / $($diag.ExitCode)"
            $details=Format-TeamDiagnostic $diag
            if ($expected -eq 29) {Assert-Team ($diag.Step -like '*TeamMachine*' -and $diag.Type -and $details -notlike "*$Root*") "startup failure $details"}
            if ($case -eq 'restricted') {
                Assert-Team ($diag.Policy -eq 'Restricted' -and $diag.ProcessPolicy -eq 'Restricted' -and $details -match 'MachinePolicy=') "old launch must report Restricted / 29: $details"
            }
            if ($expected -eq 34) {Assert-Team ($details -match '注册服务' -and $details -match 'Win32 1069' -and $details -match 'L2') "service failure $details"}
            if ($expected -eq 1) {Assert-Team ($details -match '退出码  1' -and $details -match 'ComsolHubTeam' -and !$diag.Type) 'unexpected installer exit'}
        }
        # Compile the production argument builder without registering or starting a service.
        $source=[IO.File]::ReadAllText((Join-Path $repo 'driver\TeamService.cs'))
        $source+='public static class WorkerProbe {public static System.Diagnostics.ProcessStartInfo Build(string home){return TeamService.WorkerProcess(home);}}'
        Add-Type -TypeDefinition $source -ReferencedAssemblies 'System.ServiceProcess.dll'
        $fake=[IO.Directory]::CreateDirectory((Join-Path $Root 'TEMP_mock worker')).FullName
        $worker='param([switch]$TeamWorker) if (!$TeamWorker -or (Get-ExecutionPolicy -Scope Process) -ne "RemoteSigned") {exit 91};exit 0'
        [IO.File]::WriteAllText((Join-Path $fake 'cli.ps1'),$worker,[Text.Encoding]::UTF8)
        $si=[WorkerProbe]::Build($fake)
        $si.EnvironmentVariables['PSExecutionPolicyPreference']='Restricted'
        $child=[Diagnostics.Process]::Start($si)
        try {$child.WaitForExit();Assert-Team ($child.ExitCode -eq 0) "worker policy $($child.ExitCode)"} finally {$child.Dispose()}
        'PASS Restricted / 29 reproduced, installer and worker load local fixtures via process-only RemoteSigned'
        $msg=Protect-TeamDiagnostic 'File D:\A private folder\install.ps1 cannot be loaded because running scripts is disabled.'
        Assert-Team ($msg -notmatch 'private' -and $msg -match 'scripts is disabled') 'preserve policy failures after the path'
        $redacted=Format-TeamDiagnostic @{Reason='NODE5.CTUI27.fake D:\Users\private';Id='password=private';Step='测试'}
        Assert-Team ($redacted -notmatch 'fake|private|NODE5') 'redact invite, path and credentials'
    }
    # A fresh deployment uses only Hub's own service and dispatcher lock.
    & {
        $layout=Import-PowerShellDataFile (Join-Path $repo 'release.psd1')
        Assert-Team ('driver/TeamPolicy.ps1' -notin $layout.Files) 'no legacy policy payload'
        foreach ($part in 'driver/TeamMachine.ps1','driver/TeamDesktop.ps1','driver/Team.ps1','cli.ps1') {
            $src=[IO.File]::ReadAllText((Join-Path $repo $part))
            Assert-Team ($src -notmatch 'AppIDSvc|AppLocker|TeamPolicy\.ps1|LegacyFolder|ExportPolicy|Test-TeamIdentityRunning') "no legacy enforcement in $part"
        }
        $script:TeamManaged=$true
        $control=@{Status='Running';Names=@()}
        function Get-Service($Name) {
            $control.Names+=$Name
            [pscustomobject]@{Status=$control.Status}
        }
        $personal=[IO.File]::Open((Join-Path $StateDir 'cli.lock'),'Create','ReadWrite','None')
        try {
            Assert-Team (!(Test-TeamServiceReady)) 'personal lock does not identify a worker'
            $guard=[IO.File]::Open((Join-Path $StateDir 'team-worker.lock'),'Create','ReadWrite','None')
            try {
                Assert-Team (Test-TeamServiceReady) 'team service ready without application identity service'
                # Run only the installer's readiness probe, never its elevated entry point.
                $machineScript=[IO.File]::ReadAllText((Join-Path $repo 'driver\TeamMachine.ps1'))
                $ast=[scriptblock]::Create($machineScript).Ast
                $probe=$ast.Find({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Wait-TeamLock'},$true)
                $state=$StateDir;$root=$repo;$service='ComsolHubTeam';$Report=@{}
                function Start-Sleep($Seconds) {}
                function Get-CimInstance($ClassName,$Filter) {
                    if ($ClassName -eq 'Win32_Service') {return @{ProcessId=10}}
                    if ($ClassName -ne 'Win32_Process' -or $Filter -notmatch 'ParentProcessId=10') {throw 'unexpected process query'}
                    @{CommandLine='powershell.exe -File "'+(Join-Path $root 'cli.ps1')+'" -TeamWorker'}
                }
                . ([scriptblock]::Create($probe.Extent.Text))
                Wait-TeamLock
                $control.Status='Stopped'
                Assert-Team (!(Test-TeamServiceReady)) 'lock alone is insufficient'
            } finally {$guard.Dispose()}
        } finally {$personal.Dispose();$script:TeamManaged=$false}
        Assert-Team ($control.Names.Count -eq 4 -and !@($control.Names | Where-Object {$_ -ne 'ComsolHubTeam'}).Count) 'only query the Hub service'
        'PASS service readiness without system script rules, independent worker lock'
        # Build an in-memory definition only. No task, account or service is registered.
        $make=$ast.Find({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'New-TeamLogonTask'},$true)
        . ([scriptblock]::Create($make.Extent.Text))
        $scheduler=New-Object -ComObject Schedule.Service
        $scheduler.Connect()
        $who=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
        $spec=New-TeamLogonTask $scheduler $who $repo
        $xml=([xml]$spec.XmlText).Task
        Assert-Team ($xml.Principals.Principal.UserId -eq $who -and $spec.Principal.LogonType -eq 3 -and $spec.Principal.RunLevel -eq 0) 'limited interactive logon only'
        Assert-Team ($xml.Triggers.LogonTrigger.UserId -eq $who -and $spec.Triggers.Item(1).Type -eq 9 -and $spec.Settings.MultipleInstances -eq 2 -and $spec.Settings.ExecutionTimeLimit -eq 'PT0S') 'login trigger and no job time limit'
        Assert-Team ($spec.Actions.Item(1).Arguments.EndsWith(('"'+(Join-Path $repo 'cli.ps1')+'" -TeamWorker')) -and $spec.Actions.Item(1).WorkingDirectory -eq $repo) 'fixed worker path'
        Assert-Team (!(Test-TeamTaskRunning '..\foreign')) 'malformed task name'
        $script:TeamManaged=$true
        $script:TeamLogonTask='ComsolHubTeam-'+('a'*32)
        function Test-TeamTaskRunning($taskName) {$control.TaskRunning -and $taskName -ceq $script:TeamLogonTask}
        $control.TaskRunning=$true
        Assert-Team (!(Test-TeamServiceReady)) 'task without lock cannot accept jobs'
        $guard=[IO.File]::Open((Join-Path $StateDir 'team-worker.lock'),'Open','ReadWrite','None')
        try {
            Assert-Team (Test-TeamServiceReady) 'locked logon task ready without service'
            $control.TaskRunning=$false
            Assert-Team (!(Test-TeamServiceReady)) 'stopped task fails closed'
        } finally {$guard.Dispose();$script:TeamManaged=$false;$script:TeamLogonTask=''}
        'PASS interactive worker definition, account, task and lock checks'
        # Execute only the passwordless branch against an in-memory task folder.
        $loginBranch=$ast.Find({param($n) $n -is [Management.Automation.Language.IfStatementAst] -and $n.Extent.Text.StartsWith('if ($Passwordless) {')},$true)
        $deploy=[scriptblock]::Create($loginBranch.Extent.Text)
        foreach ($failStart in $false,$true) {
            $base=Join-Path $StateDir ('TEMP_setup-'+[guid]::NewGuid().ToString('N'))
            [void][IO.Directory]::CreateDirectory($base)
            $sid=$who;$flag=Join-Path $base 'team.json';$Passwordless=$true
            $fixtureTask=[pscustomobject]@{Runs=0;Name='';Removed=$false;Stopped=$false}
            $fixtureTask | Add-Member ScriptMethod Run {param($arg) $this.Runs++;if ($failStart) {throw 'simulated startup failure'}}
            $fixtureTask | Add-Member ScriptMethod Stop {param($flags) $this.Stopped=$true}
            $fixtureTask | Add-Member ScriptMethod RegisterTaskDefinition {
                param($name,$definition,$flags,$owner,$secret,$type,$acl)
                if ($flags -ne 2 -or $owner -ne $who -or $secret -or $type -ne 3 -or !$acl.Contains($who)) {throw 'incorrect task registration'}
                $this.Name=$name
                return $this
            }
            $fixtureTask | Add-Member ScriptMethod DeleteTask {param($name,$flags) if ($name -eq $this.Name) {$this.Removed=$true}}
            function Get-TeamTaskFolder {return $fixtureTask}
            function Wait-TeamLock {if (!(Test-Path -LiteralPath $flag)) {throw 'missing registration'}}
            $failed=$false
            try {$null=& $deploy} catch {$failed=$true;if (!$failStart) {throw}}
            Assert-Team ($fixtureTask.Runs -eq 1 -and $failed -eq $failStart) 'start only the newly registered task'
            if ($failStart) {
                Assert-Team ($fixtureTask.Removed -and $fixtureTask.Stopped -and !(Test-Path -LiteralPath $flag)) 'rollback failed task startup'
            } else {
                $reg=[IO.File]::ReadAllText($flag) | ConvertFrom-Json
                Assert-Team ($reg.Sid -eq $who -and $reg.Path -eq $repo -and $reg.Task -eq $fixtureTask.Name -and $reg.Version -eq 3) 'verified machine registration'
            }
        }
        'PASS passwordless registration and rollback without Windows changes'
    }
    # Simulate the entire interactive handoff without invoking UAC, SCM or a network peer.
    & {
        $prior=$script:QueueFile
        $script:TeamMachine=Join-Path $StateDir 'team-test.json'
        $state=@{Calls=0;Code=33;Accepted=0;Busy=$false;Ready=$true}
        function Invoke-TeamDeployment($diag,$passwordless) {$state.Login=$passwordless;$state.Calls++;$state.Code}
        function Test-TeamServiceReady {$script:TeamManaged -and $state.Ready}
        function Get-Queue {if ($state.Busy) {@{status='running'}}}
        function Read-Team {}
        function New-TeamPeer($hub) {
            $link=[pscustomobject]@{}
            $link | Add-Member ScriptMethod AcceptNode {param($invite) $state.Accepted++}
            @{Link=$link}
        }
        $ui=[pscustomobject]@{ActiveDeviceId='local';Phase='';Message=''}
        $ui | Add-Member ScriptMethod SetWorkerStatus {param($request,$phase,$msg) $this.Phase=$phase;$this.Message=$msg}
        $hub=@{}
        $cmd=@{Device='local';Request='d'*32;Name='Compute 1';Root=(Join-Path $Root 'fixtureRoot');Code='NODE5.invalid'}
        function Test-Rejected($reason) {
            $why=''
            try {Start-WorkerEnrollment $hub $ui $cmd $null} catch {
                $why=$_.Exception.Message
                if ($state.Calls) {
                    $detail=$_.Exception.GetBaseException().Data['InstallDiagnostic']
                    Assert-Team ($detail -like "*退出码  $($state.Code)*") 'installation details survive exception propagation'
                }
            }
            Assert-Team ($why -like "*$reason*" -and !$hub.WorkerEnrollment -and !$state.Accepted) "blocked: $reason ($why)"
        }
        try {
            Test-Rejected '邀请'
            $cmd.Code='NODE5.CTUI27.'+[Convert]::ToBase64String([byte[]]::new(70))
            $state.Busy=$true;Test-Rejected '作业';$state.Busy=$false
            Assert-Team (!$state.Calls) 'preflight before UAC'
            Test-Rejected '账户授权'
            $cmd.Passwordless=$true
            $state.Code=34;Test-Rejected '调度服务未就绪'
            Assert-Team $state.Login 'passwordless choice passed to installer'
            Assert-Team (!$script:TeamManaged -and $script:QueueFile -eq $prior) 'no activation on failed installation'
            $state.Code=0
            $machine=@{Path=$ScriptDir;Sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value;Version=3;Task=('ComsolHubTeam-'+('b'*32))}
            [IO.File]::WriteAllText($script:TeamMachine,($machine|ConvertTo-Json -Compress))
            $state.Ready=$false;Test-Rejected '尚未就绪'
            Assert-Team ($script:TeamLogonTask -ceq $machine.Task) 'registration restored in active UI'
            $state.Ready=$true
            Start-WorkerEnrollment $hub $ui $cmd $null
            Assert-Team ($script:TeamManaged -and [ComsolCli.TerminalLink]::TeamManaged -and $script:QueueFile.EndsWith('team-queue.json')) 'managed queue before pairing'
            $blocked=$false
            try {Start-WorkerEnrollment $hub $ui $cmd $null} catch {$blocked=$true}
            Assert-Team ($blocked -and $state.Calls -eq 3 -and $state.Accepted -eq 1) 'no duplicate pairing or elevation'
            $config=@{Root=$cmd.Root;RootSelected=$true;CenterPair='center'}
            Step-WorkerEnrollment $hub $ui $config
            Assert-Team ($ui.Phase -eq 'busy' -and $script:WorkerRoot -eq $cmd.Root) 'switch root once and wait for grant'
            $script:WorkerRoot=$null
            $hub.WorkerEnrollment.Until=[datetime]::UtcNow.AddSeconds(-1)
            Step-WorkerEnrollment $hub $ui $config
            Assert-Team ($ui.Phase -eq 'pending' -and !$script:WorkerRoot) 'no false success before sync'
            $hub.WorkerEnrollment=@{Request=$cmd.Request}
            $config.Authority='team';$config.Expires=[datetimeoffset]::MaxValue.ToString('o')
            Step-WorkerEnrollment $hub $ui $config
            Assert-Team ($ui.Phase -eq 'ok' -and !$hub.WorkerEnrollment) 'grant completes enrollment'
        } finally {
            $script:TeamManaged=[ComsolCli.TerminalLink]::TeamManaged=$false
            $script:QueueFile=$prior;$script:WorkerRoot=$null;$script:TeamMachine=$null;$script:TeamLogonTask=''
        }
    }
    $c=New-TeamProfile '光子学课题组' '张三'
    Assert-Team ($c.Hours -eq 0) 'unlimited unless opted in'
    Set-UnlimitedWorker $c 'offline' $true
    Assert-Team ('offline' -in @(Get-UnlimitedWorkers (Read-Team))) 'remember offline grants'
    Set-UnlimitedWorker $c 'offline' $false
    Assert-Team (!@(Get-UnlimitedWorkers $c).Count) 'clear confirmed finite grants'
    $actor=Get-TeamActor $c ''
    $old=Read-Team
    Invoke-TeamAction $c $actor ([pscustomobject]@{Op='成员';Name='李四';Version=1})
    $failed=$false
    try {Save-Team $old 'stale'}catch{$failed=$true}
    Assert-Team ($failed -and (Read-Team).Members.Count -eq 2) 'SQLite compare and swap'
    $script:TeamDb.Backup((Join-Path $Root 'backup.db'))
    Assert-Team (!(Get-TeamActor $c ('a'*32))) 'anonymous denied'
    $center=Get-TeamSnapshot $c $actor
    Assert-Team ($center.OwnerId -ceq $c.Local -and $center.Members.Count -eq 2 -and $center.Joined.Count -eq 1 -and $center.Joined[0] -ceq $c.Local) 'creator joined, second member awaits binding'
    $old.PSObject.Properties.Remove('OwnerId')
    Assert-Team ((Get-TeamOwnerId $old) -ceq $old.Local) 'legacy creator retains ownership'
    $failed=$false
    try {Start-TeamOffer @{} $c @{Op='邀请成员';Id=$c.Local;Version=$c.Revision}} catch {$failed=$_.Exception.Message -like '*无需邀请*'}
    Assert-Team $failed 'no self invitation'
    Assert-Team ($center.Center -and !$center.Worker -and !$center.Groups.Count) 'management host has no processor groups'
    $fakeUi=[pscustomobject]@{ActiveDeviceId='local';Payload=$null}
    $fakeUi | Add-Member ScriptMethod TakeTeam {return ''}
    $fakeUi | Add-Member ScriptMethod SetTeam {param($json) $this.Payload=$json | ConvertFrom-Json}
    $fakeUi | Add-Member ScriptMethod Notify {param($message) throw $message}
    $remoteFrame=@{Host='服务器';TeamId=$c.Id;Admin=$true;Groups=@(@{Id=0;Slots=2;Busy=1});Stats=@(@{Id='center';Count=4;Hours=10});Running=1;Today=1}
    $fixture=@{Devices=@{
        local=@{Id='local';State=@{}}
        cpu=@{Id='cpu';Link=@{Personal=$true;Online=$true};State=@{Frame=@{Team=$remoteFrame;ComsolVersions=@('6.2','6.4')}}}
        other=@{Id='other';Link=@{Personal=$true;Online=$true};State=@{Frame=@{Team=@{Host='其他团队';TeamId='other'}}}}
    }}
    Step-TeamDesktop $fixture $fakeUi
    $out=$fakeUi.Payload
    Assert-Team ($out.View.Center -and $out.Devices.Count -eq 1 -and $out.Devices[0].Id -eq 'cpu' -and $out.View.Groups[0].Device -eq 'cpu') 'center aggregates authorized workers only'
    Assert-Team ($out.View.Stats[0].Id -eq $c.Local -and $out.View.Stats[0].Count -eq 4) 'center submissions map to administrator'
    $rosterWorker=@{Id='joined';Link=@{Online=$true;Paired=$true;Personal=$true};State=@{Frame=@{Team=@{
        TeamId=$c.Id;Me='center';CanBind=$true;Access=@(@{Member=$c.Members[1].Id},@{Member=$c.Members[1].Id})}}}}
    $rosterHub=@{Devices=@{joined=$rosterWorker}}
    Assert-Team (@(Get-CenterJoined $rosterHub $c).Count -eq 2) 'count member only once across bindings'
    $rosterWorker.Link.Online=$false
    Assert-Team (@(Get-CenterJoined $rosterHub $c).Count -eq 2) 'confirmed member retained offline'
    $rosterWorker.Link.Online=$true;$rosterWorker.State.Frame.Team.Access=@()
    Assert-Team (@(Get-CenterJoined $rosterHub $c).Count -eq 1) 'unbind removes confirmed member'
    Assert-Team ($out.Devices[0].Solvers -eq '6.2 · 6.4' -and $out.Pool -eq '6.2|6.4') 'center version list'
    # Paired over campus or overlay, the next published frame includes storage after the first scan.
    $remoteFrame.Storage=@(
        [pscustomobject]@{Kind='磁盘';Name='C:';Total=3TB;Used=1TB}
        [pscustomobject]@{Kind='磁盘';Name='D:';Total=2TB;Used=40GB}
        [pscustomobject]@{Kind='成员';Name='李四';Total=2GB;Used=1GB})
    $fixture.Devices.other.State.Frame.Team.Admin=$true
    $fixture.Devices.other.State.Frame.Team.Storage=$remoteFrame.Storage
    $fixture.Devices.unbound=@{Id='unbound';Link=@{Personal=$true;Online=$true;Paired=$true};State=@{Frame=@{}}}
    $script:NextTeam=[datetime]::MinValue
    Step-TeamDesktop $fixture $fakeUi
    $out=$fakeUi.Payload
    Assert-Team ($out.Devices.Count -eq 1 -and $out.Devices[0].Id -eq 'cpu' -and $out.View.Storage.Count -eq 4 -and
        $out.View.Storage[0].Kind -eq '汇总' -and $out.View.Storage[0].Total -eq 5TB -and $out.View.Storage[0].Used -eq (1TB+40GB)) 'disk totals retain only same-team devices after the first scan'
    $router=[pscustomobject]@{TeamCores=0}
    $router | Add-Member ScriptMethod Notify {param($msg)}
    $fixture.Devices.cpu.State.Frame.AllowUpload=$true
    $fixture.Devices.cpu.State.Frame.Groups=@([pscustomobject]@{Idle=4})
    $fixture.Devices.cpu.State.Frame.Team.Groups[0].Physical=4
    $fixture.Devices.cpu.State.ReceivedAt=[Diagnostics.Stopwatch]::GetTimestamp()
    $fixture.Devices.cpu.Link | Add-Member ScriptMethod Queue {param($q) $this['Dispatch']=$q;return $true}
    $cmd=[ComsolCli.UiCommand]@{Mode=1;Models=[int[]]@(0);Recipes=[int[]]@();ComsolVersion='6.2'}
    $catalog=@{Source=@([IO.FileInfo]::new($log))}
    Submit-TeamAuto $fixture $router $cmd $catalog
    $first=$fixture.Devices.cpu.Link.Dispatch
    $cmd.ComsolVersion='6.4'
    Submit-TeamAuto $fixture $router $cmd $catalog
    Assert-Team ($first.ComsolVersion -eq '6.2' -and $fixture.Devices.cpu.Link.Dispatch.ComsolVersion -eq '6.4') 'independent automatic version requests'
    $failed=$false
    $cmd.ComsolVersion='6.3'
    try {Submit-TeamAuto $fixture $router $cmd $catalog}catch{$failed=$_.Exception.Message -like '*6.3*'}
    Assert-Team $failed 'no automatic fallback to installed version'
    $priorName=$c.Name
    Invoke-TeamAction $c $actor ([pscustomobject]@{Op='改名';Name='光学组';Version=$c.Revision})
    Invoke-TeamAction $c $actor ([pscustomobject]@{Op='设置';Name='旧名称';Notify=$true;Hours=24;Version=$c.Revision})
    Assert-Team ((Read-Team).Name -eq '光学组') 'settings never rename a team'
    Invoke-TeamAction $c $actor ([pscustomobject]@{Op='改名';Name=$priorName;Version=$c.Revision})
    Assert-Team (!$c.Root) 'management host has no implicit worker directory'
    & {
        $cfg=Read-Team
        $grant=@{Op='中控权限';Id=$cfg.Id;Member=$cfg.Local;Mask=7;Agent=31;Version=$cfg.Revision}
        Invoke-TeamAction $cfg $actor $grant
        Assert-Team ((Get-CenterAccess (Read-Team)).Agent -eq 31 -and !$cfg.Bindings.Count) 'persist own Agent grant without fake pairing'
        foreach ($invalid in @(@{Mask=2;Agent=31},@{Mask=7;Agent=32},@{Mask=7;Agent=3;Member=$cfg.Members[1].Id})){
            $bad=$grant.Clone();$bad.Version=$cfg.Revision
            foreach($k in $invalid.Keys){$bad[$k]=$invalid[$k]}
            $failed=$false
            try {Invoke-TeamAction $cfg $actor $bad}catch{$failed=$true}
            Assert-Team $failed 'reject invalid grant and identity'
        }
        $demote=@{Op='成员';Id=$cfg.Local;Name=$actor.Name;Role='成员';Enabled=$true;Version=$cfg.Revision}
        $failed=$false
        try {Invoke-TeamAction $cfg $actor $demote}catch{$failed=$true}
        Assert-Team $failed 'must transfer before demotion'
        $other=$cfg.Members[1].Id
        Invoke-TeamAction $cfg $actor @{Op='转让所有权';TeamId=$cfg.Id;OwnerId=$cfg.Local;Id=$other;Version=$cfg.Revision}
        $demote.Version=$cfg.Revision
        Invoke-TeamAction $cfg $actor $demote
        $cfg=Read-Team
        Assert-Team ($cfg.OwnerId -ceq $other -and (Get-TeamActor $cfg '').Role -eq '成员' -and $cfg.CenterAccess.Member -ceq $cfg.Local) 'role changes keep device and owner distinct'
        Invoke-TeamAction $cfg (Get-TeamActor $cfg '') @{Op='转让所有权';TeamId=$cfg.Id;OwnerId=$other;Id=$cfg.Local;Version=$cfg.Revision}
        Invoke-TeamAction $cfg (Get-TeamActor $cfg '') @{Op='成员';Id=$other;Name='李四';Role='成员';Enabled=$true;Version=$cfg.Revision}
    }
    $c=Read-Team
    $c.CenterPair='f'*32;$c.Authority=$c.Id
    $c.Members[0].Role='负责人'
    $c.PSObject.Properties.Remove('CenterAccess')
    $c.OwnerId=$null
    $c.Root=Initialize-TeamRoot (Join-Path $Root 'TeamData');$c.RootSelected=$true
    $script:TeamPairs=@(@{Id='a'*32})
    Invoke-TeamAction $c $actor ([pscustomobject]@{Op='绑定';Pair='a'*32;Member=$c.Members[1].Id;Name='Lab · 01';Version=$c.Revision;Mask=7;Agent=0})
    $rejected=$false
    try {Invoke-TeamAction $c $actor ([pscustomobject]@{Op='绑定';Pair='a'*32;Member=$c.Members[1].Id;Name='Invalid';Version=$c.Revision;Mask=8;Agent=0})}catch{$rejected=$true}
    Assert-Team ($rejected -and $c.Bindings.Count -eq 1 -and $c.Bindings[0].Name -eq 'Lab · 01') 'invalid grant preserves previous binding'
    Assert-Team (!(Get-TeamActor $c ('a'*32))) 'lease expired'
    $creator=[guid]::NewGuid().ToString('N')
    $sync=[pscustomobject]@{Op='同步';Id=$c.Authority;Members=@(@{Id=$creator;Name='组长';Role='管理员';Enabled=$true},$c.Members[1]);Hours=0;Name=$c.Name
        OwnerId=$creator;CenterAccess=@{Member=$creator;Mask=7;Agent=31}}
    Invoke-TeamAction $c (Get-TeamActor $c $c.CenterPair) $sync
    $c=Read-Team
    Assert-Team ((Get-TeamActor $c ('a'*32)) -and [datetimeoffset]::Parse($c.Expires).Year -eq 9999) 'unlimited lease only after authenticated sync'
    Assert-Team ((Get-TeamActor $c $c.CenterPair).Agent -eq 31) 'worker applies center Agent grant'
    $sync.CenterAccess.Agent=16
    $sync.Hours=24
    Invoke-TeamAction $c (Get-TeamActor $c $c.CenterPair) $sync
    Assert-Team ([datetimeoffset]::Parse($c.Expires) -lt [datetimeoffset]::UtcNow.AddHours(25)) 'optional finite lease'
    Assert-Team ((Get-TeamActor (Read-Team) $c.CenterPair).Agent -eq 16) 'worker applies Agent revocation'

    $member=Get-TeamActor $c ('a'*32)
    Assert-Team ($member.Name -eq '李四' -and $member.Agent -eq 0) 'member binding'
    Invoke-TeamAction $c $actor ([pscustomobject]@{Op='配额';Id=$member.Id;GB=5;Warn=85;Version=$c.Revision})
    $folder=Join-Path (Get-TeamMemberRoot $c $member.Id) '输入'
    [ComsolCli.TeamStorage]::Ensure($folder)
    [IO.File]::WriteAllText((Join-Path $folder 'fixture.txt'),'test')
    Get-TeamDiskRows $c
    while (!$script:DiskScan.Done){Start-Sleep -Milliseconds 20}
    Get-TeamDiskRows $c
    $disk=$script:DiskRows | Where-Object Id -EQ $member.Id
    Assert-Team ($disk.Used -eq 4 -and $disk.Info -like '配额 5 GB*') 'quota and unique roots'
    Assert-Team ([bool]$script:TeamDb.Read("usage/$($member.Id)")) 'storage history'
    & {
        function Get-Queue { @() }
        $workerHub=@{Devices=@{local=@{Id='local';State=@{}}}}
        $script:NextTeam=[datetime]::MinValue
        $savedPairs=$script:TeamPairs
        try {Step-TeamDesktop $workerHub $fakeUi} finally {$script:TeamPairs=$savedPairs}
        $out=$fakeUi.Payload
        Assert-Team ($out.View.Worker -and $out.Devices.Count -eq 1 -and $out.Devices[0].Id -eq 'local' -and
            $out.View.Storage[0].Kind -eq '汇总' -and $out.View.Storage.Count -eq $script:DiskRows.Count+1) 'worker publishes dashboard after disk scan'
    }
    $source=Join-Path $Root 'from';$dest=Join-Path $Root 'to'
    [ComsolCli.TeamStorage]::Ensure($source)
    foreach ($name in 'one','two'){[IO.File]::WriteAllText((Join-Path $source $name),'test')}
    $task=[ComsolCli.TeamStorage]::Migrate($source,$dest)
    while (!$task.Done){Start-Sleep -Milliseconds 20}
    Assert-Team (!$task.Error -and $task.Files -eq 2 -and [IO.File]::Exists((Join-Path $source 'one'))) ('copy '+$task.Error)
    [IO.File]::AppendAllText((Join-Path $source 'two'),'edit')
    Assert-Team ($task.RemoveVerified() -eq 1 -and [IO.File]::Exists((Join-Path $source 'two'))) 'keep changed original'
    $script:sample=@(foreach($i in 1..1000){
        [pscustomobject]@{teamKey=[guid]::NewGuid().ToString('N');teamId=$c.Authority;ownerId=$c.Members[1+$i%2].Id;ownerName=$c.Members[1+$i%2].Name
          teamRev=0;jobDir=$Root;displayName="光栅扫描 $i";status=$(if($i -lt 3){'running'}elseif($i -lt 7){'pending'}else{'done'})
          mode='solve';started=$(if($i -gt 6 -or $i -lt 3){[datetimeoffset]::Now.AddMinutes(-32).ToString('o')});created=[datetimeoffset]::Now.AddMinutes(-42).ToString('o');duration=1600;cpuGroup=0;cores=6;teamRule=$(if($i -eq 2){'加急并行'})}
    })
    function Get-Queue {$script:sample}
    function ConvertTo-TerminalRow($j) {
        [ComsolCli.UiJob]@{Name=$j.displayName;Group=0;Stage=@{running='求解';pending='排队';done='已完成'}[$j.status];Pct=72;Eta=1500;When='12-29 12:50'}
    }
    $script:TeamPairs+=@(@{Id=$c.CenterPair;Name='管理中心'})
    $v=Get-TeamSnapshot $c $actor 0
    Assert-Team ($v.Members.Count -eq 2 -and '负责人' -notin $v.Members.Role -and $v.Joined.Count -eq 2) 'no machine account in roster'
    Assert-Team ($v.CanBind -and $v.Access.Count -eq 1 -and $v.Access[0].Mask -eq 7 -and $v.Access[0].Member -ceq $member.Id) 'permissions exclude center and reflect saved grants'
    $denied=$false
    try {Invoke-TeamAction $c $member ([pscustomobject]@{Op='绑定';Version=$c.Revision;Pair='a'*32})}catch{$denied=$true}
    Assert-Team $denied 'ordinary member cannot change permissions'
    $sync.Members[1].Role='管理员'
    Invoke-TeamAction $c (Get-TeamActor $c $c.CenterPair) $sync
    $manager=Get-TeamActor $c ('a'*32)
    $managerView=Get-TeamSnapshot $c $manager
    Assert-Team ($managerView.SelfAgent -and !$managerView.CanBind -and $managerView.Access.Count -eq 1) 'administrator may edit only their own Agent'
    $personal=@{Op='本人Agent';Version=$c.Revision;Member=$manager.Id;Pair=$manager.Pair;Agent=7}
    Invoke-TeamAction $c $manager $personal
    Assert-Team ((Get-TeamActor (Read-Team) $manager.Pair).Agent -eq 7) 'administrator Agent permission saved'
    $personal.Version=$c.Revision;$personal.Pair=$c.CenterPair
    $denied=$false
    try {Invoke-TeamAction $c $manager $personal} catch {$denied=$true}
    Assert-Team $denied 'administrator cannot edit another Agent'
    $sync.Members[1].Role='成员'
    Invoke-TeamAction $c (Get-TeamActor $c $c.CenterPair) $sync
    $member=Get-TeamActor $c $manager.Pair
    Assert-Team ($member.Role -eq '成员' -and $member.Agent -eq 7) 'role change preserves existing grants'
    Assert-Team ($v.Jobs.Count -eq 80 -and $v.Total -eq 1000) 'queue pages'
    $filtered=Get-TeamSnapshot $c $actor 0 @{Search='光栅扫描 279'}
    Assert-Team ($filtered.Total -eq 1 -and $filtered.Jobs[0].Name -eq '光栅扫描 279') 'search all pages'
    $c.Visibility=2
    $private=Get-TeamSnapshot $c $member 3
    Assert-Team (!$private.Access -and $private.Total -eq 500 -and !@($private.Jobs | Where-Object {!$_.Mine}).Count -and !$private.Log.Count) 'redaction'
    Assert-Team ($private.Activity.Count -eq 7 -and !$private.Stats.Count -and !$private.Members.Count) 'public aggregate only'
    $c | Add-Member -NotePropertyName ShareActivity -NotePropertyValue $false -Force
    $restricted=Get-TeamSnapshot $c $member
    Assert-Team (!$restricted.Activity.Count -and $null -eq $restricted.Today) 'optional activity privacy'
    if ($Gallery) {
        [void][IO.Directory]::CreateDirectory($Gallery)
        $ui=[ComsolCli.Terminal]::new($script:CliVersion,[ComsolCli.CpuGroups]::Topology())
        $ui.LoadIcon((Join-Path $repo 'assets/hub.ico'))
        $ui.LoadIcon((Join-Path $repo 'assets/hub.ico'))
        $ui.SetDevices(@([ComsolCli.DeviceInfo]@{Id='local';Name='服务器 A';Online=$true}))
        $v.Host='计算服务器 A';$v.Storage=@(@{Name='D:\';Total=2TB;Used=1.4TB;Info='剩余 614.4 GB'},@{Name='张三';Id=$member.Id;Kind='成员';Total=1.4TB;Used=840GB;Info='输入 12 GB · 解 820 GB · 结果 8 GB'})
        $devices=@(foreach ($i in 1..3) {
            $days=@(foreach ($d in 0..6) {
                @{Day=[datetime]::Today.AddDays($d-6).ToString('yyyy-MM-dd');Done=@(7,12,5,8,14,10,9)[$d]+$i;Failed=@(1,0,1,0,2,0,1)[$d]}
            })
            @{Id="target$i";Version=$script:CliVersion;Solvers='6.2 · 6.4';Name=('计算服务器 '+[char](64+$i));Online=($i -lt 3);Running=4-$i;Pending=2*$i;Today=$days[6].Done;Activity=$days;Groups=@(@{Slots=4;Busy=4-$i})}
        })
        $center.Access=@(@{Host='计算服务器 A';Pair='a'*32;Name='光学实验室 · 01';Target='target1';Member=$member.Id;Owner=$member.Id;Mask=7;Agent=5;Version=9},
            @{Host='计算服务器 B';Pair='b'*32;Name='实验室电脑 02';Target='target2';Member='';Mask=0;Agent=0;Version=4})
        $center.Adapters=@(@{Address='192.0.2.1';Label='无线 Wi-Fi · WLAN    192.0.2.1'},@{Address='100.64.0.1';Label='Tailscale 组网    100.64.0.1'})
        $center.Stats=$v.Stats;$center.CanBind=$true
        $v.Today=10
        $teamData=@{Title=$v.Name;View=$v;Device='local';Online=$true;Devices=$devices}
        $ui.SetTeam(($teamData|ConvertTo-Json -Depth 9 -Compress))
        $type=$ui.GetType().GetNestedType('Window','NonPublic')
        $form=[Activator]::CreateInstance($type,@($ui,[Windows.Forms.Screen]::PrimaryScreen))
        $form.WindowState='Normal';$form.ShowInTaskbar=$false;$form.Opacity=0;$form.FormBorderStyle='None'
        $type.GetMethod('ScaleFor',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($form,@($Dpi))
        $form.ClientSize=[Drawing.Size]::new([int](1280*$Dpi/96),[int](760*$Dpi/96))
        $form.Show()
        function Get-BoardControl($name){$type.GetField($name,[Reflection.BindingFlags]'Instance,NonPublic').GetValue($form)}
        foreach ($i in 0,1,2,3,4,5,6,7,8,9,10,11,12){
            if ($i -eq 5){$teamData.View=$center;$ui.SetTeam(($teamData|ConvertTo-Json -Depth 9 -Compress))}
            if ($i -eq 8){$teamData.View=$v;$ui.SetTeam(($teamData|ConvertTo-Json -Depth 9 -Compress))}
            if ($i -ge 9) {
                $sampleView=if ($i -in 9,12) {@{Name='';Pairs=@();Managed=($i -eq 12);ServiceReady=($i -eq 12)}} else {$private}
                if ($i -eq 10) {$sampleView.Host='超长计算设备名称 · 测试一二三四五六七八九十';$sampleView.Jobs[0].Name='超长模型文件名_'*16}
                $ui.SetTeam((@{Title=$v.Name;View=$sampleView;Device='local';Online=($i -ne 11)}|ConvertTo-Json -Depth 9 -Compress))
            }
            $type.GetMethod('Navigate',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($form,@($(if($i -in 8,10,11){1}else{8})))
            if ($i -lt 8) {
                $tabs=Get-BoardControl 'tabsTeam'
                $label=@('团队概览','成员用量','算力存储','调度中心','团队概览','团队概览','成员用量','权限管理')[$i]
                $button=$tabs.Controls | Where-Object Text -EQ $label | Select-Object -First 1
                $slot=$tabs.Controls.IndexOf($button)
                $button.PerformClick()
                Assert-Team ([object]::ReferenceEquals($tabs.Controls[$slot],$button) -and $button.Selected) 'tabs stay mounted during navigation'
                Assert-Team ((Get-BoardControl 'tg').ColumnHeadersHeightSizeMode -eq 'DisableResizing' -and (Get-BoardControl 'disks').ColumnHeadersHeightSizeMode -eq 'DisableResizing') 'fixed headers'
                if ($i -in 1,2,6,7) {
                    Assert-Team (!(Get-BoardControl 'cmdTeam').Visible) 'no detached footer'
                    $grid=Get-BoardControl 'tg'
                    if($i -in 1,6) {Assert-Team ($grid.RowHeadersVisible -and $grid.Rows[1].HeaderCell.Value -eq '2') 'numbered members'}
                    if($i -eq 2) {
                        $volumes=Get-BoardControl 'disks'
                        Assert-Team ($volumes.Rows[1].Cells['actions'].Value -match '配额.*目录.*定位' -and !$volumes.Rows[0].Cells['actions'].Value) 'storage commands belong to member rows'
                    }
                }
                if ($i -eq 3) {
                    $grid=Get-BoardControl 'tg'
                    $mouse=[Windows.Forms.MouseEventArgs]::new('Left',1,18,10,0)
                    $grid.GetType().GetMethod('OnMouseDown',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($grid,@($mouse))
                    Assert-Team ($null -eq (Get-BoardControl 'dragAt')) 'header cannot start queue drag'
                    $grid.GetType().GetMethod('OnMouseUp',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($grid,@($mouse))
                }
                if ($i -eq 4) {
                    $history=Get-BoardControl 'historyGrid'
                    $toggle=Get-BoardControl 'historyToggle'
                    Assert-Team ($history.Visible -and $history.Rows.Count -gt 0 -and $history.Top -ge (Get-BoardControl 'tg').Bottom) 'recent operations integrated below devices'
                    $toggle.PerformClick()
                    $query=Get-BoardControl 'historyFind'
                    $query.Text='__missing_operation__'
                    Assert-Team ($query.Visible -and !$history.Rows.Count -and $history.Bottom -le $history.Parent.Height) 'search in expanded history'
                    $query.Clear()
                    Assert-Team ($history.Rows.Count -gt 0 -and $history.Rows.Count -le 100) 'clear history filter'
                }
                if ($i -eq 6) {
                    $savedAccess=$center.Access;$savedStats=$center.Stats
                    $center.Access=@();$center.Stats=@()
                    $ui.SetTeam(($teamData|ConvertTo-Json -Depth 9 -Compress));$form.Render()
                    Assert-Team ((Get-BoardControl 'metricValues')[0] -eq '1 / 2' -and $grid.Rows[0].Cells[1].Value -eq '所有者' -and
                        $grid.Rows[0].Cells[2].Value -eq '已接入' -and $grid.Rows[0].Cells['actions'].Value -eq '权限' -and
                        $grid.Rows[1].Cells[2].Value -eq '待接入') 'owner joined automatically, second person pending'
                    $img=[Drawing.Bitmap]::new($form.Width,$form.Height)
                    $form.DrawToBitmap($img,[Drawing.Rectangle]::new(0,0,$form.Width,$form.Height))
                    $img.Save((Join-Path $Gallery "team-$Dpi-owner.png"),[Drawing.Imaging.ImageFormat]::Png)
                    $img.Dispose()
                    $center.Access=$savedAccess;$center.Stats=$savedStats
                    $ui.SetTeam(($teamData|ConvertTo-Json -Depth 9 -Compress));$form.Render()
                    Assert-Team ((Get-BoardControl 'metricValues')[0] -eq '2 / 2' -and $grid.Rows[1].Cells['actions'].Value -match '转让') 'joined after binding'
                    (Get-BoardControl 'addPerson').PerformClick()
                    Assert-Team ((Get-BoardControl 'teamEditor').Visible -and (Get-BoardControl 'editName').Text -eq '') 'create inline'
                    (Get-BoardControl 'editName').Text='测试成员'
                    (Get-BoardControl 'editSave').PerformClick()
                    $sent=$ui.TakeTeam()|ConvertFrom-Json
                    Assert-Team ($sent.Op -eq '成员' -and $sent.Name -eq '测试成员' -and !$sent.Id) 'create command'
                    (Get-BoardControl 'editReset').PerformClick()
                }
                if($i -eq 7){
                    $savedAccess=$center.Access
                    $center.Access=@()
                    $teamData.Title='超长课题组名称与多尺度计算联合研究实验室'
                    $ui.SetTeam(($teamData|ConvertTo-Json -Depth 9 -Compress))
                    $form.Render()
                    Assert-Team ($grid.Rows.Count -eq 2 -and $grid.Rows[0].Tag.CenterGrant -and $grid.Rows[1].Tag.PendingMember -and (Get-BoardControl 'metricValues')[1] -eq '1 / 2') 'self and one pending member'
                    $grid.CurrentCell=$grid.Rows[0].Cells[0]
                    $type.GetMethod('BeginRow',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($form,@($false))
                    Assert-Team (!(Get-BoardControl 'unbind').Visible -and !(Get-BoardControl 'editChoice').Enabled) 'cannot unbind or reassign center'
                    (Get-BoardControl 'accessRights')[4].PerformClick()
                    (Get-BoardControl 'editSave').PerformClick()
                    $own=$ui.TakeTeam()|ConvertFrom-Json
                    Assert-Team ($own.Op -eq '中控权限' -and $own.Agent -eq 17 -and $own.Member -ceq $center.Me -and !$own.Pair) 'center Agent command'
                    $grid.CurrentCell=$grid.Rows[1].Cells[0]
                    $type.GetMethod('BeginRow',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($form,@($false))
                    Assert-Team (!(Get-BoardControl 'teamEditor').Visible) 'no synthetic grant for missing device'
                    $img=[Drawing.Bitmap]::new($form.Width,$form.Height)
                    $form.DrawToBitmap($img,[Drawing.Rectangle]::new(0,0,$form.Width,$form.Height))
                    $img.Save((Join-Path $Gallery "team-$Dpi-unpaired.png"),[Drawing.Imaging.ImageFormat]::Png)
                    $img.Dispose()
                    $search=Get-BoardControl 'teamFind'
                    $search.Text='不存在的成员'
                    Assert-Team ($grid.EmptyTitle -eq '未找到匹配项' -and (Get-BoardControl 'clearSearch').Visible) 'no-match state'
                    (Get-BoardControl 'clearSearch').PerformClick()
                    $center.Access=$savedAccess
                    $teamData.Title=$v.Name
                    $ui.SetTeam(($teamData|ConvertTo-Json -Depth 9 -Compress))
                    $form.Render()
                }
                if ($i -in 6,7) {
                    $grid=Get-BoardControl 'tg'
                    $grid.CurrentCell=$grid.Rows[1].Cells[0]
                    $beginRow=$type.GetMethod('BeginRow',[Reflection.BindingFlags]'Instance,NonPublic')
                    $beginRow.Invoke($form,@($false))
                    $editor=Get-BoardControl 'teamEditor'
                    Assert-Team ($editor.Visible -and $editor.Parent -eq $grid -and $editor.Top -eq $grid.GetRowDisplayRectangle($grid.CurrentCell.RowIndex,$false).Top) 'inline editor follows selected row'
                }
                if ($i -eq 6) {
                    $keys=$type.GetMethod('ProcessCmdKey',[Reflection.BindingFlags]'Instance,NonPublic')
                    foreach ($key in 'Escape','Enter','Outside'){
                        (Get-BoardControl 'editName').Text='改名'+$key
                        if ($key -eq 'Outside'){
                            $message=[Windows.Forms.Message]::Create((Get-BoardControl 'teamHeading').Handle,0x201,[IntPtr]::Zero,[IntPtr]::Zero)
                            [void]([Windows.Forms.IMessageFilter]$form).PreFilterMessage([ref]$message)
                        }else{
                            [void]$keys.Invoke($form,[object[]]@([Windows.Forms.Message]::new(),[Windows.Forms.Keys]$key))
                        }
                        $value=$ui.TakeTeam()
                        Assert-Team (!$editor.Visible -and !$ui.Next(0)) "edit closes without workspace submission $key"
                        if ($key -eq 'Escape') {Assert-Team (!$value) 'Esc discards'}
                        else {Assert-Team (($value|ConvertFrom-Json).Name -eq ('改名'+$key)) "rename $key"}
                        $beginRow.Invoke($form,@($false))
                    }
                }
                if ($i -eq 7) {
                    (Get-BoardControl 'editSave').PerformClick()
                    $sent=$ui.TakeTeam()|ConvertFrom-Json
                    Assert-Team ($sent.Op -eq '绑定' -and $sent.Target -eq 'target1' -and $sent.Mask -eq 7 -and $sent.Agent -eq 5 -and $sent.Version -eq 9) 'exact grant roundtrip'
                    $beginRow.Invoke($form,@($false))
                    (Get-BoardControl 'editName').Text='正在编辑'
                    $center.Access[0].Version=10
                    $ui.SetTeam(($teamData|ConvertTo-Json -Depth 9 -Compress))
                    $ui.Notify('');$form.Render()
                    (Get-BoardControl 'editSave').PerformClick()
                    Assert-Team ((Get-BoardControl 'editName').Text -eq '正在编辑' -and !$ui.TakeTeam()) 'preserve edits but refuse stale permission update'
                    (Get-BoardControl 'editReset').PerformClick()
                    $beginRow.Invoke($form,@($false))
                }
            }
            $ui.Notify('');$form.Render();[Windows.Forms.Application]::DoEvents()
            for($n=0;$n -lt 25;$n++){$type.GetMethod('MoveIndicator',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($form,@())}
            $img=[Drawing.Bitmap]::new($form.Width,$form.Height)
            $form.DrawToBitmap($img,[Drawing.Rectangle]::new(0,0,$form.Width,$form.Height))
            $img.Save((Join-Path $Gallery "team-$Dpi-$i.png"),[Drawing.Imaging.ImageFormat]::Png)
            $img.Dispose()
            if ($i -in 0,5,9) {
                $guide=Get-BoardControl 'teamGuide'
                Assert-Team ($guide.Visible -and $guide.Left -ge (Get-BoardControl 'teamHeading').Right) 'guide available without overlapping title'
            }
            if ($i -eq 5) {
                $check=@{Pages=0}
                $capture=[Windows.Forms.Timer]::new();$capture.Interval=150
                $capture.add_Tick({
                    $dialog=$form.OwnedForms | Where-Object Visible | Select-Object -First 1
                    if (!$dialog){return}
                    $capture.Stop()
                    try {
                        $buttons=@($dialog.Controls[0].Controls | Where-Object {$_ -is [Windows.Forms.Button]})
                        $keyDown=$dialog.GetType().GetMethod('OnKeyDown',[Reflection.BindingFlags]'Instance,NonPublic')
                        $keyDown.Invoke($dialog,@([Windows.Forms.KeyEventArgs]::new([Windows.Forms.Keys]::Down)))
                        if (!$buttons[1].Selected -or !$buttons[1].Focused) {return}
                        foreach($button in $buttons){
                            $button.PerformClick()
                            $dialog.Refresh()
                            $body=$dialog.Controls[1]
                            $header=$body.Controls['guideHeader']
                            if (!$header.Visible -or $body.GetChildAtPoint($header.Location) -ne $header) {return}
                            $lines=@($body.Controls | Where-Object Name -EQ 'guideAction')
                            $steps=@($body.Controls | Where-Object Name -EQ 'guideStep' | Select-Object -Skip 1)
                            if ($button.Text -eq '登录链接'){
                                $copy=$body.Controls | Where-Object AccessibleName -EQ '复制命令'
                                if (!$copy.Visible -or $lines[4].Text -cne '运行 .\tailscale.exe up' -or
                                    $lines[4].Right -gt $copy.Left -or $copy.Bottom -gt $lines[4].Bottom) {return}
                            }
                            if (!$button.Selected -or !$lines.Count -or ($steps.Count -and $steps.Count -ne $lines.Count)) {break}
                            for($row=0;$row -lt $lines.Count;$row++){
                                $line=$lines[$row]
                                if ($line.Text -match '[\r\n]' -or $line.PreferredWidth -gt $line.Width -or
                                    ($row -gt 0 -and $line.Top -lt $lines[$row-1].Bottom)) {return}
                                if ($steps.Count -and ($steps[$row].Top -ne $line.Top -or [int]$steps[$row].Text -ne $row+1 -or $line.Text -match '[。；]')) {return}
                            }
                            $check.Pages++
                            $shot=[Drawing.Bitmap]::new($dialog.Width,$dialog.Height)
                            $dialog.DrawToBitmap($shot,[Drawing.Rectangle]::new(0,0,$dialog.Width,$dialog.Height))
                            $shot.Save((Join-Path $Gallery "team-$Dpi-guide-$($check.Pages).png"),[Drawing.Imaging.ImageFormat]::Png)
                            $shot.Dispose()
                        }
                        $keyDown.Invoke($dialog,@([Windows.Forms.KeyEventArgs]::new([Windows.Forms.Keys]::Escape)))
                        $check.Closed=$dialog.DialogResult -eq 'Cancel'
                    } finally {$dialog.DialogResult='Cancel'}
                })
                $capture.Start();$guide.PerformClick();$capture.Dispose()
                Assert-Team ($check.Pages -eq 10 -and $check.Closed -and !$ui.TakeTeam()) 'all guide pages navigate locally'
            }
            if ($i -eq 5 -or $i -eq 0) {
                $rename=Get-BoardControl 'teamRename'
                $rename.PerformClick()
                (Get-BoardControl 'titleInput').Text='测试改名'
                (Get-BoardControl 'renameOK').PerformClick()
                $sent=$ui.TakeTeam()|ConvertFrom-Json
                Assert-Team ($sent.Op -eq '改名' -and $sent.Name -eq '测试改名') 'dedicated rename action'
                $gear=$type.GetField('gear',[Reflection.BindingFlags]'Instance,NonPublic').GetValue($form)
                Assert-Team $gear.Visible 'settings accessible on overview'
                $capture=[Windows.Forms.Timer]::new();$capture.Interval=300
                $capture.add_Tick({
                    $capture.Stop()
                    $dialog=$form.OwnedForms | Where-Object Visible | Select-Object -First 1
                    if ($dialog) {
                        if (!$dialog.ShowIcon -or $dialog.Icon -ne $form.Icon){$script:ToggleError=$true}
                        $controls=$dialog.Controls | ForEach-Object {$_.Controls} | Where-Object {$_.GetType().Name -eq 'TeamToggle'}
                        if (@($controls).Count -lt 2){$script:ToggleError=$true}
                        if ($i -eq 0) {
                            $sections=@($dialog.Controls | ForEach-Object {$_.Controls} | ForEach-Object {$_.Controls} | Where-Object {$_.Text -in '设备与可见性','排队与加急','资源保护'})
                            if ($sections.Count -ne 3) {$script:ToggleError=$true}
                            else {
                                foreach ($button in $sections) {$button.PerformClick();$dialog.Refresh()}
                                ($sections | Where-Object Text -EQ '设备与可见性').PerformClick()
                            }
                        }
                        foreach($toggle in $controls){
                            $initial=$toggle.Checked
                            $click=$toggle.GetType().GetMethod('OnClick',[Reflection.BindingFlags]'Instance,NonPublic')
                            foreach($turn in 1..4){
                                $click.Invoke($toggle,@([EventArgs]::Empty));$toggle.Refresh()
                                if($turn -eq 1 -and $initial -eq $toggle.Checked){$script:ToggleError=$true}
                            }
                            if($initial -ne $toggle.Checked){$script:ToggleError=$true}
                        }
                        $shot=[Drawing.Bitmap]::new($dialog.Width,$dialog.Height)
                        $dialog.DrawToBitmap($shot,[Drawing.Rectangle]::new(0,0,$dialog.Width,$dialog.Height))
                        $shot.Save((Join-Path $Gallery "team-$Dpi-settings-$i.png"),[Drawing.Imaging.ImageFormat]::Png)
                        $shot.Dispose()
                        $dialog.DialogResult='Cancel'
                    }
                })
                $capture.Start()
                if ($i -eq 5) {
                    $heading=$type.GetField('teamHeading',[Reflection.BindingFlags]'Instance,NonPublic').GetValue($form)
                    $heading.GetType().GetMethod('OnDoubleClick',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($heading,@([EventArgs]::Empty))
                } else {$gear.PerformClick()}
                Assert-Team (!$capture.Enabled -and !$script:ToggleError) 'settings opened and switches repainted'
                $capture.Dispose()
            }
            if ($i -in 5,9,12) {
                if ($i -in 9,12) {
                    Assert-Team ((Get-BoardControl 'enrollWorker').Visible -and (Get-BoardControl 'createTeam').Visible -eq ($i -eq 9)) 'worker entry before and after deployment'
                }
                $cases=if ($i -eq 5){'接入计算端','解散'}elseif ($i -eq 9){'创建','部署','加入团队'}else{'接入'}
                foreach ($op in $cases) {
                    $workerCheck=@{Ok=$op -notin '部署','接入'}
                    $capture=[Windows.Forms.Timer]::new();$capture.Interval=150
                    $capture.add_Tick({
                        $dialog=$form.OwnedForms | Where-Object Visible | Select-Object -First 1
                        if (!$dialog){return}
                        $capture.Stop()
                        try {
                            $shot=[Drawing.Bitmap]::new($dialog.Width,$dialog.Height)
                            $dialog.DrawToBitmap($shot,[Drawing.Rectangle]::new(0,0,$dialog.Width,$dialog.Height))
                            $shot.Save((Join-Path $Gallery "team-$Dpi-$op.png"),[Drawing.Imaging.ImageFormat]::Png)
                            if ($op -eq '接入计算端') {
                                $combo=$dialog.Controls | Where-Object AccessibleName -EQ '中控网卡'
                                $combo.SelectedIndex=1
                                ($dialog.Controls | Where-Object Text -EQ '生成邀请').PerformClick()
                                $request=$ui.TakeTeam() | ConvertFrom-Json
                                $workerCheck.Request=$request.Request
                                $workerCheck.Ok=$combo.Text.Contains('Tailscale') -and $request.Address -ceq '100.64.0.1'
                            } elseif (!$workerCheck.Ok) {
                                $fields=@($dialog.Controls[0].Controls | Where-Object {$_ -is [Windows.Forms.TextBox] -and !$_.ReadOnly})
                                $workerCheck.Ok=$fields.Count -eq 3 -and $fields[0].Text -eq [Environment]::MachineName -and $fields[2].UseSystemPasswordChar -and $dialog.AcceptButton.Text -eq '接入'
                                if ($workerCheck.Ok) {
                                    $dialog.AcceptButton.PerformClick()
                                    $workerCheck.Ok=!$ui.TakeTeam()
                                    $fields[1].Text=Join-Path $Root 'synthetic'
                                    $fields[2].Text='NODE5.mock'
                                    $dialog.AcceptButton.PerformClick()
                                    $msg=$ui.TakeTeam() | ConvertFrom-Json
                                    $workerCheck.Ok=$workerCheck.Ok -and $msg.Op -eq '接入' -and $msg.Device -eq 'local' -and $msg.Request -cmatch '^[0-9a-f]{32}$' -and !$dialog.AcceptButton.Enabled
                                    $workerCheck.Ok=$workerCheck.Ok -and ($msg.Passwordless -eq ($op -eq '部署'))
                                    $log=Format-TeamDiagnostic @{Step='启动 ComsolHubTeam 服务';ExitCode=34;Reason='由于登录失败而无法启动服务。';Line=205;Native=1069;Type='Win32Exception';HResult='0x80004005'}
                                    $ui.SetWorkerStatus($msg.Request,'error',('调度服务启动失败'+[string][char]30+$log))
                                    $deadline=[datetime]::UtcNow.AddSeconds(2)
                                    while (!$dialog.AcceptButton.Enabled -and [datetime]::UtcNow -lt $deadline) {
                                        [Windows.Forms.Application]::DoEvents()
                                        Start-Sleep -Milliseconds 15
                                    }
                                    $details=$dialog.Controls[0].Controls | Where-Object AccessibleName -EQ '安装诊断'
                                    $copy=$dialog.Controls[0].Controls | Where-Object AccessibleName -EQ '复制诊断'
                                    $workerCheck.Ok=$workerCheck.Ok -and $details.Visible -and $details.ReadOnly -and $details.Text -eq $log -and $copy.Visible -and $details.Bottom -lt $copy.Top
                                    if ($op -eq '部署') {
                                        $failedShot=[Drawing.Bitmap]::new($dialog.Width,$dialog.Height)
                                        $dialog.DrawToBitmap($failedShot,[Drawing.Rectangle]::new(0,0,$dialog.Width,$dialog.Height))
                                        $failedShot.Save((Join-Path $Gallery "team-$Dpi-诊断.png"),[Drawing.Imaging.ImageFormat]::Png)
                                        $failedShot.Dispose()
                                    }
                                    $workerCheck.Ok=$workerCheck.Ok -and $dialog.AcceptButton.Enabled -and $dialog.AcceptButton.Text -eq '重试' -and $fields[2].Text -eq 'NODE5.mock' -and $fields[1].Text -eq $msg.Root
                                }
                            }
                            $shot.Dispose()
                        } finally {$dialog.DialogResult='Cancel'}
                    })
                    $capture.Start()
                    if ($op -in '部署','接入') {(Get-BoardControl 'enrollWorker').PerformClick()}
                    else {$type.GetMethod('TeamAction',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($form,@($op))}
                    if ($op -eq '接入计算端') {
                        $cancel=$ui.TakeTeam() | ConvertFrom-Json
                        Assert-Team ($cancel.Op -eq '取消邀请' -and $cancel.Request -ceq $workerCheck.Request) 'cancel the matching adapter invitation'
                    }
                    Assert-Team ($workerCheck.Ok -and !$capture.Enabled -and !$ui.TakeTeam()) "cancel $op without side effects"
                    $capture.Dispose()
                }
            }
        }
        $form.Dispose();$ui.Dispose()
    }
    'PASS dispatch, SQLite, DOF, authorization, migration, 1000-job history'
} finally {
    if ($script:TeamDb) {$script:TeamDb.Dispose()}
    if ($Root.StartsWith([IO.Path]::GetTempPath()) -and (Split-Path -Leaf $Root) -match '^TEMP_hub_team_[a-f0-9]{32}$') {[IO.Directory]::Delete($Root,$true)}
}
