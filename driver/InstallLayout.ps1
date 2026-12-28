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
    foreach ($entry in 'ComsolHub.exe','CPU-Check.bat','run.bat','update.bat','update-offline.bat') {
        $link=Join-Path $parent ($entry+'.lnk')
        $target=Join-Path $Application $entry
        if (![IO.File]::Exists($target) -or (Test-Path -LiteralPath $link)) { continue }
        if (!('ComsolInstall.Shortcut' -as [type])) {
            Add-Type -Path (Join-Path $PSScriptRoot 'Shortcut.cs')
        }
        $temp=Join-Path $parent ('TEMP_'+[guid]::NewGuid().ToString('N')+'.lnk')
        try {
            [ComsolInstall.Shortcut]::Save($temp,$target,$Application)
            [IO.File]::Move($temp,$link)
        } finally { [IO.File]::Delete($temp) }
    }
}
