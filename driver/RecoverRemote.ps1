#requires -Version 5.1
# Explicit local recovery only. The queue and its original paths remain authoritative.
function Assert-RecoveryPath([string]$Path) {
    if ($Path -notmatch '^[a-z]:\\' -or $Path.Substring(2).Contains(':') -or
        [IO.Path]::GetFullPath($Path) -ne $Path -or [IO.DriveInfo]::new($Path.Substring(0,3)).DriveType -eq 'Network') {
        throw "路径必须位于本地磁盘 $Path"
    }
    for ($p=$Path; $p; $p=[IO.Path]::GetDirectoryName($p)) {
        try { $attr=[IO.File]::GetAttributes($p) }
        catch [IO.FileNotFoundException] { continue }
        catch [IO.DirectoryNotFoundException] { continue }
        if ($attr -band [IO.FileAttributes]::ReparsePoint) { throw "跳过文件系统链接 $p" }
    }
}

# Enumerate each level explicitly, rejecting links before descending.
function Get-RecoveryFiles([string]$Path) {
    Assert-RecoveryPath $Path
    if ([IO.Directory]::Exists($Path)) {
        foreach ($item in [IO.Directory]::EnumerateFileSystemEntries($Path)) { Get-RecoveryFiles $item }
    } elseif ([IO.File]::Exists($Path)) {
        [IO.FileInfo]::new($Path)
    } else { throw "找不到原文件 $Path" }
}

function Copy-RecoveryItem([string]$Source,[string]$Parent,$Reserved,[switch]$Preview) {
    $files=@(Get-RecoveryFiles $Source)
    $tree=[IO.Directory]::Exists($Source)
    if (!$files.Count) { throw "目录为空 $Source" }
    if (!$tree -and (!$files[0].Length -or [IO.File]::Exists($Source+'.lock'))) { throw "模型为空或正在使用 $Source" }
    $leaf=[IO.Path]::GetFileName($Source)
    $ext=if ($tree) { '' } else { '.mph' }
    $stem=$leaf.Substring(0,$leaf.Length-$ext.Length)
    $bytes=0L
    foreach ($file in $files) { $bytes+=$file.Length }
    for ($i=1; ; $i++) {
        $name=if ($i -eq 1) { $leaf } else { "$stem ($i)$ext" }
        $dest=Join-Path $Parent $name
        Assert-RecoveryPath $dest
        if ($Reserved.ContainsKey($dest)) { continue }
        if (!$tree -and ([IO.File]::Exists($dest+'.lock') -or [IO.File]::Exists($dest+'.status') -or [IO.File]::Exists($dest+'.recovery'))) { continue }
        if (![IO.Directory]::Exists($dest) -and ![IO.File]::Exists($dest)) { break }
        if ([IO.Directory]::Exists($dest) -ne $tree) { continue }
        # Compare only on collisions. Hashing reads streams, including multi-GB solutions.
        $same=$true
        foreach ($file in $files) {
            $target=$dest+$file.FullName.Substring($Source.Length)
            Assert-RecoveryPath $target
            if (![IO.File]::Exists($target) -or [IO.FileInfo]::new($target).Length -ne $file.Length -or
                (Get-FileHash -LiteralPath $target -Algorithm SHA256 -ErrorAction Stop).Hash -ne
                (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256 -ErrorAction Stop).Hash) {
                $same=$false; break
            }
        }
        if ($same) { Write-Host "  已存在 $dest"; return 0L }
    }
    if ($Preview) {
        $Reserved[$dest]=$true
        Write-Host "  将复制 $dest"
        return $bytes
    }
    [void][IO.Directory]::CreateDirectory($Parent)
    $tmp=Join-Path $Parent ('TEMP_'+[guid]::NewGuid().ToString('N'))
    try {
        foreach ($file in $files) {
            $path=$tmp+$file.FullName.Substring($Source.Length)
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
            $reader=[IO.File]::Open($file.FullName,'Open','Read','Read')
            try {
                $writer=[IO.File]::Open($path,'CreateNew','Write','None')
                try { $reader.CopyTo($writer,1048576) } finally { $writer.Dispose() }
            } finally { $reader.Dispose() }
            [IO.File]::SetLastWriteTimeUtc($path,$file.LastWriteTimeUtc)
        }
        if ($tree) { [IO.Directory]::Move($tmp,$dest) } else { [IO.File]::Move($tmp,$dest) }
        Write-Host "  已复制 $dest"
        return $bytes
    } finally {
        if ([IO.Path]::GetDirectoryName($tmp) -eq $Parent -and [IO.Path]::GetFileName($tmp) -cmatch '^TEMP_[0-9a-f]{32}$') {
            if ([IO.Directory]::Exists($tmp)) { [IO.Directory]::Delete($tmp,$true) }
            elseif ([IO.File]::Exists($tmp)) { [IO.File]::Delete($tmp) }
        }
    }
}

function Restore-RemoteFiles([string]$Folder,[string]$Models,[string]$Output,[string]$Filter,[switch]$Preview) {
    if ([string]::IsNullOrWhiteSpace($Filter)) { throw '请指定模型文件名中的一段文字' }
    $root=Join-Path $Folder 'workspaces'
    $queue=@(Get-Queue)
    $reserved=@{}
    foreach ($job in $queue) {
        if ($job.status -notin 'pending','running') { continue }
        foreach ($path in $job.model,$job.solvedFile,$job.resultDir) { if ($path) { $reserved[$path]=$true } }
    }
    $count=0; $bytes=0L; $skipped=0
    foreach ($job in $queue) {
        if ($job.pairId -or $job.status -notin 'done','failed','killed' -or !$job.model -or !$job.resultDir) { continue }
        if ([IO.Path]::GetFileName($job.model).IndexOf($Filter,[StringComparison]::OrdinalIgnoreCase) -lt 0) { continue }
        $pattern='^'+[regex]::Escape($root)+'\\([a-f0-9]{32})\\models\\模型_\d{8}_\d{6}_[a-f0-9]{8}\\[^\\]+\.mph\z'
        if ($job.model -notmatch $pattern) { continue }
        $id=$Matches[1]
        $pair=Join-Path $root $id
        if ([IO.Path]::GetDirectoryName($job.resultDir) -ne (Join-Path $pair 'output') -or
            $job.jobDir -ne (Join-Path $job.resultDir 'log')) { continue }
        $count++
        Write-Host "[$($job.status)] $([IO.Path]::GetFileName($job.model))"
        $parts=[ordered]@{}
        $parts[$job.model]=$Models
        $parts[$job.resultDir]=Join-Path $Output "远程作业\$id\旧作业"
        $marker=Join-Path $job.jobDir 'solved'
        $solved=$job.solvedFile
        if ($solved -and [IO.Path]::GetDirectoryName($solved) -eq (Join-Path $pair 'models\solved') -and
            [IO.Path]::GetExtension($solved) -eq '.mph' -and [IO.File]::Exists($marker)) {
            try {
                Assert-RecoveryPath $marker
                Assert-RecoveryPath $solved
                if ([IO.File]::GetLastWriteTimeUtc($solved) -gt [IO.File]::GetLastWriteTimeUtc($marker)) { throw "已求解模型晚于完成标记，已跳过 $solved" }
                $parts[$solved]=Join-Path $Models 'solved'
            } catch { $skipped++; Write-Warning $_.Exception.Message }
        }
        foreach ($source in $parts.Keys) {
            try {
                if ($reserved.ContainsKey($source)) { throw "作业正在使用，已跳过 $source" }
                $bytes+=Copy-RecoveryItem $source $parts[$source] $reserved -Preview:$Preview
            } catch { $skipped++; Write-Warning $_.Exception.GetBaseException().Message }
        }
    }
    $label=if ($Preview) { '预计复制' } else { '已复制' }
    Write-Host ("匹配 {0} 个旧作业，{1} {2:N2} MiB，跳过 {3} 项。原文件和作业记录均已保留。" -f $count,$label,($bytes/1MB),$skipped)
    if ($skipped) { throw '部分文件未能恢复，请核对以上提示。其余文件可正常使用。' }
}
