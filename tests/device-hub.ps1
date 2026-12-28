#requires -Version 5.1
# Exercise the real device manager, terminal and workspace pump without a solver or network.
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
. (Join-Path $repo 'driver/CpuPlacement.ps1')
. (Join-Path $repo 'driver/ConsoleUi.ps1')
Import-CliRuntime -Desktop
$script:DesktopTicket="fixture"
Initialize-WorkspaceTypes
$base=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$folder=Join-Path $base ('TEMP_hub_'+[guid]::NewGuid().ToString('N'))
$modelsHome=[IO.Directory]::CreateDirectory((Join-Path $folder 'models')).FullName
$JobsDir=[IO.Directory]::CreateDirectory((Join-Path $folder 'output')).FullName
$session=@{Folder=$folder; Dirs=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)}
$catalog=@{Source=@()}
$agent=@{Pipe=$null}
$controllers=[Collections.ArrayList]::new()
$ui=[ComsolCli.Terminal]::new('v3.0.0',@([ComsolCli.CpuGroup]@{Id=0;Count=4}))
$ui.SetCatalog(@('本机模型.mph'),@(),@('本机配方'))
function Assert-Hub($test,$message) { if (!$test) {throw $message}; Write-Output "PASS $message" }
function Set-LinkFixture($link,$field,$value) {
    $link.GetType().GetField($field,[Reflection.BindingFlags]'NonPublic,Instance').SetValue($link,$value)
}
function New-PeerFixture([string]$name,[bool]$controller) {
    $peer=Get-HubInvitation $hub
    Set-LinkFixture $peer.Link 'personal' $controller
    Set-LinkFixture $peer.Link 'paired' $true
    Set-LinkFixture $peer.Link 'online' $true
    Set-LinkFixture $peer.Link 'workspace' $peer.Id
    Rename-HubDevice $hub $peer $name
    Sync-HubDisplay $hub $ui
    $peer
}
function Set-FrameFixture($peer,$model) {
    $view=@{Protocol=28; FileTransfer=2; AllowUpload=$true; Groups=@(@{Id=0;Count=4;Idle=4})
            Models=@(@{Id='模型_20261226_123456_abcde123';Name=$model}); Recipes=@('配方'); Jobs=@()}
    Set-LinkFixture $peer.Link 'received' (ConvertTo-Json -InputObject $view -Compress -Depth 4)
}
function Send-HubKey($key,[bool]$ctrl=$false) { $ui.Key($key,0,$false,$ctrl) }
function Invoke-HubKey($kind) {
    $cmd=$ui.Next(0)
    if ($cmd.Kind -ne $kind) {throw "Expected $kind, got $($cmd.Kind)"}
    Invoke-HubCommand $hub $cmd $ui $catalog
}
function Get-Queue { @() }
function Get-Recipes {param([switch]$NamesOnly) [pscustomobject]@{Name='配方'}}
try {
    $hub=New-DeviceHub $modelsHome $folder
    Sync-HubDisplay $hub $ui
    Send-HubKey D $true
    Sync-HubDisplay $hub $ui
    $link=$hub.Devices.local.Link
    $before=$link.AgentMask
    foreach($turn in 1,2) {
        $label=$link.PermissionOptions()[0]
        $cmd=[ComsolCli.UiCommand]@{Kind='Manage';Policy='inline';DeviceId='local';Mode=5;Groups=@(0);Name=$label}
        Invoke-HubCommand $hub $cmd $ui $catalog
        Assert-Hub ($ui.InspectorId -eq 'local' -and ($link.AgentMask -ne $before) -eq ($turn -eq 1)) 'inline permission toggles without leaving device details'
    }
    Send-HubKey Escape
    Send-HubKey F6
    Invoke-HubKey Manage
    Assert-Hub ($ui.ManagedDeviceId -eq 'local' -and $hub.Devices.local.Screen.Stage -eq 'policy') 'F6 on local opens only local grants'
    Send-HubKey Escape
    Invoke-HubKey Link
    Assert-Hub (!$ui.ManagedDeviceId -and $hub.Devices.Count -eq 1) 'leaving local policy cannot start a pairing in the local slot'
    Assert-Hub ($before -eq 15) 'fresh local Agent defaults'
    $script:DesktopTicket=$null
    Send-HubKey F3
    Invoke-HubKey Add
    $draft=Get-HubInvitation $hub
    Assert-Hub ($draft.Id -eq $ui.ManagedDeviceId -and $hub.Devices.Count -eq 2 -and $draft.Screen.Choices.Count -eq 2) 'F3 resumes the unfinished pairing'
    $page=$ui.Frame(112,25) -join ' '
    Assert-Hub ($draft.Screen.Status -eq '本机在这次连接中做什么？' -and
        $draft.Screen.Choices[0].StartsWith('本机作为控制端') -and $draft.Screen.Choices[1].StartsWith('本机作为计算端') -and
        $page.Contains('本机作为控制端') -and $page.Contains('本机作为计算端') -and !$page.Contains('新设备')) 'F3 names this computer and preserves host/join order'
    $script:DesktopTicket="fixture"
    Send-HubKey F3
    Invoke-HubKey Add
    Assert-Hub ($draft.Screen.Stage -in 'address','start') 'desktop opens directly on adapter selection'
    $rev=$draft.Screen.Revision
    $null=$draft.Link.DesktopPair($rev-1,'pairCancel',0)
    Assert-Hub (!$draft.Link.Stopped) 'stale pairing actions are ignored'
    Invoke-HubCommand $hub ([ComsolCli.UiCommand]@{Kind='Link';DeviceId=$draft.Id;Mode=$rev;Policy='pairCancel';Groups=@(0)}) $ui $catalog
    Assert-Hub (!$hub.Devices.Contains($draft.Id)) 'cancel frees unfinished pairing'
    Rename-HubDevice $hub $hub.Devices.local '笔记本'
    $a=New-PeerFixture '实验室 A' $true
    $b=New-PeerFixture '实验室 B' $true
    $x=New-PeerFixture '控制台甲' $false
    $y=New-PeerFixture '控制台乙' $false
    foreach ($bad in @(' ','实验室 B',('X'*25),("bad"+[char]27))) {
        $rejected=$false
        try { Rename-HubDevice $hub $a $bad } catch { $rejected=$true }
        if (!$rejected) {throw 'invalid device name accepted'}
    }
    Assert-Hub ($a.Alias -eq '实验室 A' -and $a.Id -ne $b.Id) 'names are validated independently of IDs'
    Set-FrameFixture $a 'A.mph'
    Set-FrameFixture $b 'B.mph'
    Step-DeviceHub $hub $session $ui $catalog $controllers $agent
    Assert-Hub ($a.State.Frame -and $b.State.Frame -and $x.State.Key -eq $x.Id -and $y.State.Key -eq $y.Id -and
        $x.State.Root -ne $y.State.Root -and ($ui.Frame(112,25) -join '') -match '本机模型') 'one tick serves two controllers and polls two compute hosts without changing local UI'
    $b.State.Frame=[pscustomobject]@{Jobs=@(@{Dir='b'*64;Name='计算项目 B';Status='running';Stage='求解';Pct=47;Group=1})}
    Sync-HubDisplay $hub $ui
    $dashboard=$ui.GetType().GetField('dashboard','Instance,NonPublic').GetValue($ui)
    Assert-Hub ($dashboard[$b.Id][0].Pct -eq 47 -and $dashboard[$b.Id][0].Name -eq '计算项目 B' -and !$ui.Remote) 'inactive host publishes authorized progress'
    $b.State.Frame=[pscustomobject]@{Restricted=$true}
    Sync-HubDisplay $hub $ui
    Assert-Hub ($dashboard[$b.Id].Count -eq 0) 'restriction clears prior dashboard jobs'
    Assert-Hub ($b.Info.Detail -eq '访问受限' -and $a.Info.Detail -ne '访问受限') 'access state belongs to one peer only'
    Set-FrameFixture $b 'B.mph'
    Step-DeviceHub $hub $session $ui $catalog $controllers $agent
    $x.State.Map=@{one=@{status='running';jobDir='jobX'};two=@{status='pending';jobDir='jobX2'}}
    Sync-HubDisplay $hub $ui
    Assert-Hub ($x.Info.Detail -match '运行中 1.*排队 1' -and !$y.Info.Detail) 'only the job owner shows running and queued counts'
    $x.State.Map=@{}
    foreach ($peer in @($a,$b,$a)) {
        Invoke-HubCommand $hub @{Kind='Switch';DeviceId=$peer.Id} $ui $catalog
        $frame=$ui.Frame(112,24) -join ''
        $expected=$peer.State.Frame.Models[0].Name
        if ($ui.ActiveDeviceId -ne $peer.Id -or !$frame.Contains($expected) -or $frame.Contains('本机模型')) { throw "incorrect foreground $expected" }
    }
    Assert-Hub ($ui.ActiveDeviceId -eq $a.Id) 'A to B to A restores the right catalog even for identical model IDs'
    $ui.Key('D',0,$false,$true)
    Send-HubKey DownArrow
    Send-HubKey F6
    Invoke-HubKey Manage
    Assert-Hub ($ui.ManagedDeviceId -eq $b.Id -and $ui.ActiveDeviceId -eq $a.Id -and $b.Screen.Stage -eq 'policy') 'managing B keeps submission target A'
    Send-HubKey F4
    Invoke-HubKey Manage
    Assert-Hub ($b.Screen.Stage -eq 'routes' -and $ui.ActiveDeviceId -eq $a.Id) 'route management stays pinned to the managed peer'
    $rejected=$false
    try { Invoke-HubCommand $hub @{Kind='Link';DeviceId=$x.Id;Mode=$x.Revision;Groups=@(0,0)} $ui $catalog } catch { $rejected=$true }
    Assert-Hub ($rejected -and !$x.Link.AgentMask) 'stale link commands cannot change another device'
    Set-LinkFixture $b.Link 'online' $false
    Set-LinkFixture $b.Link 'stage' 'saved'
    $b.Revision=-1
    Sync-HubDisplay $hub $ui
    Assert-Hub (!$ui.ManagedDeviceId -and $ui.InspectorId -eq $b.Id) 'disconnect returns to selected inspector'
    Sync-HubDisplay $hub $ui
    $rejected=$false
    try { Invoke-HubCommand $hub @{Kind='Switch';DeviceId=$b.Id} $ui $catalog } catch { $rejected=$true }
    Assert-Hub ($rejected -and $ui.ActiveDeviceId -eq $a.Id) 'offline switch does not fall back to local or another host'
    $null=$x.State.Session.Dirs.Add('jobX')
    $null=$y.State.Session.Dirs.Add('jobY')
    $tracked=Get-HubTrackedJobs $hub $session
    Assert-Hub ($tracked.Dirs.Count -eq 2 -and $tracked.Owners['jobY'] -eq '控制台乙' -and !$session.Dirs.Count) 'host progress labels do not become mirrored window jobs'
    $updateView=$hub.Devices
    Invoke-HubCommand $hub @{Kind='Reorder';DeviceId=$a.Id;Name='local'} $ui $catalog
    Assert-Hub ([object]::ReferenceEquals($updateView,$hub.Devices)) 'reorder keeps updater in sync with future additions and removals'
    Assert-Hub (@($hub.Devices.Keys)[0] -eq $a.Id -and $ui.ActiveDeviceId -eq $a.Id) 'order follows identity'
    $ui.GetType().GetMethod('OpenDevices',[Reflection.BindingFlags]'NonPublic,Instance').Invoke($ui,@($b.Id))
    Invoke-HubCommand $hub @{Kind='DeleteDevice';DeviceId=$b.Id} $ui $catalog
    Sync-HubDisplay $hub $ui
    Assert-Hub (!$hub.Devices.Contains($b.Id) -and $a.Link.Online -and $ui.ActiveDeviceId -eq $a.Id) 'removing a peer preserves other links'
    $null=$ui.SwitchDevice('local')
    Close-DeviceHub $hub
    $hub=$null
    # Corrupt or stale profiles never grant access. Directory scanning accepts only the two supported forms.
    foreach ($file in @('device.pair',('device-'+$a.Id+'.pair'),'device-garbage.pair')) {
        [IO.File]::WriteAllBytes((Join-Path $folder $file),[byte[]]@(0))
    }
    $hub=New-DeviceHub $modelsHome $folder
    Sync-HubDisplay $hub $ui
    Assert-Hub (@($hub.Devices.Keys)[0] -eq $a.Id) 'order persists and stale entries drop'
    Assert-Hub ($hub.Devices.Count -eq 3 -and $hub.Devices.local.Name -eq '笔记本' -and $hub.Devices.legacy -and
        $hub.Devices[$a.Id].Name -eq '实验室 A' -and !$hub.Devices.legacy.Link.HasAgent) 'legacy and new profiles coexist, aliases survive restart, invalid grants stay closed'
} finally {
    if ($hub) { Close-DeviceHub $hub }
    $ui.Dispose()
    $target=[IO.Path]::GetFullPath($folder)
    if ([IO.Path]::GetDirectoryName($target) -eq $base -and [IO.Path]::GetFileName($target) -match '^TEMP_hub_[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $target -Force -Recurse
    }
}
