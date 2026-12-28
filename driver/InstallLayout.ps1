#requires -Version 5.1
# Keep user data and shortcuts outside the replaceable installation.
function Install-HubLayout([string]$Application,[string]$ModelsPath,[string]$OutputPath) {
    $parent=[IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Application))
    if (!$parent) { return }
    if (!$ModelsPath) { $ModelsPath=Join-Path $parent 'models' }
    if (!$OutputPath) { $OutputPath=Join-Path $parent 'output' }
    foreach ($folder in @($ModelsPath,$OutputPath)) {
        if ([IO.Path]::IsPathRooted($folder)) { [void][IO.Directory]::CreateDirectory($folder) }
    }
    $shell=$null
    try {
        foreach ($entry in 'ComsolHub.exe','CPU-Check.bat','run.bat','update.bat','update-offline.bat') {
            $link=Join-Path $parent ($entry+'.lnk')
            $target=Join-Path $Application $entry
            if (![IO.File]::Exists($target) -or (Test-Path -LiteralPath $link)) { continue }
            if (!$shell) { $shell=New-Object -ComObject WScript.Shell }
            $temp=Join-Path $parent ('TEMP_'+[guid]::NewGuid().ToString('N')+'.lnk')
            try {
                $shortcut=$shell.CreateShortcut($temp)
                $shortcut.TargetPath=$target
                $shortcut.WorkingDirectory=$Application
                if ($entry -eq 'ComsolHub.exe') { $shortcut.IconLocation=$target+',0' }
                $shortcut.Save()
                [IO.File]::Move($temp,$link)
            } finally {
                if ($shortcut) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shortcut); $shortcut=$null }
                [IO.File]::Delete($temp)
            }
        }
    } finally { if ($shell) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shell) } }
}
