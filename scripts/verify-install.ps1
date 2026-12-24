param([Parameter(Mandatory)][string]$Msi, [string]$Exe)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This destructive install/recovery test is restricted to disposable GitHub-hosted CI runners.' }
function Install([string[]]$Arguments) {
    $process = Start-Process msiexec.exe -ArgumentList $Arguments -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -notin 0,3010) { throw "Windows Installer failed: $($process.ExitCode)" }
}
function Rpc([string]$Method = 'snapshot') {
    $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', 'MkRgb.Hardware.v1', [IO.Pipes.PipeDirection]::InOut)
    try {
        $pipe.Connect(10000)
        $bytes = [Text.Encoding]::UTF8.GetBytes((@{ Method=$Method; Payload=''; Version=1 } | ConvertTo-Json -Compress))
        $pipe.Write([BitConverter]::GetBytes($bytes.Length)); $pipe.Write($bytes); $pipe.Flush()
        $reader = [IO.BinaryReader]::new($pipe)
        $count = $reader.ReadInt32()
        if($count -lt 1 -or $count -gt 4000000) { throw 'Invalid snapshot length' }
        $result = [Text.Encoding]::UTF8.GetString($reader.ReadBytes($count)) | ConvertFrom-Json
        if(-not $result.Success) { throw $result.Error }
        return ($result.Payload | ConvertFrom-Json)
    } finally { $pipe.Dispose() }
}
function Snapshot { if (-not (Rpc).At) { throw 'Snapshot is missing its timestamp' } }
function RgbReady {
    # Regression: a clean install used to report success although --config did not exist.
    # Rpc throws when the service reports failure. Newer services reply with a (often empty) list of
    # detection warnings, so the reply itself is not a pass/fail value.
    $warnings = Rpc 'startRgb'
    foreach ($warning in @($warnings)) { if ($warning) { Write-Output "Backend note: $warning" } }
    if (-not (Test-Path (Join-Path $env:ProgramData 'MK RGB/OpenRGB'))) { throw 'RGB configuration directory was not created' }
    $client = [Net.Sockets.TcpClient]::new()
    try { $client.Connect('127.0.0.1', 6743) } finally { $client.Dispose() }
}
$app = Join-Path $env:ProgramFiles 'MK RGB\MK RGB.exe'
$data = Join-Path $env:ProgramData 'MK RGB'
$start = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$errors = Join-Path $env:LOCALAPPDATA 'MK RGB\last-error.txt'
function StartApp {
    # Next to the clock, the way it runs all day.
    $process = Start-Process -FilePath $app -ArgumentList '--background' -PassThru
    $null = $process.Handle # Without this PowerShell forgets the exit code.
    if ($process.WaitForExit(12000)) { throw "MK RGB ended by itself with code $($process.ExitCode)" }
    $process
}
function Closed($Process, [string]$When) {
    if (-not $Process.WaitForExit(1000)) { throw "MK RGB still runs after $When" }
    $Process.ExitCode
}
$full = (Resolve-Path -LiteralPath $Msi).Path
$logs = Join-Path $PWD 'artifacts/install-logs'
New-Item -ItemType Directory -Force $logs | Out-Null
# Everybody may create folders here, so somebody could put files for the service in place before MK RGB is installed.
New-Item -ItemType Directory -Force (Join-Path $data 'OpenRGB/plugins') | Out-Null
[IO.File]::WriteAllText((Join-Path $data 'OpenRGB/plugins/planted.txt'), 'This must never be used.')
& icacls.exe $data /setowner '*S-1-5-32-545' /t /q | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'The planted folder could not be prepared' }
try {
    Install @('/i', ('"'+$full+'"'), '/qn', '/norestart', '/L*v', ('"'+$logs+'\install.log"'))
    (Get-Service MkRgbHardware).WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
    Snapshot
    RgbReady
    if (Test-Path (Join-Path $data 'OpenRGB/plugins/planted.txt')) { throw 'The service uses a folder that somebody else made' }
    if (@(Get-ChildItem -LiteralPath $env:ProgramData -Directory -Filter 'MK RGB (not used *').Count -ne 1) { throw 'The planted folder was not moved aside' }
    $rules = Get-Acl -LiteralPath $data
    if ($rules.GetOwner([Security.Principal.SecurityIdentifier]).Value -notin 'S-1-5-18','S-1-5-32-544') { throw 'The data folder has the wrong owner' }
    if ($rules.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]) | Where-Object { $_.IdentityReference.Value -notin 'S-1-5-18','S-1-5-32-544' }) { throw 'Other people can reach the data folder' }
    Install @('/fa', ('"'+$full+'"'), '/qn', '/norestart', '/L*v', ('"'+$logs+'\repair.log"'))
    (Get-Service MkRgbHardware).WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
    Snapshot
    $service = Get-CimInstance Win32_Service -Filter "Name='MkRgbHardware'"
    # No cooling policies are enabled. Abruptly terminate only this newly installed service.
    Stop-Process -Id $service.ProcessId -Force
    $deadline = (Get-Date).AddSeconds(40)
    do {
        Start-Sleep -Seconds 2
        $recovered = Get-CimInstance Win32_Service -Filter "Name='MkRgbHardware'"
    } while (($recovered.State -ne 'Running' -or $recovered.ProcessId -eq $service.ProcessId) -and (Get-Date) -lt $deadline)
    if($recovered.State -ne 'Running' -or $recovered.ProcessId -eq $service.ProcessId) { throw 'Service failed to recover after termination' }
    Snapshot
} finally {
    Install @('/x', ('"'+$full+'"'), '/qn', '/norestart', '/L*v', ('"'+$logs+'\uninstall.log"'))
}
if(Get-Service MkRgbHardware -ErrorAction SilentlyContinue) { throw 'Service remained after uninstall' }
if(Test-Path (Join-Path $env:ProgramFiles 'MK RGB/MK RGB.exe')) { throw 'Application remained after uninstall' }
Write-Output 'Install, pipe snapshot, repair, crash recovery, and uninstall passed. No hardware control commands were issued.'
if ($Exe) {
    $bundle = (Resolve-Path -LiteralPath $Exe).Path
    $script:runs = 0
    function RunBundle([string]$Action, [string]$File = $bundle) {
        $script:runs++
        $process = Start-Process -FilePath $File -ArgumentList @($Action, '/quiet', '/norestart', '/log', ('"'+$logs+'\bundle-'+$script:runs+'-'+$Action.TrimStart('/')+'.log"')) -WindowStyle Hidden -Wait -PassThru
        if ($process.ExitCode -notin 0,3010) { throw "EXE installer $Action failed: $($process.ExitCode)" }
        $script:restart = $process.ExitCode -eq 3010
    }
    try {
        RunBundle '/install'
        # PawnIO is chained but non-vital: report the outcome so a driver block on the runner is visible.
        $pawnIo = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO' -ErrorAction SilentlyContinue
        if ($pawnIo) { Write-Output "PawnIO installed by the bundle: $($pawnIo.DisplayVersion)" } else { Write-Warning 'PawnIO was not installed by the bundle; see the first bundle log.' }
        (Get-Service MkRgbHardware).WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
        Snapshot
        RgbReady
        RunBundle '/repair'
        Snapshot
    } finally { RunBundle '/uninstall' }
    if (Get-Service MkRgbHardware -ErrorAction SilentlyContinue) { throw 'Service remained after EXE uninstall' }
    Write-Output 'EXE install, service snapshot, repair, and uninstall passed.'

    # The way most people get a new version: over the last public one, while that is running next to the clock.
    $old = Join-Path ([IO.Path]::GetTempPath()) 'MK-RGB-1.1.3-Setup.exe'
    Invoke-WebRequest 'https://github.com/MKonline08/mk-rgb/releases/download/v1.1.3/MK-RGB-1.1.3-Setup.exe' -OutFile $old
    if ((Get-FileHash $old -Algorithm SHA256).Hash -ne 'B404B77B7A52C4E8ADA9C3E65F442EB252EDAABC88077693B0518E15917BF4E7') { throw 'The public version is not the one that was published' }
    $running = $null
    try {
        RunBundle '/install' $old
        (Get-Service MkRgbHardware).WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
        $running = StartApp
        if (-not (Test-Path -LiteralPath $start)) { New-Item -Path $start | Out-Null }
        Set-ItemProperty -LiteralPath $start -Name 'MK RGB' -Value ('"'+$app+'" --background')
        RunBundle '/install'
        $code = Closed $running 'an update'
        if ($script:restart) { throw 'The update asks for a restart' }
        Write-Output "Update from 1.1.3 while it runs: closed (code $code), no restart needed."
        if ((Get-Item -LiteralPath $app).VersionInfo.FileVersion -like '1.1.3*') { throw 'The old version is still there' }
        $listed = @(Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -eq 'MK RGB' -and -not $_.SystemComponent })
        if ($listed.Count -ne 1) { throw "MK RGB is in the list of apps $($listed.Count) times" }
        if (-not (Get-ItemProperty -LiteralPath $start).'MK RGB') { throw 'The update switched off Start with Windows' }
        (Get-Service MkRgbHardware).WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
        Snapshot
        RgbReady
        # This version saves and ends by itself when setup asks for it. If setup had to end it, the code would be 1.
        Remove-Item -LiteralPath $errors -ErrorAction SilentlyContinue
        $running = StartApp
        RunBundle '/repair'
        if (($code = Closed $running 'a repair') -ne 0) { throw "MK RGB did not close by itself (code $code)" }
        if ($script:restart) { throw 'The repair asks for a restart' }
        $running = StartApp
    }
    catch { Write-Output "Failed: $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))"; throw }
    finally { RunBundle '/uninstall' }
    if (($code = Closed $running 'an uninstall') -ne 0) { throw "MK RGB did not close by itself (code $code)" }
    if (Test-Path -LiteralPath $errors) { throw "MK RGB had a problem: $(Get-Content -LiteralPath $errors -Raw)" }
    if ((Get-ItemProperty -LiteralPath $start).'MK RGB') { throw 'Start with Windows is still set after an uninstall' }
    if (Test-Path -LiteralPath $app) { throw 'The app is still there after an uninstall' }
    Write-Output 'Update over a running version, repair and uninstall while it runs passed.'
}
