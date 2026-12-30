#requires -Version 5.1
# Each device owns its transport, permissions and workspace. Only generated IDs
# select profiles. A display name is neither a path nor a routing key.
function ConvertTo-DeviceName([string]$value) {
    if ($value -match '[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]') { throw '名称不能包含控制字符或换行' }
    $name=$value.Trim().Normalize()
    if (!$name -or $name.Length -gt 24) { throw '设备名需为 1 到 24 个字符' }
    $name
}

function Add-HubDevice($hub,[string]$id,[string]$file,[bool]$resume) {
    $link=New-WorkspaceLink $hub.Models $file $resume
    if ($id -eq 'local') { $link.InitializeLocalAccess() }
    $labelFile=if ($id -eq 'local') { Join-Path $hub.Folder 'local.name.json' } else { $file+'.name.json' }
    $label=''
    if ([IO.File]::Exists($labelFile)) {
        try {
            $saved=ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($labelFile))
            $label=ConvertTo-DeviceName $saved.Name
        } catch { Write-Verbose '已忽略无效的设备别名' }
    }
    $entry=@{ Id=$id; File=$file; NameFile=$labelFile; Name=''; Alias=$label; Link=$link; State=(New-WorkspaceState)
              Screen=$null; Revision=-1; Info=$null; AutoCopy=$false }
    $hub.Devices[$id]=$entry
    $entry
}

function New-DeviceHub([string]$modelsPath,[string]$folder,$restore=$null) {
    $hub=@{ Devices=[ordered]@{}; Models=$modelsPath; Folder=$folder; Dirty=$true; ScreenKey=''; JobsChanged=$true }
    $paused=@($restore.Paused)
    $legacy=Join-Path $folder 'device.pair'
    # Preserve local-only pre-3.0 grants, never borrow a paired peer's policy.
    $local=Join-Path $folder 'local.pair'
    if (![IO.File]::Exists($legacy) -and [IO.File]::Exists($legacy+'.access') -and ![IO.File]::Exists($local+'.access')) {
        $local=$legacy
    }
    try {
        $null=Add-HubDevice $hub 'local' $local $false
        if ([IO.File]::Exists($legacy)) { $null=Add-HubDevice $hub 'legacy' $legacy ('legacy' -notin $paused) }
        foreach ($file in [IO.Directory]::GetFiles($folder,'device-*.pair') | Sort-Object) {
            if ([IO.Path]::GetFileName($file) -cmatch '^device-([0-9a-f]{32})\.pair$') {
                $null=Add-HubDevice $hub $Matches[1] $file ($Matches[1] -notin $paused)
            }
        }
        $orderFile=Join-Path $folder 'device-order.json'
        if ([IO.File]::Exists($orderFile)) {
            try {
                $saved=ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($orderFile))
                $ordered=[ordered]@{}
                foreach ($id in @($saved.Ids)+@($hub.Devices.Keys)) {
                    if ($id -is [string] -and $hub.Devices.Contains($id)) { $ordered[$id]=$hub.Devices[$id] }
                }
                $hub.Devices=$ordered
            } catch { Write-Verbose '忽略无效的设备排序' }
        }
        $hub
    } catch { Close-DeviceHub $hub; throw }
}

# The launcher ticket is single use. Bind restoration to the saved pairing,
# never to a display alias, row number or whichever peer reconnects first.
function Get-HubRestartState($hub,$ui) {
    $id=$ui.ActiveDeviceId
    $active=if ($hub) { $hub.Devices[$id] }
    $paused=@()
    $downloads=@{}
    foreach ($device in $hub.Devices.Values) {
        $link=$device.Link
        if ($device.Id -eq 'local' -or !$link.Paired) { continue }
        if (!$link.Online -and !$link.Read(-1).Active) { $paused+=$device.Id }
        if ($link.Personal -and $link.Workspace -cmatch '\A[0-9a-f]{32}\z' -and $device.State.Awaiting.Count) {
            $downloads[$link.Workspace]=[string[]]$device.State.Awaiting.Keys
        }
    }
    @{ Target=$id; Workspace=$active.Link.Workspace; Paused=$paused; Downloads=$downloads }
}

function Restore-HubSession($hub,$ui,$restore) {
    $target='local'
    if ($restore.Target -and $restore.Target -ne 'local') {
        $target='missing'
        if ($hub) {
            $device=$hub.Devices[[string]$restore.Target]
            if ($device.Link.Personal -and $device.Link.Workspace -cmatch '\A[0-9a-f]{32}\z' -and
                $device.Link.Workspace -ceq $restore.Workspace) { $target=$device.Id }
        }
    }
    try {
        foreach ($device in $hub.Devices.Values) {
            $key=$device.Link.Workspace
            if (!$device.Link.Personal -or $key -cnotmatch '\A[0-9a-f]{32}\z') { continue }
            foreach ($job in $restore.Downloads.$key) {
                if ($job -is [string] -and $job -match '\A[0-9a-f]{64}\z') { $device.State.Awaiting[$job]=$true }
            }
        }
    } finally { $null=$ui.RestoreDevice($target) }
}

function Close-DeviceHub($hub) {
    if ($hub.Offer) {$hub.Offer.Link.Dispose()}
    if ($hub.Joining) {$hub.Joining.Link.Dispose()}
    foreach ($device in $hub.Devices.Values) { $device.Link.Dispose() }
    foreach ($device in $hub.Devices.Values) {
        $device.Link.WaitForClose()
        Close-WorkspaceState $device.State
    }
}

function Get-HubInvitation($hub) {
    foreach ($item in $hub.Devices.Values) {
        if ($item.Id -ne 'local' -and !$item.TeamPending -and !$item.Link.Paired) { return $item }
    }
    $id=[guid]::NewGuid().ToString('N')
    $device=Add-HubDevice $hub $id (Join-Path $hub.Folder ("device-$id.pair")) $false
    $device.Link.BeginPairing()
    $device
}

function Rename-HubDevice($hub,$device,[string]$value) {
    $name=ConvertTo-DeviceName $value
    foreach ($item in $hub.Devices.Values) {
        if ($item.Id -ne $device.Id -and $item.Name -eq $name) { throw '已有同名设备，请换个名称' }
    }
    Write-TerminalJson $device.NameFile @{Name=$name}
    $device.Alias=$name
    $hub.JobsChanged=$true
}

function Get-HubDisplayName($device) {
    if ($device.Link.Personal -and $device.State.Frame.Team.Host) { return [string]$device.State.Frame.Team.Host }
    if ($script:TeamManaged -and $device.State.Team) {
        $peer=$device.State.Team.Bindings | Where-Object Pair -CEQ $device.Link.Workspace | Select-Object -First 1
        if ($peer.Name) {return $peer.Name}
    }
    if ($device.Alias) { return $device.Alias }
    if ($device.Id -eq 'local') { return '本机' }
    if (!$device.Link.Paired) { return '新设备' }
    $role=if ($device.Link.Personal) { '计算端' } else { '控制端' }
    $key=if ($device.Link.Workspace) { $device.Link.Workspace } else { $device.Id }
    $role+' '+$key.Substring(0,6).ToUpperInvariant()
}

# Recount only on publication, never scan jobs on an idle display tick.
function Get-HubActivity($entry) {
    $state=$entry.State
    if ($entry.Link.Personal) {
        if ($state.Frame.HubInstalling) { return '中台更新中' }
        if (!$state.Frame) { return '正在同步' }
        if ($state.Frame.Restricted) { return '访问受限' }
        $source=$state.Frame
        $jobs=$source.Jobs
    } else {
        $source=$state.Map
        $jobs=$source.Values
    }
    if (![object]::ReferenceEquals($entry.ActivitySource,$source)) {
        $entry.ActivitySource=$source
        $running=$queued=0
        foreach ($job in $jobs) {
            if ($job.MonitorOnly) { continue }
            if ($job.Status -eq 'running') { $running++ }
            elseif ($job.Status -eq 'pending') { $queued++ }
        }
        $parts=@(if ($running) {"运行中 $running"}; if ($queued) {"排队 $queued"})
        $entry.Activity=$parts -join '  ·  '
    }
    [string]$entry.Activity
}

# Screen revisions are per link and may repeat across devices and reconnects.
function Get-HubFileScope($frame) {
    if (!$frame -or $frame.Restricted -or $frame.HubInstalling -or !($frame.DiskMask -band 1)) {return ''}
    if (!$frame.TeamVersion -and !$frame.Team) {return 'personal'}
    $team=$frame.Team
    if ($team.Bound -and !$team.Dissolved -and $team.TeamId -cmatch '^[a-f0-9]{32}$' -and $team.Me -cmatch '^(center|[a-f0-9]{32})$') {
        return ($team.TeamId+'/'+$team.Me)
    }
    return ''
}
function Invoke-HubFileCopy($hub,$request,$ui) {
    $src=$hub.Devices[$request.DeviceId]
    $dst=$hub.Devices[$request.PeerId]
    if (!$ui.Remote -or $ui.ActiveDeviceId -cne $src.Id -or !$src -or !$dst -or $src.Id -eq $dst.Id) {throw '请重新选择两台计算端'}
    foreach ($d in $src,$dst) {
        if ($d.Id -eq 'local' -or !$d.Link.Personal -or !$d.Link.Online -or !$request.FileScope -or
            (Get-HubFileScope $d.State.Frame) -cne $request.FileScope) {throw '连接或团队身份已变化，请重新选择设备'}
    }
    if (($src.State.Frame.DiskMask -band 5) -ne 5 -or ($dst.State.Frame.DiskMask -band 3) -ne 3) {throw '需要源端读取和目标端新增权限'}
    if ($request.Kind -eq 'PeerBrowse') {
        $q=[ComsolCli.WorkspaceRequest]::new()
        $q.Action=7;$q.RemotePath=[string]$request.Name;$q.BrowseToken=$request.BrowseToken
        if (!$q.BrowseToken -or !$dst.Link.Queue($q)) {throw '目标计算端忙，请刷新重试'}
    } elseif (!$src.Link.CopyToPeer($dst.Link,$request.JobDir,$request.Name,($request.Policy -eq 'folder'))) {
        throw '两端须空闲并授权传输，请检查版本和成员身份'
    }
    $ui.Notify('')
}

function Sync-HubDisplay($hub,$ui) {
    $managed=[string]$ui.ManagedDeviceId
    $active=$hub.Devices[$ui.ActiveDeviceId]
    $shown=$hub.Devices[$managed]
    $anyActive=$false
    $transfer=$null
    foreach ($entry in $hub.Devices.Values) {
        $link=$entry.Link
        $screen=$link.Read($entry.Revision)
        if ($entry.AutoCopy -and $screen -and $screen.Stage -ne 'busy') {
            $entry.AutoCopy=$false
            if ($screen.Stage -eq 'invite' -and $entry.Id -eq $managed) {
                $link.Navigate($screen.Revision,0,0)
                $screen=$link.Read(-1)
            }
        }
        if ($screen) {
            $entry.Screen=$screen
            $entry.Revision=$screen.Revision
        }
        $current=$entry.Screen
        if ($current.Active) { $anyActive=$true }
        if ($current.Percent -ge 0 -and (!$transfer -or $entry.Id -eq $active.Id)) { $transfer=$entry }
        $info=$entry.Info
        $name=Get-HubDisplayName $entry
        $online=$entry.Id -eq 'local' -or $link.Online
        # Only project summaries already authorized for this pair enter the desktop overview.
        if ($script:DesktopTicket -and $link.Personal -and $entry.Id -ne 'local' -and
            (![object]::ReferenceEquals($entry.DashboardFrame,$entry.State.Frame) -or $entry.DashboardOnline -ne $online)) {
            $frame=$entry.State.Frame
            $projects=[ComsolCli.UiJob[]]@(if ($online -and $frame -and !$frame.Restricted) {
                foreach ($job in $frame.Jobs) {
                    if ($job.Status -notin 'running','pending' -or $job.Dir -notmatch '^[a-f0-9]{64}$') { continue }
                    [ComsolCli.UiJob]@{Dir=$job.Dir; Name=(ConvertTo-WorkspaceText $job.Name)
                        Status=$job.Status; Stage=(ConvertTo-WorkspaceText $job.Stage); Pct=$job.Pct; Group=$job.Group}
                }
            })
            $ui.SetDashboard($entry.Id,$projects)
            $sample=$null
            if ($online -and $frame -and !$frame.Restricted) {
                $sample=Get-AgentCpuSummary $frame.Groups $frame.CpuAgeMs (Get-AgentFrameAge $entry.State)
            }
            if ($sample.status -in 'ok','legacy') {
                $ui.SetHostSample($entry.Id,[int[]]@($sample.groups | ForEach-Object { $_.id }),
                    [int[]]@($sample.groups | ForEach-Object { $_.usage_percent }),[int]$sample.age_ms)
            } elseif ($frame -and $frame.Restricted) {
                $ui.ClearHostSample($entry.Id)
            }
            $entry.DashboardFrame=$frame
            $entry.DashboardOnline=$online
        }
        $version=if ($entry.Id -eq 'local') { [string]$script:CliVersion } else { [string]$link.PeerVersion }
        $pending=$current.Stage -in 'receive','review'
        $detail=switch ($current.Stage) {
            'busy' { if ($current.Percent -ge 0) {"传输 $($current.Percent)%"} else {'处理中'} }
            'waiting' {'连接中'}
            'vpnListen' {'等待连接'}
            'invite' {'等待配对'}
            'grant' {'等待授权'}
            'error' {'配对失败'}
            default { if ($online -and $link.Paired) { Get-HubActivity $entry } else { '' } }
        }
        $scope='';$access=0;$folders=$false
        if ($online -and $link.Personal -and $entry.Id -ne 'local') {
            $scope=Get-HubFileScope $entry.State.Frame
            if ($scope) {
                $access=[int]$entry.State.Frame.DiskMask -band 7
                $folders=$entry.State.Frame.FolderTransfer -eq 1
            }
        }
        $fileBusy=[bool]($scope -and ($current.Stage -ne 'ready' -or $entry.State.Receiving))
        if (!$info -or $info.FileBusy -ne $fileBusy -or $info.FileScope -cne $scope -or $info.DiskAccess -ne $access -or $info.FolderCopy -ne $folders -or $info.Name -cne $name -or $info.Online -ne $online -or $info.Controller -ne $link.Personal -or
            $info.Paired -ne $link.Paired -or $info.Pending -ne $pending -or $info.Detail -ne $detail -or
            $info.Version -cne $version -or $info.Latency -ne [string]$link.Latency) {
            $entry.Name=$entry.State.Name=$name
            $entry.Info=[ComsolCli.DeviceInfo]@{Id=$entry.Id; Name=$name; Online=$online; Controller=$link.Personal;
                Paired=$link.Paired; FileScope=$scope; DiskAccess=$access; FolderCopy=$folders; FileBusy=$fileBusy; Version=$version; Pending=$pending; Latency=[string]$link.Latency; Detail=$detail}
            $hub.Dirty=$true
        }
    }
    if ($hub.Dirty) {
        $ui.SetDevices([ComsolCli.DeviceInfo[]]@($hub.Devices.Values | ForEach-Object { $_.Info }))
        $hub.Dirty=$false
    }
    # The desktop wizard ends as soon as the pairing has a normal device view.
    if ($script:DesktopTicket -and $shown -and $shown.Link.Paired -and
        $shown.Screen.Stage -in 'ready','saved','waiting','vpnListen' -and $ui.PSObject.Methods['ShowInspector']) {
        $ui.ShowInspector($shown.Id)
        $managed=''
        $shown=$null
    }
    if (!$shown) { $shown=if ($transfer) { $transfer } else { $active } }
    $screen=$shown.Screen
    $key="$managed|$($shown.Id)|$($shown.Revision)|$anyActive|$($shown.Name)"
    if ($key -cne $hub.ScreenKey) {
        $note=if (!$managed -and $screen.Percent -ge 0) { $shown.Name+' · '+$screen.Note } else { $screen.Note }
        $ui.SetLink($screen.Revision,$screen.Status,$note,$screen.Choices,$screen.Items,$screen.Percent,$anyActive,$screen.Stage,$screen.Focus)
        $hub.ScreenKey=$key
    }
    if ($script:DesktopTicket -and $ui.PSObject.Methods['SetInspector']) {
        $focus=$hub.Devices[[string]$ui.InspectorId]
        if ($focus) {
            $stamp="$($focus.Id)|$($focus.Revision)|$($focus.Link.Online)"
            if ($stamp -cne $hub.InspectorStamp) {
                $ui.SetInspector($focus.Id,$focus.Screen.Stage,$focus.Screen.Choices,
                    $focus.Link.PermissionOptions(),$focus.Link.RouteOptions(),$focus.Link.RouteStatus())
                $hub.InspectorStamp=$stamp
            }
        } else { $hub.InspectorStamp='' }
    }
    $frame=$active.State.Frame
    $ui.SetFileTransfer($ui.Remote -and $active.Link.Online -and $frame -and $frame.FileTransfer -ge 2 -and !$frame.Restricted)
    if ($ui.Remote -and $ui.PSObject.Methods['SetTransferState']) {
        $mask=if (!$active.Link.Online -or !$frame -or $frame.Restricted -or $frame.HubInstalling) { 0 }
              elseif ($frame.Protocol -ge 28) { [int]$frame.RemoteMask } else { 7 }
        if ($ui.PSObject.Methods['SetDiskAccess']) { $ui.SetDiskAccess($active.Id,($mask -band [int]$frame.DiskMask)) }
        $ui.SetTransferState($active.Id,$mask,$active.Screen.Stage,$active.Screen.Note,[int]$active.Screen.Percent,
            [long]$active.State.TransferSequence,[bool]$active.State.TransferSuccess,[string]$active.State.TransferResult,[double]$active.Screen.BytesPerSecond)
    }
}

function Reset-HubConnection($hub,$device,$ui) {
    $link=$device.Link
    $link.WaitForClose()
    if ([IO.File]::Exists($device.File)) {
        # Changing routes keeps queued downloads and job leases.
        $device.Link=New-WorkspaceLink $hub.Models $device.File $link.ReopenRoute
        $device.Revision=-1
        $hub.InspectorStamp=''
        $device.State.Frame=$null
        $device.ActivitySource=$null
        $hub.ScreenKey=''
        return
    }
    if ($device.Id -eq $ui.ActiveDeviceId) { $null=$ui.SwitchDevice('local') }
    $ui.ForgetDevice($device.Id)
    $ui.SetManagedDevice('')
    Close-WorkspaceState $device.State
    $hub.Devices.Remove($device.Id)
    $hub.JobsChanged=$hub.Dirty=$true
    if ([IO.File]::Exists($device.NameFile)) { [IO.File]::Delete($device.NameFile) }
}

function Invoke-HubCommand($hub,$cmd,$ui,$catalog) {
    $device=if ($cmd.Kind -eq 'Add') { Get-HubInvitation $hub } else { $hub.Devices[$cmd.DeviceId] }
    if (!$device) { throw '设备已移除，请重新选择' }
    $link=$device.Link
    switch ($cmd.Kind) {
        'Switch' {
            if ($device.Id -ne 'local' -and (!$link.Online -or !$link.Personal -or !$link.Paired)) { throw '该设备当前无法接收作业' }
            if (!$ui.SwitchDevice([string]$device.Id)) { throw '未切换设备，请检查连接' }
            Sync-HubDisplay $hub $ui
            if ($ui.Remote) { Show-Workspace $device.State $catalog $ui }
            return
        }
        'Reorder' {
            if (!$hub.Devices.Contains($cmd.Name)) { throw '设备已移除' }
            $ids=[Collections.ArrayList]@($hub.Devices.Keys)
            $to=$ids.IndexOf($cmd.Name)
            $ids.Remove($device.Id)
            $ids.Insert($to,$device.Id)
            Write-TerminalJson (Join-Path $hub.Folder 'device-order.json') @{Ids=$ids.ToArray()}
            # The updater shares this dictionary for the lifetime of the hub.
            $hub.Devices.Remove($device.Id)
            $hub.Devices.Insert($to,$device.Id,$device)
            $hub.Dirty=$true
        }
        'DeleteDevice' {
            if ($device.Id -eq 'local' -or !$link.Paired -or $device.Id -ne $ui.InspectorId) { throw '无法删除此设备' }
            $link.DeletePairing()
            Reset-HubConnection $hub $device $ui
        }
        'Rename' { Rename-HubDevice $hub $device $cmd.Name }
        'Add' {
            if ($script:DesktopTicket) {
                $snapshot=$link.Read(-1)
                if ($snapshot.Stage -eq 'start') { $link.Navigate($snapshot.Revision,0,0) }
            }
            Sync-HubDisplay $hub $ui
            $ui.SetManagedDevice($device.Id)
            $hub.ScreenKey=''
        }
        'Manage' {
            # Inline controls bind to a pairing and a specific option. Recheck both
            # after navigation, since reconnection can change routes and permissions.
            if ($cmd.Policy -eq 'inline') {
                if ($cmd.DeviceId -ne $ui.InspectorId) { throw '设备已切换，请重新选择' }
                $index=$cmd.Groups[0]
                $expected=@{3=$cmd.JobDir;4='routes';5='policy'}[[int]$cmd.Mode]
                if ($cmd.Mode -eq 5 -and $device.Id -eq 'local') { $link.Permissions() }
                elseif ($cmd.Mode -ne 3) { $link.Navigate(-1,0,$cmd.Mode) }
                $snap=$link.Read(-1)
                if ($snap.Stage -ne $expected -or $index -lt 0 -or $index -ge $snap.Choices.Count -or
                    $snap.Choices[$index] -cne $cmd.Name) { throw '设备状态已变更，请重新选择' }
                $link.Navigate($snap.Revision,$index,0)
                $after=$link.Read(-1)
                $hub.InspectorStamp=''
                if ($link.Stopped) {
                    Reset-HubConnection $hub $device $ui
                    break
                }
                if ($after.Stage -in 'policy','routes','ready','saved','start','waiting','vpnListen','closing','address','newAddress','routeAddress') {
                    $message=if ($after.Note -ne $snap.Note -and $after.Stage -eq $snap.Stage) { $after.Note } else { '' }
                    if ($after.Stage -in 'address','newAddress','routeAddress') { $message=$after.Note }
                    if ($after.Stage -in 'policy','routes') { $link.Navigate($after.Revision,0,1) }
                    Sync-HubDisplay $hub $ui
                    $ui.Notify([string]$message)
                    return
                }
                $ui.SetManagedDevice($device.Id)
                $hub.ScreenKey=''
                break
            }
            if ($device.Id -eq 'local') {
                if ($cmd.Mode -ne 5) { throw '请选择需要管理的对端' }
                $link.Permissions()
            } elseif ($cmd.Mode -in 4,5 -or ($link.Paired -and $device.Screen.Stage -in 'routes','policy','routeAddress','browse')) {
                $link.Navigate(-1,0,$cmd.Mode)
            }
            $ui.SetManagedDevice($device.Id)
            $hub.ScreenKey=''
        }
        'Link' {
            if ($device.Id -ne $ui.ManagedDeviceId) { throw '当前管理设备已变更' }
            $nav=if ($cmd.Groups.Length -gt 1) { $cmd.Groups[1] } else { 0 }
            if ($device.Id -eq 'local' -and $device.Screen.Stage -ne 'policy') { throw '请按 F3 添加设备' }
            if ($cmd.Policy -in 'pairHost','pairJoin','pairCancel','pairCopy') {
                if (!$script:DesktopTicket -or $device.Id -eq 'local') { throw '请从设备管理添加设备' }
                $device.AutoCopy=$link.DesktopPair($cmd.Mode,$cmd.Policy,$cmd.Groups[0])
            } else {
                $link.Navigate($cmd.Mode,$cmd.Groups[0],$nav)
            }
            if ($device.Id -eq 'local' -and $link.Read(-1).Stage -ne 'policy') { $ui.SetManagedDevice('') }
            elseif ($link.Stopped) { Reset-HubConnection $hub $device $ui }
        }
    }
    Sync-HubDisplay $hub $ui
    $ui.Notify('')
}

function Step-DeviceHub($hub,$session,$ui,$catalog,$controllers,$agent) {
    foreach ($device in $hub.Devices.Values) {
        if ($device.Id -eq 'local') { continue }
        $link=$device.Link
        $state=$device.State
        try {
            $link.ClearCopy()
            if ($link.Personal) {
                Step-WorkspaceClient $link $state $ui $catalog ($device.Id -eq $ui.ActiveDeviceId)
            } elseif ($link.Online) {
                $oldCount=$state.Map.Count
                Step-WorkspaceServer $link $state $session $ui $controllers $device.Name $hub.Updater
                if ($state.Map.Count -ne $oldCount) { $hub.JobsChanged=$true }
            }
        } catch {
            if ($logging) { [ComsolCli.SoftwareLog]::Failure('workspace.refresh_failed',$_.Exception) }
            $ui.ReportTransfer($device.Name+' · 工作区刷新失败，请检查连接和目录')
        }
    }
    try { if (!$hub.Updater.Install) { Step-Agent $agent $hub.Devices $session $ui $controllers } }
    catch {
        if ($logging) { [ComsolCli.SoftwareLog]::Failure('agent.channel_failed',$_.Exception) }
        $ui.ReportTransfer('Agent 通道不可用，请检查是否已有本目录的窗口在运行')
    }
    Sync-HubDisplay $hub $ui
}

# A compute host can watch multiple controllers. Never add their jobs to the
# local session itself, which is also the source of optional window mirroring.
function Get-HubTrackedJobs($hub,$session) {
    $dirs=[Collections.Generic.HashSet[string]]::new($session.Dirs,[StringComparer]::OrdinalIgnoreCase)
    $owners=@{}
    foreach ($device in $hub.Devices.Values) {
        $state=$device.State
        if (!$state.Key -or $device.Link.Personal -or $state.Key -ne $device.Link.Workspace) { continue }
        foreach ($job in $state.Map.Values) { $owners[$job.jobDir]=$device.Name }
        foreach ($dir in $state.Session.Dirs) { $owners[$dir]=$device.Name }
    }
    $dirs.UnionWith([string[]]@($owners.Keys))
    @{ Dirs=$dirs; Owners=$owners }
}
