#requires -Version 5.1
$ErrorActionPreference='Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
$folder=Join-Path ([IO.Path]::GetTempPath()) ('TEMP_transfer_'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($folder)
try {
$src=(@('CpuGroups','ConsoleUi','PerformanceLog','StudioTransfer')|ForEach-Object { [IO.File]::ReadAllText((Join-Path $PWD "driver/$_.cs")) }) -join [Environment]::NewLine
Add-Type -TypeDefinition $src -ReferencedAssemblies System.dll,System.Core.dll,System.Drawing.dll,System.Windows.Forms.dll
$ui=[ComsolCli.Terminal]::new('v1',[ComsolCli.CpuGroup[]]@([ComsolCli.CpuGroup]@{Count=1}))
$ui.TransferFolder=$folder
$flags=[Reflection.BindingFlags]'Instance,NonPublic'
$page=[Activator]::CreateInstance([ComsolCli.Terminal].GetNestedType('TransferPage','NonPublic'),[object[]]@($ui,[Action]{}))
$page.Size=[Drawing.Size]::new(800,500)
$page.CreateControl()
$page.Sync()
$ui.SetDevices([ComsolCli.DeviceInfo[]]@([ComsolCli.DeviceInfo]@{Id='local';Online=$true},[ComsolCli.DeviceInfo]@{Id='legacy';Online=$true;Controller=$true;Paired=$true}))
$ui.SwitchDevice('legacy')
$ui.SetFileTransfer($true)
$ui.SetJobs([ComsolCli.UiJob[]]@([ComsolCli.UiJob]@{Name='test';Dir=('1'*64);Status='done'}))
$ui.SetTransferState('legacy',7,'ready','',-1,0,$false,'')
$page.Sync()
function Field($name){$page.GetType().GetField($name,$flags).GetValue($page)}
(Field 'path').Text=(Join-Path $PWD 'driver')
(Field 'reload').PerformClick()
1..12|ForEach-Object{Start-Sleep -Milliseconds 50;[Windows.Forms.Application]::DoEvents()}
$page.Sync()
if((Field 'results').Items.Count -ne 1){throw 'results'}
(Field 'results').Items[0].Selected=$true
((Field 'local').Items|Where-Object Text -eq 'StudioTransfer.cs').Selected=$true
$page.Sync()
if(!(Field 'send').Enabled -or !(Field 'download').Enabled){throw 'selection'}
$ui.SetTransferState('legacy',1,'ready','',-1,0,$false,'')
$page.Sync()
if((Field 'send').Enabled -or (Field 'download').Enabled -or (Field 'results').Items.Count){throw 'mask'}
$ui.SetTransferState('legacy',7,'busy','sending',55,0,$false,'')
$page.Sync()
if((Field 'progress').Value -ne 55){throw 'progress'}
$ui.SwitchDevice('local'); $page.Sync(); $ui.SwitchDevice('legacy'); $ui.SetFileTransfer($true)
$ui.SetTransferState('legacy',7,'ready','',-1,0,$false,'')
$page.Sync()
1..10|ForEach-Object{Start-Sleep -Milliseconds 50;[Windows.Forms.Application]::DoEvents()}
$page.Sync()
if(!(Field 'send').Enabled -or !(Field 'download').Enabled){throw 'restore'}
$page.Dispose()
$page=[Activator]::CreateInstance([ComsolCli.Terminal].GetNestedType('TransferPage','NonPublic'),[object[]]@($ui,[Action]{}))
$page.CreateControl()
$page.Sync()
1..15|ForEach-Object{Start-Sleep -Milliseconds 50;[Windows.Forms.Application]::DoEvents()}
$page.Sync()
if(!(Field 'send').Enabled -or !(Field 'download').Enabled){throw 'restart'}
(Field 'send').PerformClick()
$cmd=$ui.Next(100)
if($cmd.Kind -ne 'SendFile' -or $cmd.DeviceId -ne 'legacy' -or $cmd.Name -ne (Join-Path $PWD 'driver\StudioTransfer.cs')){throw 'command'}
. ./driver/Workspace.ps1
Initialize-WorkspaceTypes
$link=[pscustomobject]@{Online=$true;Personal=$true;Last=$null}
$link|Add-Member -MemberType ScriptMethod -Name Queue -Value {param($q) $this.Last=$q;return $true}
$state=New-WorkspaceState
$state.Frame=@{Protocol=28;RemoteMask=7}
Invoke-WorkspaceClient $link $state $cmd $ui $null
if($link.Last.Action -ne 4 -or $link.Last.LocalFile -ne $cmd.Name){throw 'send path'}
$cmd.Name=Join-Path $PWD 'driver'
foreach($kind in 'Download','ReceiveFile'){
    $cmd.Kind=$kind
    Invoke-WorkspaceClient $link $state $cmd $ui $null
    if($link.Last.LocalFolder -ne $cmd.Name){throw 'local destination'}
}
$state.Frame.RemoteMask=1
$blocked=$false
try { Invoke-WorkspaceClient $link $state $cmd $ui $null } catch { $blocked=$_.Exception.Message.Contains('未授权') }
if(!$blocked){throw 'authorization changed'}
'STUDIO TRANSFER PASS'
} finally {
    if($page){$page.Dispose()}
    foreach($id in 'local','legacy'){ [IO.File]::Delete((Join-Path $folder "transfer-$id.txt")) }
    [IO.Directory]::Delete($folder)
    Pop-Location
}