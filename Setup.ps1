param([switch]$Uninstall)
$ErrorActionPreference = 'Stop'
try {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]$identity
    if (!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        $argsLine = '-NoProfile -ExecutionPolicy RemoteSigned -File "' + $PSCommandPath + '"'
        if ($Uninstall) { $argsLine += ' -Uninstall' }
        $child = Start-Process powershell.exe -ArgumentList $argsLine -Verb RunAs -Wait -PassThru
        exit $child.ExitCode
    }
    $taskName = 'NetworkShareTray'
    $folder = Join-Path $env:ProgramFiles $taskName
    $exe = Join-Path $folder 'NetworkShareTray.exe'
    $shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) '网络共享助手.lnk'
    $task = Get-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction SilentlyContinue
    if ($task -and ($task.Actions.Execute -ne $exe -or $task.Principal.UserId -notin @($identity.Name,$identity.User.Value, $env:USERNAME))) {
        throw '任务名称已被其他账户或程序使用。'
    }
    if (Get-Process NetworkShareTray -ErrorAction SilentlyContinue) {
        throw '请先右键单击托盘图标，选择退出程序。'
    }
    if ($Uninstall) {
        if ($task) { Unregister-ScheduledTask -TaskName $taskName -TaskPath '\' -Confirm:$false }
        foreach ($path in $shortcut,$exe,'HKCU:\Software\NetworkShareTray') {
            if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force }
        }
        if ((Test-Path $folder) -and !(Get-ChildItem -LiteralPath $folder -Force)) { Remove-Item -LiteralPath $folder }
        Write-Host '已卸载，现有 Windows 网络共享保持不变。'
    } else {
        $src = Join-Path $PSScriptRoot 'NetworkShareTray.exe'
        if (!(Test-Path -LiteralPath $src)) { throw '请先解压完整安装包，或运行 Build.ps1 后使用 dist 目录。' }
        New-Item -Path $folder -ItemType Directory -Force | Out-Null
        Copy-Item -LiteralPath $src -Destination $exe -Force
        $action = New-ScheduledTaskAction -Execute $exe -Argument '/silent' -WorkingDirectory $folder
        $trigger = New-ScheduledTaskTrigger -AtLogOn -User $identity.Name
        $owner = New-ScheduledTaskPrincipal -UserId $identity.Name -LogonType Interactive -RunLevel Highest
        $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew
        Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $owner -Settings $settings -Force | Out-Null
        $link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
        $link.TargetPath = $exe
        $link.WorkingDirectory = $folder
        $link.Save()
        Start-Process -FilePath $exe
        Write-Host '已安装，下次登录时在托盘中启动。'
    }
} catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
    Read-Host '按回车键退出'
    exit 1
}
