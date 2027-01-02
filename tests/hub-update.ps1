#requires -Version 5.1
# A real paired link, local release ZIP and isolated updater. No solver, public
# network, live MCP pipe, user installation, production preferences or UI.
param([switch]$Team)
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
. (Join-Path $repo 'driver/CpuPlacement.ps1')
. (Join-Path $repo 'driver/ConsoleUi.ps1')
Import-CliRuntime
$base=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$box=Join-Path $base ('TEMP_hub_update_'+[guid]::NewGuid().ToString('N'))
$ScriptDir=Join-Path $box 'script'
$StateDir=Join-Path $box 'state'
$JobsDir=Join-Path $box 'jobs'
$modelsHome=Join-Path $box 'models'
$previous=$env:LOCALAPPDATA
function Get-Queue {}
function Get-Recipes { param([switch]$NamesOnly) }
function Assert-Update($condition,$message) {
    if (!$condition) { throw $message }
    Write-Output "PASS $message"
}
function Wait-Pair([scriptblock]$until) {
    $timeout=[datetime]::UtcNow.AddSeconds(35)
    do {
        if ($server.Link.Online) {
            Step-WorkspaceServer $server.Link $server.State $session $computeUi $controllers '控制端' $updates
        }
        Step-WorkspaceClient $client.Link $client.State $ui @{} $false
        if (& $until) { return }
        if ([datetime]::UtcNow -gt $timeout) {
            throw "timeout waiting for $until [offer=$($clients.Offer.Link.TeamError) guest=$($guest.Joining.Link.TeamError) replies=$($clients.Offer.Link.TeamReply.Count) workers=$($workers.Devices.Count) incoming=$([bool]$script:IncomingTeamLink) $($client.Link.Read(-1).Stage), $($server.Link.Read(-1).Stage), $($updates.Message)]"
        }
        Start-Sleep -Milliseconds 50
    } while ($true)
}
$source=(@('TerminalLink.cs','PairedWorkspace.cs','LinkAccess.cs','LinkRoutes.cs','SoftwareLog.cs') | ForEach-Object {
    [IO.File]::ReadAllText((Join-Path $repo "driver/$_"))
}) -join [Environment]::NewLine
$source=$source.Replace('if(!ValidAddress(ip)||port<1024)','if(!IPAddress.IsLoopback(ip)||port<1024)')
$source=$source.Replace('if(!ValidAddress(ip)||count','if(!IPAddress.IsLoopback(ip)||count')
$source+=@'
namespace ComsolCli {
    using System;
    using System.Net;
    using System.Threading;
    public sealed partial class TerminalLink {
        public void PairForUpdate(TerminalLink worker) {
            personal=true;
            Start(delegate {Host(IPAddress.Loopback);});
            for(int i=0;i<240 && Read(-1).Stage!="invite";i++)Thread.Sleep(50);
            if(Read(-1).Stage!="invite")throw new Exception("missing invitation");
            string code=invitation;
            worker.Start(delegate {worker.Join(code);});
        }
        public void GrantForUpdate(bool grant) {
            lock(gate){agentMask=grant?UpdateHub:0;SavePermissions();}
        }
    }
}
'@
Add-Type -TypeDefinition $source -ReferencedAssemblies System.dll,System.Core.dll,System.Security.dll,System.Windows.Forms.dll,System.Web.Extensions.dll
try {
    $env:LOCALAPPDATA=$box
    foreach ($path in $StateDir,$ScriptDir,$JobsDir,$modelsHome) { [void][IO.Directory]::CreateDirectory($path) }
    $layout=Import-PowerShellDataFile (Join-Path $repo 'release.psd1')
    foreach ($rel in @($layout.Files)+@($layout.Directories)) {
        Copy-Item -LiteralPath (Join-Path $repo $rel) -Destination $ScriptDir -Recurse
    }
    & (Join-Path $ScriptDir 'pack.ps1')
    $zip=Get-ChildItem -LiteralPath (Join-Path $ScriptDir 'dist') -Filter '*.zip' | Select-Object -First 1
    $current=[regex]::Match($zip.Name,'-v\d+\.\d+\.\d+').Value.TrimStart('-')
    if (!$current) { throw 'offline release missing' }
    $cli=Join-Path $ScriptDir 'cli.ps1'
    $expected=(Get-FileHash -LiteralPath $cli).Hash
    [IO.File]::WriteAllText($cli,'$script:CliVersion = ''v1.0.0''')
    $script:CliVersion='v1.0.0'
    $groups=@([ComsolCli.CpuGroup]@{Id=0;Count=4})
    $session=New-TerminalSession
    $controllers=[Collections.ArrayList]::new()
    $computeUi=[ComsolCli.Terminal]::new($script:CliVersion,$groups)
    $workers=New-DeviceHub $modelsHome $session.Folder
    $server=Get-HubInvitation $workers
    $updates=New-TerminalUpdater
    $updates.Prefs.CheckOnline=$updates.Prefs.CheckOffline=$false
    $updates.Folder=$session.Folder
    $updates.Devices=$workers.Devices
    $script:CliVersion=$current
    $ui=[ComsolCli.Terminal]::new($current,$groups)
    $clientFolder=[IO.Directory]::CreateDirectory((Join-Path $box 'controller')).FullName
    $clients=New-DeviceHub $modelsHome $clientFolder
    $client=Get-HubInvitation $clients
    $client.Link.PairForUpdate($server.Link)
    Wait-Pair { $client.Link.PeerVersion -eq 'v1.0.0' -and $server.Link.PeerVersion -eq $current }
    if ($Team) {
        foreach ($src in 'Team','TeamControl','TeamDesktop'){. (Join-Path $repo "driver/$src.ps1")}
        $Root=$box
        $script:TeamManaged=$true
        [ComsolCli.TerminalLink]::TeamManaged=$true
        $worker=New-TeamProfile '服务器' '负责人' $server.Link.Workspace (Join-Path $box 'TeamData')
        $server.State.Next=[datetime]::MinValue
        Wait-Pair {$client.State.Frame.Team.Me -eq 'center'}
        Assert-Update (!$client.State.Frame.DiskMask -and !$client.State.Frame.AgentMask) 'team link starts without disk or Agent access'
        $id=[guid]::NewGuid().ToString('N')
        $creator=[guid]::NewGuid().ToString('N')
        $sync=@{Op='同步';Id=$id;Name='光学组';Hours=24;OwnerId=$creator;CenterAccess=@{Member=$creator;Mask=7;Agent=31}
            Members=@(@{Id=$creator;Name='创建者';Role='管理员';Enabled=$true},@{Id=[guid]::NewGuid().ToString('N');Name='研究生';Role='成员';Enabled=$true})}
        Send-TeamAction $client $sync
        Wait-Pair {$client.State.Frame.Team.TeamId -eq $id}
        Assert-Update ($client.State.Frame.Team.Members.Count -eq 2 -and $client.State.Frame.Team.Joined.Count -eq 1 -and
            $client.State.Frame.Team.Joined[0] -ceq $creator -and $server.Link.Allows(2,$true)) 'one of two joined, center Agent can submit'
        $sync.CenterAccess.Agent=16
        Send-TeamAction $client $sync
        Wait-Pair {$client.State.Frame.Team.CenterAccess.Agent -eq 16}
        Assert-Update (!$server.Link.Allows(2,$true) -and $server.Link.Allows(10,$false)) 'revoke Agent and keep management access'
        $pair=[guid]::NewGuid().ToString('N')
        $script:TeamPairs=@(@{Id=$pair;Name='测试控制端'},@{Id=$server.Link.Workspace;Name='中心'})
        $server.State.Next=[datetime]::MinValue
        Wait-Pair {$client.State.Frame.Team.Access.Count -eq 1}
        $policy=$client.State.Frame.Team
        Assert-Update ($policy.CanBind -and $policy.Access[0].Pair -ceq $pair) 'only editable peers on management link'
        $member=($policy.Members | Where-Object Role -EQ '成员').Id
        Send-TeamAction $client @{Op='绑定';Version=$policy.Version;Pair=$pair;Member=$member;Name='实验室 PC';Mask=5;Agent=1}
        Wait-Pair {$client.State.Frame.Team.Version -gt $policy.Version}
        $granted=Get-TeamActor (Read-Team) $pair
        Assert-Update ($granted.Mask -eq 5 -and $granted.Agent -eq 1 -and $client.State.Frame.Team.Access[0].Member -ceq $member) 'membership and access granted over authenticated link'
        $policy=$client.State.Frame.Team
        Send-TeamAction $client @{Op='绑定';Version=$policy.Version;Pair=$pair;Member=''}
        Wait-Pair {$client.State.Frame.Team.Version -gt $policy.Version}
        Assert-Update (!(Get-TeamActor (Read-Team) $pair)) 'revocation after unbind'
        $policy=$client.State.Frame.Team
        Send-TeamAction $client @{Op='处理器组';Group=0;Limit=2;Extra=1;Version=$policy.Version}
        Wait-Pair {$client.State.Frame.Team.Version -gt $policy.Version}
        Assert-Update ($client.State.Frame.Team.Groups[0].Slots -eq 2) 'admin changes remote group capacity'
        $batch=[ComsolCli.TerminalLink]::new($modelsHome)
        $redeem=[ComsolCli.TerminalLink]::new($modelsHome)
        $personal=@(foreach ($num in 1..2){[ComsolCli.TerminalLink]::new($modelsHome,(Join-Path $box "guest-$num.pair"),$false)})
        $workersTest=@(foreach ($num in 1..2){[ComsolCli.TerminalLink]::new($modelsHome,(Join-Path $box "server-$num.pair"),$false)})
        try {
            $batch.OfferTeam('127.0.0.1',2)
            Wait-Pair {$batch.TeamCode}
            $redeem.JoinTeam($batch.TeamCode,[ComsolCli.TerminalLink[]]$personal)
            Wait-Pair {$batch.TeamReply.Count -eq 2}
            foreach ($num in 0,1){$workersTest[$num].AcceptNode($batch.TeamReply[$num])}
            Wait-Pair {$workersTest[0].Online -and $workersTest[1].Online -and $personal[0].Online -and $personal[1].Online}
            Assert-Update ($personal[0].Workspace -cne $personal[1].Workspace -and !$batch.TeamCode -and !$batch.Paired) 'two independent direct compute connections from one consumed invitation'
        } finally {
            foreach($item in @($batch,$redeem)+$workersTest+$personal){$item.Dispose();$item.WaitForClose()}
        }
        $center=[pscustomobject]@{Id=$id;Revision=5;Members=$policy.Members}
        $guest=New-DeviceHub $modelsHome ([IO.Directory]::CreateDirectory((Join-Path $box 'guest')).FullName)
        $guestUi=[ComsolCli.Terminal]::new($current,$groups)
        $priorCount=$workers.Devices.Count
        Start-TeamOffer $clients $center @{Op='邀请成员';Version=5;Address='127.0.0.1';Id=$member}
        Wait-Pair {$clients.Offer.Link.TeamCode}
        $ticket=$clients.Offer.Link.TeamCode
        Assert-Update ([ComsolCli.TerminalLink]::TeamSize($ticket) -eq 1) 'one ticket per authorized online worker'
        Start-TeamJoin $guest @{Code=$ticket}
        $guestNode=$guest.Joining.Nodes[0]
        Wait-Pair {
            Step-TeamLinks $clients $ui $center
            Step-TeamLinks $workers $computeUi (Read-Team)
            $workers.Devices.Count -gt $priorCount
        }
        $inbound=$workers.Devices.Values | Where-Object Enroll | Select-Object -First 1
        Wait-Pair {
            Step-TeamLinks $workers $computeUi (Read-Team)
            $inbound.Link.Paired -and !$inbound.Enroll
        }
        $joined=Get-TeamActor (Read-Team) $inbound.Link.Workspace
        Assert-Update ($guestNode.Link.Paired -and $joined.Id -ceq $member -and $joined.Mask -eq 7 -and !$joined.Agent -and !$inbound.Link.DiskMask) 'no file access before first authenticated workspace sync'
        Wait-Pair {
            Step-WorkspaceServer $inbound.Link $inbound.State $session $computeUi $controllers '成员端' $updates
            Step-WorkspaceClient $guestNode.Link $guestNode.State $guestUi @() $false
            $guestNode.State.Frame.Team.Me -ceq $member
        }
        Assert-Update ($guestNode.State.Frame.DiskMask -eq 7 -and !$guestNode.State.Frame.DiskEdit -and
            (Get-HubFileScope $guestNode.State.Frame) -ceq ($id+'/'+$member) -and !$inbound.Link.Allows(9,$true)) 'member file access follows roster and authenticated identity'
        $browse=[ComsolCli.WorkspaceRequest]@{Action=7;RemotePath='T:\'}
        Assert-Update ($guestNode.Link.Queue($browse)) 'browse private transfer root'
        Wait-Pair {$guestNode.Link.Read(-1).Stage -eq 'ready'}
        Assert-Update ($guestNode.Link.Finish().Accepted -and [IO.Directory]::Exists((Join-Path (Get-TeamMemberRoot (Read-Team) $member) '文件传输'))) 'private transfer directory created only on its worker'
        Assert-Update (!$clients.Offer -and !$guest.Joining.Link.Paired) 'ticket cannot create a persistent management pairing'
        $client.Link.GrantForUpdate($true);$server.Link.GrantForUpdate($true)
        $server.State.Next=[datetime]::MinValue
        Wait-Pair {($client.State.Frame.AgentMask -band 16) -ne 0}
        Request-TeamUpdates $clients $center $ui
        Wait-Pair {$updates.Request -and !$client.State.BatchUpdate}
        Assert-Update ($updates.Request.Link -eq $server.Link -and $updates.Request.Stage -eq 'queued') 'management center requests authorized update through existing updater'
        $updates.Request=$null
        Send-TeamAction $client @{Op='解散';Id=$id}
        Wait-Pair {(Read-Team).Dissolved -and $client.State.ClosedTeam -ceq $id}
        Assert-Update (!(Get-TeamActor (Read-Team) $inbound.Link.Workspace) -and [IO.Directory]::Exists($worker.Root)) 'disband revokes access and preserves storage'
        return
    }
    Sync-HubDisplay $clients $ui
    Sync-HubDisplay $workers $computeUi
    Assert-Update ($client.Info.Version -eq 'v1.0.0' -and $server.Info.Version -eq $current -and
        $clients.Devices.local.Info.Version -eq $current) 'device rows use the running version in each direction'
    if (!$server.Link.TryReserveUpdate()) {throw 'lease fixture'}
    try {
        $blocked=''
        try { Start-TerminalUpdate $updates $computeUi -Install } catch { $blocked=$_.Exception.Message }
        Assert-Update ($blocked.Contains('已有更新') -and !$updates.Lease) 'manual install identifies actual conflict'
    } finally { $server.Link.CancelUpdate() }
    # Failure before replacement must not leave a lease, a frozen UI or an offline peer.
    $updates.Candidate=@{Version='9.9.9';Offline=(Join-Path $box 'missing.zip')}
    Start-TerminalUpdate $updates $computeUi -Install
    Wait-Pair { Step-TerminalUpdate $updates $computeUi; !$updates.Worker }
    Assert-Update (!$updates.Restart -and !$updates.Lease -and $computeUi.CanInstall() -and
        $server.Link.TryReserveUpdate() -and $client.Link.Online) 'failed installation releases reservations and keeps the window and link usable'
    $server.Link.CancelUpdate()
    $client.Link.GrantForUpdate($true)
    $server.Link.GrantForUpdate($true)
    Wait-Pair { (Get-AgentDeviceSummary $client).can_update }
    $agent=@{}
    $call=@{tool='update_hub';params=[pscustomobject]@{target='remote';device=$client.Link.Workspace}}
    Invoke-AgentCommand $call $agent $clients.Devices $session $ui $controllers
    Wait-Pair { $client.State.AgentDone }
    Assert-Update ($client.State.AgentDone.Accepted -and $updates.Request -and !$updates.Restart) 'remote receipt confirms a request, not installation'
    $server.Link.GrantForUpdate($false)
    Step-TerminalUpdate $updates $computeUi
    Assert-Update (!$updates.Request -and !$updates.Install -and !$updates.Restart) 'revocation cancels a pending request'
    $server.Link.GrantForUpdate($true)
    $updates.Cooldown=[datetime]::MinValue
    $agent.Waiting=$client.State.AgentDone=$null
    Invoke-AgentCommand $call $agent $clients.Devices $session $ui $controllers
    Wait-Pair { $client.State.AgentDone }
    if (!$client.State.AgentDone.Accepted) { throw $client.State.AgentDone.Result }
    # Simulate a second, occupied connection in the same window. Verify that a
    # failed reservation on that link rolls back the first link's reservation.
    $other=Get-HubInvitation $workers
    if (!$other.Link.TryReserveUpdate()) { throw 'fixture reservation failed' }
    Wait-Pair { Step-TerminalUpdate $updates $computeUi; $updates.PublicStatus -eq '等待空闲' }
    Assert-Update ($server.Link.TryReserveUpdate() -and $client.Link.Online -and !$updates.Install) 'busy peer defers installation without disconnecting or leaving earlier links locked'
    $server.Link.CancelUpdate()
    Wait-Pair { (Get-AgentDeviceSummary $client).update_status -eq '等待空闲' }
    $other.Link.CancelUpdate()
    $other.Link.Dispose()
    $other.Link.WaitForClose()
    Assert-Update ($other.Link.TryReserveUpdate()) 'terminated idle transport cannot permanently block an update'
    $other.Link.CancelUpdate()
    Wait-Pair { Step-TerminalUpdate $updates $computeUi; $updates.Restart }
    Assert-Update ($client.Link.Online -and (Get-FileHash -LiteralPath $cli).Hash -eq $expected) 'real offline install completes over an active link'
    $serverId=$server.Id
    Close-DeviceHub $workers
    Release-TerminalInstall $updates
    $workers=New-DeviceHub $modelsHome $session.Folder
    $server=$workers.Devices[$serverId]
    $updates=New-TerminalUpdater
    Wait-Pair { $client.Link.PeerVersion -eq $current -and $server.Link.PeerVersion -eq $current -and (Get-AgentDeviceSummary $client).can_update }
    Assert-Update ((Get-AgentDeviceSummary $client).version -eq $current) 'controller sees the new version without clicking reconnect'
    $null=$ui.SwitchDevice($client.Id)
    $job='A'*64
    $client.State.Awaiting[$job]=$true
    $tag=[guid]::NewGuid().ToString('N')
    $view=@{Folder=$clientFolder;Dirs=[Collections.Generic.HashSet[string]]::new();Focus='';Hub=$null}
    Save-TerminalSession $view $ui $tag (Get-HubRestartState $clients $ui)
    Close-DeviceHub $clients
    $ui.Dispose()
    $ui=[ComsolCli.Terminal]::new($current,$groups)
    $ui.BeginDeviceRestore()
    Restore-TerminalSession $view $tag
    $clients=New-DeviceHub $modelsHome $clientFolder $view.Hub
    $client=$clients.Devices[$client.Id]
    Sync-HubDisplay $clients $ui
    Restore-HubSession $clients $ui $view.Hub
    Assert-Update ($ui.ActiveDeviceId -eq $client.Id -and $client.State.Awaiting.ContainsKey($job)) 'controller restart restores the target and pending downloads by pairing identity'
    Wait-Pair { $client.Link.PeerVersion -eq $current -and $server.Link.PeerVersion -eq $current }
    Assert-Update ($client.Link.Online -and $server.Link.Online) 'worker also reconnects without intervention'
    $client.Link.Choose($client.Link.Read(-1).Revision,4)
    Wait-Pair { !$client.Link.Online -and !$server.Link.Online -and $client.Link.Read(-1).Stage -eq 'saved' }
    $paused=Get-HubRestartState $clients $ui
    Close-DeviceHub $clients
    $clients=New-DeviceHub $modelsHome $clientFolder $paused
    $retained=$clients.Devices[$client.Id]
    Assert-Update ($client.Id -in $paused.Paused -and $retained.Link.Read(-1).Stage -eq 'saved' -and
        !$retained.Link.Read(-1).Active) 'explicit disconnect stays paused across an update'
} finally {
    if ($script:TeamDb){$script:TeamDb.Dispose()}
    if ($updates.Worker) { $updates.Worker.Stop(); $updates.Worker.Dispose() }
    if ($updates) { Release-TerminalInstall $updates }
    if ($guest) {Close-DeviceHub $guest;$guestUi.Dispose()}
    if ($clients) { Close-DeviceHub $clients }
    if ($workers) { Close-DeviceHub $workers }
    if ($ui) { $ui.Dispose() }
    if ($computeUi) { $computeUi.Dispose() }
    $env:LOCALAPPDATA=$previous
    $path=[IO.Path]::GetFullPath($box)
    if ([IO.Path]::GetDirectoryName($path) -eq $base -and [IO.Path]::GetFileName($path) -match '^TEMP_hub_update_[0-9a-f]{32}$' -and [IO.Directory]::Exists($path)) {
        Remove-Item -LiteralPath $path -Force -Recurse
    }
}
