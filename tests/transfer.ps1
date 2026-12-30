#requires -Version 5.1
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
$source=(@('TerminalLink.cs','PairedWorkspace.cs','LinkAccess.cs','LinkRoutes.cs','SoftwareLog.cs')|ForEach-Object {
    [IO.File]::ReadAllText((Join-Path $repo "driver/$_"))
}) -join [Environment]::NewLine
$source=$source.Replace('if(!ValidAddress(ip)||port<1024)','if(!IPAddress.IsLoopback(ip)||port<1024)')
$source+=@'
namespace ComsolCli {
    using System;
    using System.IO;
    using System.Net;
    using System.Threading;
    public sealed partial class TerminalLink {
        public static void WaitFixture(TerminalLink link,string mode){
            for(int i=0;i<300;i++){
                lock(link.gate){
                    if(link.stage==mode)return;
                    if(link.stage=="error")throw new Exception(link.note);
                }
                Thread.Sleep(40);
            }
            throw new Exception("Timeout: "+mode+" / "+link.stage);
        }
        public static void PairFixture(TerminalLink a,TerminalLink b){
            a.personal=true;
            a.Start(delegate{a.Host(IPAddress.Loopback);});
            WaitFixture(a,"invite");
            string code=a.invitation;
            b.Start(delegate{b.Join(code);});
            WaitFixture(b,"ready");WaitFixture(a,"ready");
        }
        public static void SetPeerMask(TerminalLink link,int peer,int agent){
            lock(link.gate){link.peerMask=peer;link.agentMask=agent;}
        }
        public static void ToggleMoveFixture(TerminalLink link){
            lock(link.gate){
                link.Permissions();link.ChangePermission(link.choices.Length-3);link.Home();
            }
        }
        public static void ToggleDiskFixture(TerminalLink link){
            lock(link.gate){
                link.Permissions();link.ChangePermission(link.choices.Length-2);link.Home();
            }
        }
        public static bool IncompleteTreeFixture(TerminalLink link,string folder) {
            using(var bytes=new MemoryStream()) {
                var w=new BinaryWriter(bytes);
                w.Write(2);w.Write(10L);w.Write(-1);PutText(w,"Incomplete");w.Write(-1L);
                w.Write(0);PutText(w,"data.bin");w.Write(10L);w.Write((byte)1);
                bytes.Position=0;
                try {link.ReceiveFolder(new BinaryReader(bytes),folder,"Incomplete",0);}
                catch(EndOfStreamException) {
                    return !Directory.Exists(Path.Combine(folder,"Incomplete")) &&
                        Directory.GetDirectories(folder,".hub-*").Length==0;
                }
                return false;
            }
        }
        public static bool RejectsIncomingFixture(string folder,string name){
            string path;
            try { using(var stream=CreateIncomingFile(folder,name,out path)){} return false; }
            catch(InvalidDataException){ return true; }
        }
    }
}
'@
Add-Type -TypeDefinition $source -ReferencedAssemblies System.dll,System.Core.dll,System.Security.dll,System.Windows.Forms.dll,System.Web.Extensions.dll
. (Join-Path $repo 'driver/Workspace.ps1')
. (Join-Path $repo 'driver/DeviceHub.ps1')

function Assert($test,$name) { if (-not $test) { throw $name }; Write-Output "PASS $name" }
function Hash-Bytes([byte[]]$data) {
    $sha=[Security.Cryptography.SHA256]::Create()
    try { return [Convert]::ToBase64String($sha.ComputeHash($data)) } finally { $sha.Dispose() }
}
function Hash-File([string]$path) {
    $sha=[Security.Cryptography.SHA256]::Create()
    $stream=[IO.File]::OpenRead($path)
    try { return [Convert]::ToBase64String($sha.ComputeHash($stream)) }
    finally { $stream.Dispose(); $sha.Dispose() }
}
function New-BigFile([string]$path,[long]$length) {
    $chunk=New-Object byte[] (1MB)
    $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($chunk) } finally { $rng.Dispose() }
    $fs=[IO.File]::Create($path)
    try {
        [long]$left=$length
        while ($left -gt 0) {
            $n=[int][Math]::Min([long]$chunk.Length,$left)
            $fs.Write($chunk,0,$n)
            $left-=$n
        }
    } finally { $fs.Dispose() }
}
function Wait-Request($link) {
    for ($i=0;$i -lt 300;$i++) {
        $q=$link.Take()
        if ($q) { return $q }
        Start-Sleep -Milliseconds 20
    }
    throw 'Timed out waiting for a file request'
}
function Finish-Request($link) {
    [ComsolCli.TerminalLink]::WaitFixture($link,'ready')
    return $link.Finish()
}

$base=Join-Path ([IO.Path]::GetTempPath()) ('TEMP_transfer_'+[guid]::NewGuid().ToString('N'))
$control=Join-Path $base 'control'
$compute=Join-Path $base 'compute'
[void][IO.Directory]::CreateDirectory($control)
[void][IO.Directory]::CreateDirectory($compute)
$a=$null
$b=$null
try {
    $a=[ComsolCli.TerminalLink]::new($control,(Join-Path $control 'device.pair'),$false)
    $b=[ComsolCli.TerminalLink]::new($compute,(Join-Path $compute 'device.pair'),$false)
    [ComsolCli.TerminalLink]::PairFixture($a,$b)
    Assert ($a.Allows(4,$false) -and $a.Allows(5,$false) -and !$a.Allows(4,$true) -and !$a.Allows(5,$true)) 'temporary transfers allow the paired human but never an Agent'
    [ComsolCli.TerminalLink]::SetPeerMask($b,7,15)
    Assert (!$b.Allows(4,$true) -and !$b.Allows(5,$true)) 'all Agent permission bits still cannot enable file transfer'
    [ComsolCli.TerminalLink]::SetPeerMask($b,2,0)
    Assert ($b.Allows(4,$false) -and !$b.Allows(5,$false)) 'send follows the compute-side Submit permission'
    [ComsolCli.TerminalLink]::SetPeerMask($b,4,0)
    Assert (!$b.Allows(4,$false) -and $b.Allows(5,$false)) 'receive follows the compute-side Download permission'
    [ComsolCli.TerminalLink]::SetPeerMask($b,7,0)

    $inbox=Join-Path $b.PairRoot 'inbox'
    $bState=@{Root=$b.PairRoot}
    $name='参数 样品.bin'
    $src=Join-Path $control $name
    $bytes=New-Object byte[] 131123
    for ($i=0;$i -lt $bytes.Length;$i++) { $bytes[$i]=[byte](($i*37+11)%256) }
    [IO.File]::WriteAllBytes($src,$bytes)
    $srcHash=Hash-Bytes $bytes
    $q=[ComsolCli.WorkspaceRequest]::new()
    $q.Action=4;$q.LocalFile=$src
    Assert $a.Queue($q) 'queue a manual send'
    $in=Wait-Request $b
    Assert ($in.Action -eq 4 -and !$in.Agent -and $in.Accepted -and $in.FileName -eq $name) 'send reaches the compute inbox as an accepted request'
    $saved=$in.SavedFile
    Assert ($saved -and [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($saved)) -ieq [IO.Path]::GetFullPath($inbox) -and
        [IO.File]::Exists($saved) -and [IO.Path]::GetFileName($saved) -eq $name -and (Hash-File $saved) -eq $srcHash) 'compute streams the original bytes into its workspace inbox'
    Invoke-WorkspaceRequest $in $bState $null $null
    Assert ($in.Result.Contains($saved)) 'compute handler reports the saved inbox path'
    $in.Completed=$true
    $done=Finish-Request $a
    Assert ($done -and $done.Accepted -and $done.Result.Contains($saved)) 'control receives the saved compute-side path'

    $q=[ComsolCli.WorkspaceRequest]::new()
    $q.Action=4;$q.LocalFile=$src
    Assert $a.Queue($q) 'queue a duplicate filename'
    $in=Wait-Request $b
    $again=$in.SavedFile
    Assert ($again -ne $saved -and [IO.File]::Exists($again) -and [IO.Path]::GetFileName($again) -eq '参数 样品 (2).bin' -and
        (Hash-File $again) -eq $srcHash) 'a duplicate filename gets a separate new file'
    Invoke-WorkspaceRequest $in $bState $null $null
    $in.Completed=$true
    $done=Finish-Request $a
    Assert ($done.Accepted -and (Hash-File $saved) -eq $srcHash -and $done.Result.Contains($again)) 'receiving a duplicate never overwrites the first file'

    $replyName='结果 值.csv'
    $replyBytes=[Text.Encoding]::UTF8.GetBytes("波长,透过率`n808,0.97`n")
    $replySource=Join-Path $compute $replyName
    [IO.File]::WriteAllBytes($replySource,$replyBytes)
    $replyHash=Hash-Bytes $replyBytes
    $dest=Join-Path $control '收到'
    $q=[ComsolCli.WorkspaceRequest]::new()
    $q.Action=5;$q.LocalFolder=$dest
    Assert $a.Queue($q) 'queue a receive request'
    $in=Wait-Request $b
    Assert ($in.Action -eq 5 -and !$in.Agent -and [string]::IsNullOrEmpty($in.LocalFolder) -and
        [string]::IsNullOrEmpty($in.FileName)) 'receive request asks compute to choose a file without exposing the destination'
    $in.FileName=$replyName;$in.LocalFile=$replySource
    $in.Accepted=$true;$in.Completed=$true
    $done=Finish-Request $a
    Assert ($done -and $done.Accepted -and [IO.Path]::GetFileName($done.LocalFolder) -eq $replyName -and
        (Hash-File $done.LocalFolder) -eq $replyHash) 'compute file arrives in the selected control directory'

    $q=[ComsolCli.WorkspaceRequest]::new()
    $q.Action=5;$q.LocalFolder=$dest
    Assert $a.Queue($q) 'queue a second receive request'
    $in=Wait-Request $b
    $in.FileName=$replyName;$in.LocalFile=$replySource
    $in.Accepted=$true;$in.Completed=$true
    $doneAgain=Finish-Request $a
    Assert ($doneAgain.Accepted -and $doneAgain.LocalFolder -ne $done.LocalFolder -and
        [IO.Path]::GetFileName($doneAgain.LocalFolder) -eq '结果 值 (2).csv' -and
        (Hash-File $doneAgain.LocalFolder) -eq $replyHash) 'received duplicate also gets a new name on the control computer'

    $before=@([IO.Directory]::GetFiles($dest)).Count
    $q=[ComsolCli.WorkspaceRequest]::new()
    $q.Action=5;$q.LocalFolder=$dest
    Assert $a.Queue($q) 'queue a receive request that the compute user cancels'
    $in=Wait-Request $b
    $in.Result='计算端已取消选择文件';$in.Accepted=$false;$in.Completed=$true
    $done=Finish-Request $a
    Assert (!$done.Accepted -and $done.Result.Contains('取消') -and @([IO.Directory]::GetFiles($dest)).Count -eq $before) 'cancelling on the compute side writes no file'

    $bigName='大文件 流式传输.bin'
    $bigSrc=Join-Path $control $bigName
    $bigSize=[long](64MB+1MB+123)
    New-BigFile $bigSrc $bigSize
    $bigHash=Hash-File $bigSrc

    $q=[ComsolCli.WorkspaceRequest]::new()
    $q.Action=4;$q.LocalFile=$bigSrc
    Assert $a.Queue($q) 'queue a file larger than the old 64 MiB in-memory limit'
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $in=$null;$sendSeenA=$false;$recvSeenB=$false;$sendNoteA='';$recvNoteB=''
    while (-not $in) {
        if ($watch.Elapsed.TotalSeconds -gt 120) { throw 'Timed out sending the large file' }
        $s=$a.Read(-1)
        if ($s -and $s.Percent -gt 0 -and $s.Percent -lt 100 -and $s.Note -match '^发送') {
            if (!$sendSeenA) { $sendNoteA=$s.Note }; $sendSeenA=$true
        }
        $s=$b.Read(-1)
        if ($s -and $s.Percent -gt 0 -and $s.Percent -lt 100 -and $s.Note -match '^接收') {
            if (!$recvSeenB) { $recvNoteB=$s.Note }; $recvSeenB=$true
        }
        $in=$b.Take()
        if (-not $in) { Start-Sleep -Milliseconds 1 }
    }
    $sendSeconds=$watch.Elapsed.TotalSeconds
    $bigSaved=$in.SavedFile
    Assert ($in.Action -eq 4 -and $in.Accepted -and $in.FileName -eq $bigName -and $bigSaved) 'the full request arrives after streaming a file above 64 MiB'
    Assert ((Get-Item -LiteralPath $bigSaved).Length -eq $bigSize -and (Hash-File $bigSaved) -eq $bigHash) 'the large file is complete and byte-identical without a per-file cap'
    Invoke-WorkspaceRequest $in $bState $null $null
    $in.Completed=$true
    $done=Finish-Request $a
    Assert ($done.Accepted -and $done.Result.Contains($bigSaved)) 'compute confirms the large file and the control receives the path'
    Assert ($sendSeenA -and $recvSeenB) ("large send updates both progress bars (sender=$sendSeenA receiver=$recvSeenB seconds=$sendSeconds)")
    Assert ($sendNoteA -match '^发送' -and $sendNoteA.Contains($bigName) -and $sendNoteA -match '剩余' -and
        $recvNoteB -match '^接收' -and $recvNoteB.Contains($bigName) -and $recvNoteB -match 'MB') 'progress notes show direction, filename, bytes and remaining time'

    $bigDest=Join-Path $control '收到大文件'
    $q=[ComsolCli.WorkspaceRequest]::new()
    $q.Action=5;$q.LocalFolder=$bigDest
    Assert $a.Queue($q) 'request the large file back from the compute side'
    $in=Wait-Request $b
    Assert ($in.Action -eq 5 -and !$in.Agent -and [string]::IsNullOrEmpty($in.FileName)) 'compute receives the large-file request before choosing the file'
    $in.FileName=$bigName;$in.LocalFile=$bigSrc
    $in.Accepted=$true;$in.Completed=$true
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $done=$null;$recvSeenA=$false;$sendSeenB=$false;$recvNoteA='';$sendNoteB=''
    while (-not $done) {
        if ($watch.Elapsed.TotalSeconds -gt 120) { throw 'Timed out receiving the large file' }
        $s=$a.Read(-1)
        if ($s -and $s.Percent -gt 0 -and $s.Percent -lt 100 -and $s.Note -match '^接收') {
            if (!$recvSeenA) { $recvNoteA=$s.Note }; $recvSeenA=$true
        }
        $s=$b.Read(-1)
        if ($s -and $s.Percent -gt 0 -and $s.Percent -lt 100 -and $s.Note -match '^发送') {
            if (!$sendSeenB) { $sendNoteB=$s.Note }; $sendSeenB=$true
        }
        $done=$a.Finish()
        if (-not $done) { Start-Sleep -Milliseconds 1 }
    }
    $recvSeconds=$watch.Elapsed.TotalSeconds
    Assert ($done.Accepted -and [IO.Path]::GetDirectoryName($done.LocalFolder) -ieq [IO.Path]::GetFullPath($bigDest) -and
        [IO.Path]::GetFileName($done.LocalFolder) -eq $bigName -and (Get-Item -LiteralPath $done.LocalFolder).Length -eq $bigSize -and
        (Hash-File $done.LocalFolder) -eq $bigHash) 'the large compute-side file arrives intact on the control computer'
    Assert ($recvSeenA -and $sendSeenB) ("large receive updates both progress bars (receiver=$recvSeenA sender=$sendSeenB seconds=$recvSeconds)")
    Assert ($recvNoteA -match '^接收' -and $recvNoteA.Contains($bigName) -and $recvNoteA -match 'MB' -and
        $sendNoteB -match '^发送' -and $sendNoteB.Contains($bigName) -and $sendNoteB -match '剩余') 'receive-side progress notes show the transferred bytes and estimate'

    foreach ($operation in 4,5) {
        $q=[ComsolCli.WorkspaceRequest]::new()
        $q.Action=$operation;$q.Agent=$true;$q.LocalFolder=$dest;$q.LocalFile=$src
        Assert $a.Queue($q) "queue Agent file operation $operation"
        $done=Finish-Request $a
        Assert (!$done.Accepted -and $done.Result.Contains('Agent') -and !$b.Take()) "Agent file operation $operation is rejected before dispatch"
    }

    [ComsolCli.TerminalLink]::SetPeerMask($b,0,0)
    foreach ($operation in 4,5) {
        $q=[ComsolCli.WorkspaceRequest]::new()
        $q.Action=$operation;$q.LocalFolder=$dest;$q.LocalFile=$src
        Assert $a.Queue($q) "queue unauthorized human file operation $operation"
        $done=Finish-Request $a
        Assert (!$done.Accepted -and $done.Result.Contains('未授权') -and !$b.Take()) "compute policy rejects file operation $operation"
    }
    [ComsolCli.TerminalLink]::SetPeerMask($b,7,0)

    foreach ($bad in '..\escape.txt','sub/file.txt','') {
        Assert ([ComsolCli.TerminalLink]::RejectsIncomingFixture($inbox,$bad)) "unsafe filename '$bad' is rejected"
    }

    $handlerRoot=Join-Path $base 'handler'
    $handlerInbox=Join-Path $handlerRoot 'inbox'
    [void][IO.Directory]::CreateDirectory($handlerInbox)
    $state=@{Root=$handlerRoot}
    $handledPath=Join-Path $handlerInbox $replyName
    [IO.File]::WriteAllBytes($handledPath,$replyBytes)
    $handled=[ComsolCli.WorkspaceRequest]::new()
    $handled.Action=4;$handled.SavedFile=$handledPath
    Invoke-WorkspaceRequest $handled $state $null $null
    Assert ([IO.File]::Exists($handledPath) -and $handled.Result.Contains($handledPath) -and
        (Hash-File $handledPath) -eq $replyHash) 'compute handler accepts the already-saved file only from its workspace inbox'
    $outside=Join-Path $base 'outside.bin'
    [IO.File]::WriteAllBytes($outside,$replyBytes)
    $badHandled=[ComsolCli.WorkspaceRequest]::new()
    $badHandled.Action=4;$badHandled.SavedFile=$outside
    $rejected=$false
    try { Invoke-WorkspaceRequest $badHandled $state $null $null } catch { $rejected=$true }
    Assert $rejected 'compute handler rejects a saved path outside the inbox'

    $script:testSendPath=$replySource
    function Show-WorkspaceOpenFile([string]$Title) { return $script:testSendPath }
    $handled=[ComsolCli.WorkspaceRequest]::new()
    $handled.Action=5
    Invoke-WorkspaceRequest $handled $state $null $null
    Assert ($handled.FileName -eq $replyName -and $handled.LocalFile -eq $replySource -and
        [string]::IsNullOrEmpty($handled.SavedFile) -and $null -eq $handled.GetType().GetProperty('FileData')) 'compute handler only records the chosen path and has no in-memory file buffer'

    $script:testSendPath=$null
    $handled=[ComsolCli.WorkspaceRequest]::new()
    $handled.Action=5
    $cancelled=$false
    try { Invoke-WorkspaceRequest $handled $state $null $null } catch { $cancelled=$true }
    Assert ($cancelled -and $handled.Result.Contains('取消')) 'closing the compute-side file picker cancels without a file'
    function Invoke-DiskFixture([int]$action,[string]$path) {
        $cmd=@{Kind=@{7='DiskList';8='DiskPut';9='DiskGet'}[$action];JobDir=$path;Name=$src}
        if ($action -eq 9) {$cmd.Name=$control}
        $mockFrame=@{Protocol=28;DiskMask=7;RemoteMask=7}
        Invoke-WorkspaceClient $a @{Frame=$mockFrame} $cmd @{Remote=$true} $null
        Finish-Request $a
    }
    $disk=[ComsolCli.WorkspaceRequest]::new()
    $disk.Action=7;$disk.RemotePath=''
    Assert (!$b.DiskMask -and !$a.Queue($disk)) 'old pair and old capability frame grant no disk access'
    [ComsolCli.TerminalLink]::ToggleDiskFixture($b)
    $reopen=[ComsolCli.TerminalLink]::new($compute,(Join-Path $compute 'device.pair'),$false)
    try { Assert ($reopen.DiskMask -eq 7) 'human disk grant persists for this pairing' } finally { $reopen.Dispose() }
    $b.Publish('{"DiskMask":7}')
    for ($i=0;$i -lt 200;$i++) {
        if ($a.Snapshot() -like '*DiskMask*') {break}
        Start-Sleep -Milliseconds 20
    }
    $cleanup=[ComsolCli.TerminalLink]::new($control,(Join-Path $control 'temp.pair'),$false)
    try { Assert ([ComsolCli.TerminalLink]::IncompleteTreeFixture($cleanup,$control)) 'aborted folder leaves no visible or partial tree' }
    finally { $cleanup.Dispose() }
    $oldFolder=[ComsolCli.WorkspaceRequest]@{Action=8;FolderTransfer=$true;RemotePath=$compute;LocalFile=$control}
    Assert (!$a.Queue($oldFolder)) 'old peer never receives a folder opcode'
    $edit=[ComsolCli.WorkspaceRequest]@{Action=8;Edit='mkdir';RemotePath=$compute;LocalFile='test'}
    Assert (!$a.Queue($edit)) 'old peers never receive edit frames'
    $b.Publish('{"DiskMask":7,"FolderTransfer":1,"DiskEdit":2}')
    for ($i=0;$i -lt 200;$i++) {
        if ($a.Snapshot() -like '*FolderTransfer*') {break}
        Start-Sleep -Milliseconds 20
    }
    $edit.Agent=$true
    Assert (!$a.Queue($edit)) 'Agent cannot edit disks'
    $oldFolder.Agent=$true
    Assert (!$a.Queue($oldFolder)) 'folder transfers are unavailable to Agent'
    foreach($action in 7,8,9){
        $disk.Action=$action;$disk.Agent=$true
        Assert (!$a.Queue($disk) -and !$b.Allows($action,$true)) "no Agent disk operation $action"
    }
    $roots=Invoke-DiskFixture 7 ''
    Assert ($roots.Accepted -and ($roots.DiskRows -like ([IO.Path]::GetPathRoot($base)+'*'))) 'list local drives'
    $folder=Join-Path $compute '目录 空格'
    [void][IO.Directory]::CreateDirectory($folder)
    $dst=Join-Path $folder $name
    [IO.File]::WriteAllText($dst,'original')
    $put=Invoke-DiskFixture 8 $folder
    $copy=Join-Path $folder '参数 样品 (2).bin'
    Assert ($put.Accepted -and [IO.File]::ReadAllText($dst) -eq 'original' -and (Hash-File $copy) -eq $srcHash) 'send to arbitrary folder with collision avoidance'
    $listed=Invoke-DiskFixture 7 $folder
    Assert ($listed.Accepted -and $listed.DiskRows.Length -eq 2) 'list files in selected remote folder'
    $get=Invoke-DiskFixture 9 $copy
    Assert ($get.Accepted -and (Hash-File $get.LocalFolder) -eq $srcHash) 'receive remote file without compute-side picker'
    function Invoke-FolderFixture($kind,$localPath,$remotePath) {
        $cmd=@{Kind=$kind;Name=$localPath;JobDir=$remotePath;Policy='folder'}
        Invoke-WorkspaceClient $a @{Frame=@{Protocol=28;DiskMask=7;RemoteMask=7;FolderTransfer=1}} $cmd @{Remote=$true} $null
        Finish-Request $a
    }
    $tree=Join-Path $control '实验 01'
    [void][IO.Directory]::CreateDirectory((Join-Path $tree '子目录\空目录'))
    [IO.File]::Copy($src,(Join-Path $tree '子目录\样品.bin'))
    [IO.File]::WriteAllText((Join-Path $tree '空文件.txt'),'')
    $remoteTree=Join-Path $folder '实验 01'
    Assert (!(Invoke-FolderFixture DiskPut $src $folder).Accepted) 'failed folder scan leaves the link usable'
    $uploaded=Invoke-FolderFixture DiskPut $tree $folder
    Assert ($uploaded.Accepted -and [IO.Directory]::Exists((Join-Path $remoteTree '子目录\空目录')) -and
        (Hash-File (Join-Path $remoteTree '子目录\样品.bin')) -eq $srcHash) 'upload folder preserves nested data and empty directories'
    $downloaded=Invoke-FolderFixture DiskGet $control $remoteTree
    $returned=Join-Path $control '实验 01 (2)'
    Assert ($downloaded.Accepted -and $downloaded.LocalFolder -eq $returned -and
        (Hash-File (Join-Path $returned '子目录\样品.bin')) -eq $srcHash -and
        (Get-Item -LiteralPath (Join-Path $returned '空文件.txt')).Length -eq 0) 'download folder avoids collisions and preserves empty files'
    Assert ((Invoke-FolderFixture DiskPut (Join-Path $tree '子目录\空目录') $folder).Accepted -and
        [IO.Directory]::Exists((Join-Path $folder '空目录'))) 'empty root folder'
    Assert (!(Invoke-FolderFixture DiskGet $control $dst).Accepted) 'wrong source kind rejected'
    function Invoke-EditFixture($action,$path,$value) {
        $cmd=@{Kind='DiskPut';Name=$value;JobDir=$path;Policy=$action}
        Invoke-WorkspaceClient $a @{Frame=@{Protocol=28;DiskMask=7;RemoteMask=7;DiskEdit=2}} $cmd @{Remote=$true} $null
        Finish-Request $a
    }
    $dest=Join-Path $folder '整理'
    Assert ((Invoke-EditFixture mkdir $folder '整理').Accepted -and (Test-Path -LiteralPath $dest)) 'create directory'
    Assert (!(Invoke-EditFixture mkdir $folder '..\out').Accepted) 'reject nested name'
    Assert (!(Invoke-EditFixture rename $dst 'new').Accepted) 'legacy read/add permission cannot rename'
    [ComsolCli.TerminalLink]::ToggleMoveFixture($b)
    Assert ((Invoke-EditFixture copy $remoteTree $dest).Accepted -and (Test-Path -LiteralPath (Join-Path $dest '实验 01\子目录\空目录'))) 'copy remote tree'
    Assert (!(Invoke-EditFixture move $folder $dest).Accepted) 'prevent recursive move'
    Assert ((Invoke-EditFixture rename $dest '已整理').Accepted) 'rename directory'
    $new=Join-Path $folder '已整理'
    Assert ((Invoke-EditFixture move $copy $new).Accepted -and !(Test-Path -LiteralPath $copy)) 'move to sibling'
    function Invoke-CutFixture($kind,$source,$target){
        $cmd=@{Kind=$kind;Name=$source;JobDir=$target;Policy='cut'}
        Invoke-WorkspaceClient $a @{Frame=@{Protocol=28;DiskMask=7;DiskEdit=2;FolderTransfer=1}} $cmd @{Remote=$true} $null
        Finish-Request $a
    }
    $original=Join-Path $tree '空文件.txt'
    Assert (!(Invoke-CutFixture DiskPut $original $dst).Accepted -and (Test-Path -LiteralPath $original)) 'invalid target keeps source'
    Assert ((Invoke-CutFixture DiskPut $original $folder).Accepted -and !(Test-Path -LiteralPath $original) -and
        (Test-Path -LiteralPath (Join-Path $tree '.hub-recovery\空文件.txt'))) 'cut to worker after receipt'
    Assert ((Invoke-CutFixture DiskGet $control $new).Accepted -and !(Test-Path -LiteralPath $new) -and
        (Test-Path -LiteralPath (Join-Path $control '已整理\实验 01\子目录\空目录'))) 'cut tree to controller after receipt'
    $localEdit=[Delegate]::CreateDelegate([Func[string,string,string,string]],[ComsolCli.TerminalLink].GetMethod('EditLocal'))
    Assert ($localEdit.Invoke('copy',$dst,$folder) -eq $copy) 'local copy uses free name'
    Assert (!(Invoke-EditFixture rename $copy $name).Accepted -and [IO.File]::ReadAllText($dst) -eq 'original') 'rename never overwrites'
    foreach($bad in '\\host\share','C:relative','\\?\C:\',($folder+'\..'),($dst+':ads'),($folder+'\NUL.txt')){
        Assert (!(Invoke-DiskFixture 7 $bad).Accepted) 'reject network, device or ambiguous path'
    }
    [ComsolCli.TerminalLink]::SetPeerMask($b,1,31)
    Assert (!(Invoke-DiskFixture 8 $folder).Accepted -and !(Invoke-DiskFixture 9 $copy).Accepted) 'server independently enforces upload and download bits'
    Assert (!(Invoke-FolderFixture DiskPut $tree $folder).Accepted -and !(Invoke-FolderFixture DiskGet $control $remoteTree).Accepted) 'server independently enforces folder permissions'
    [ComsolCli.TerminalLink]::SetPeerMask($b,7,0)
    [ComsolCli.TerminalLink]::ToggleDiskFixture($b)
    Assert (!$b.DiskMask -and !(Invoke-DiskFixture 7 $folder).Accepted) 'revocation stops stale client before listing'
    # Two independent TLS pairs. The second worker never sees the controller's paths.
    $other=[IO.Directory]::CreateDirectory((Join-Path $base 'second')).FullName
    $c=[ComsolCli.TerminalLink]::new($control,(Join-Path $control 'second.pair'),$false)
    $d=[ComsolCli.TerminalLink]::new($other,(Join-Path $other 'second.pair'),$false)
    function Publish-Disk($server,$client,$frame){
        $server.Publish(($frame|ConvertTo-Json -Compress))
        for($i=0;$i -lt 250;$i++){
            if ($client.Snapshot() -like '*DiskMask*') {return}
            Start-Sleep -Milliseconds 20
        }
        throw 'waiting for file capability'
    }
    function Copy-Fixture($source,$dest,[bool]$treeCopy=$false){
        if (!$a.CopyToPeer($c,$source,$dest,$treeCopy)) {throw "relay not queued $source"}
        $receipt=Finish-Request $a
        $otherReceipt=Finish-Request $c
        if (!$receipt.Accepted -or !$otherReceipt.RelayTarget) {throw "relay failed $($receipt.Result)"}
        $receipt.Result
    }
    try {
        [ComsolCli.TerminalLink]::PairFixture($c,$d)
        [ComsolCli.TerminalLink]::SetPeerMask($d,7,0)
        if (!$d.DiskMask) {[ComsolCli.TerminalLink]::ToggleDiskFixture($d)}
        if (!$b.DiskMask) {[ComsolCli.TerminalLink]::ToggleDiskFixture($b)}
        Publish-Disk $d $c @{DiskMask=7;FolderTransfer=1}
        Assert (!$a.CopyToPeer($a,$dst,$other,$false)) 'cannot relay to same pairing'
        $receipt=Copy-Fixture $bigSaved $other
        Assert ((Hash-File (Join-Path $other ([IO.Path]::GetFileName($bigSaved)))) -eq $bigHash) 'relay file larger than 64 MiB without controller staging'
        $relayHash=Hash-File $copy
        $file=Join-Path $other $name
        [IO.File]::WriteAllText($file,'keep')
        $receipt=Copy-Fixture $copy $other
        Assert ((Hash-File (Join-Path $other ([IO.Path]::GetFileName($copy)))) -eq $relayHash -and [IO.File]::ReadAllText($file) -eq 'keep') 'stream remote file between authenticated workers'
        $receipt=Copy-Fixture $copy $other
        Assert ($receipt -like '* (2) (2).bin' -and [IO.File]::Exists($copy)) 'relay never replaces or moves source'
        $receipt=Copy-Fixture $remoteTree $other $true
        $destTree=Join-Path $other ([IO.Path]::GetFileName($remoteTree))
        Assert ([IO.Directory]::Exists((Join-Path $destTree '子目录\空目录')) -and (Hash-File (Join-Path $destTree '子目录\样品.bin')) -eq $srcHash) 'relay folder tree with empty directory'
        [ComsolCli.TerminalLink]::TeamManaged=$true
        $owner='d'*32
        $grant=[datetime]::MaxValue.Ticks
        $in=Join-Path $compute 'member'
        $out=Join-Path $other 'member'
        $b.TeamGrant(7,0,$owner);$d.TeamGrant(7,0,$owner)
        $b.MemberStorage($owner,[string[]]@($in,$folder,'',''),$grant)
        $d.MemberStorage($owner,[string[]]@($out,'','',''),$grant)
        $team=@{TeamId='a'*32;Me=$owner;Bound=$true}
        $frame=@{DiskMask=7;FolderTransfer=1;TeamVersion=1;Team=$team;HubVersion='v5.4.0'}
        Publish-Disk $b $a $frame
        Assert (!$a.CopyToPeer($c,'J:\file',$other,$false)) 'team cannot copy to a personal device'
        $team.TeamId='f'*32
        Publish-Disk $d $c $frame
        Assert (!$a.CopyToPeer($c,'J:\file','T:\',$false)) 'reject cross-team relay'
        $team.TeamId='a'*32
        $team.Me='b'*32
        Publish-Disk $d $c $frame
        Assert (!$a.CopyToPeer($c,'J:\file','T:\',$false)) 'reject cross-member relay'
        $team.Me=$owner
        Publish-Disk $d $c $frame
        $roots=Invoke-DiskFixture 7 ''
        Assert ($roots.Accepted -and $roots.DiskRows.Count -eq 2 -and $roots.DiskRows[0].StartsWith('T:\')) 'only virtual member volumes'
        Assert (!(Invoke-DiskFixture 7 $folder).Accepted -and !(Invoke-DiskFixture 7 'T:\..\').Accepted -and !(Invoke-DiskFixture 8 'J:\').Accepted) 'deny physical, parent and job writes'
        Assert (!$b.Allows(9,$true) -and !$b.DiskEdit) 'no Agent or unmanaged edits'
        $relayUi=[pscustomobject]@{Remote=$true;ActiveDeviceId='left';Token=''}
        $relayUi | Add-Member ScriptMethod Notify {param($message)}
        $relayUi | Add-Member ScriptMethod SetPeerFolders {param($token,$rows,$message) if (!$message) {$this.Token=$token}}
        $devices=@{left=@{Id='left';Link=$a;State=@{Frame=$frame}};right=@{Id='right';Link=$c;State=@{Frame=$frame}}}
        $cmd=@{Kind='PeerBrowse';DeviceId='left';PeerId='right';FileScope=($team.TeamId+'/'+$owner);Name='T:\';BrowseToken='test'}
        Invoke-HubFileCopy @{Devices=$devices} $cmd $relayUi
        [ComsolCli.TerminalLink]::WaitFixture($c,'ready')
        Step-WorkspaceClient $c $devices.right.State $relayUi @() $false
        Assert ($relayUi.Token -eq 'test') 'destination browse routes its own receipt'
        $cmd.Kind='PeerCopy';$cmd.JobDir='J:\'+[IO.Path]::GetFileName($copy)
        Invoke-HubFileCopy @{Devices=$devices} $cmd $relayUi
        [ComsolCli.TerminalLink]::WaitFixture($a,'ready')
        [ComsolCli.TerminalLink]::WaitFixture($c,'ready')
        Step-WorkspaceClient $c $devices.right.State $relayUi @() $false
        Step-WorkspaceClient $a $devices.left.State $relayUi @() $false
        Assert ($devices.left.State.TransferSuccess -and $devices.left.State.TransferSequence -eq 1 -and !$devices.right.State.TransferSequence) 'only source queue completes'
        $receipt=$devices.left.State.TransferResult
        Assert ($receipt -like '已保存到计算端：T:\*' -and (Hash-File (Join-Path $out ([IO.Path]::GetFileName($copy)))) -eq $relayHash) 'team relay uses private roots and virtual receipts'
        $b.TeamGrant(3,0,$owner)
        Assert (!(Invoke-DiskFixture 9 ('J:\'+[IO.Path]::GetFileName($copy))).Accepted) 'server enforces revocation despite stale capability'
        $b.MemberStorage($owner,[string[]]@($in,$folder,'',''),1)
        Assert (!$b.DiskMask) 'expired team authorization closes disk access'
    } finally {
        [ComsolCli.TerminalLink]::TeamManaged=$false
        $c.Dispose();$d.Dispose()
    }
    Write-Output 'TRANSFER ALL PASS'
} finally {
    if ($a) { $a.Dispose() }
    if ($b) { $b.Dispose() }
    if (Test-Path -LiteralPath $base) { Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue }
}
