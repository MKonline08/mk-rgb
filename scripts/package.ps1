param(
    [string]$Dotnet = 'dotnet',
    [string]$Wix = 'wix',
    [string]$Version = ([xml](Get-Content -Raw (Join-Path (Split-Path $PSScriptRoot -Parent) 'Directory.Build.props'))).SelectSingleNode('//Version').InnerText,
    [switch]$NoSources
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$stage = Join-Path $repo 'artifacts\stage'
$out = Join-Path $repo 'artifacts\release'
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw 'Version must use major.minor.patch format' }
# Generated stage only: validate its resolved boundary before removing stale publish files.
if (Test-Path -LiteralPath $stage) {
    $resolvedStage = (Resolve-Path -LiteralPath $stage).Path
    $expectedStage = [IO.Path]::GetFullPath((Join-Path $repo 'artifacts\stage'))
    if ($resolvedStage -ne $expectedStage -or -not $resolvedStage.StartsWith([IO.Path]::GetFullPath($repo) + [IO.Path]::DirectorySeparatorChar)) { throw 'Unexpected staging path' }
    Remove-Item -LiteralPath $resolvedStage -Recurse -Force
}
New-Item -ItemType Directory -Force $stage, $out | Out-Null
function Checked { param([string]$Command,[string[]]$Arguments) & $Command @Arguments; if ($LASTEXITCODE -ne 0) { throw "$Command failed ($LASTEXITCODE)" } }
Checked $Wix @('extension','add','--global','WixToolset.Util.wixext/6.0.2')
$service = Join-Path $repo 'artifacts\service'
if (Test-Path -LiteralPath $service) { Remove-Item -LiteralPath $service -Recurse -Force }
$common = '-c','Release','-r','win-x64','--self-contained','true','-p:DebugType=None','-p:PublishReadyToRun=true',"-p:Version=$Version"
Checked $Dotnet (@('publish',"$repo\src\MkRgb.App\MkRgb.App.csproj",'-o',$stage) + $common)
Checked $Dotnet (@('publish',"$repo\src\MkRgb.Service\MkRgb.Service.csproj",'-o',$service) + $common)
# The app and the service share one copy of .NET. Where both bring a file, the newer one is kept.
foreach ($file in Get-ChildItem -LiteralPath $service -File) {
    $there = Join-Path $stage $file.Name
    if (-not (Test-Path -LiteralPath $there)) { Copy-Item -LiteralPath $file.FullName -Destination $there; continue }
    if ([version]($file.VersionInfo.FileVersionRaw) -gt [version]((Get-Item -LiteralPath $there).VersionInfo.FileVersionRaw)) { Copy-Item -LiteralPath $file.FullName -Destination $there -Force }
}
Get-ChildItem -LiteralPath $stage -Filter '*.xml' -File | Remove-Item
# Only debuggers, designers and other systems use these.
foreach ($unused in 'System.Windows.Forms.Design*.dll','Microsoft.DiaSymReader.Native.amd64.dll','mscordaccore*.dll','mscordbi.dll','createdump.exe','libMonoPosixHelper.dll','MonoPosixHelper.dll') { Get-ChildItem -LiteralPath $stage -Filter $unused -File | Remove-Item }
$backend = Join-Path $repo 'vendor\OpenRGB-1.1.zip'
New-Item -ItemType Directory -Force (Split-Path $backend) | Out-Null
if (-not (Test-Path $backend)) { Invoke-WebRequest 'https://codeberg.org/OpenRGB/OpenRGB/releases/download/release_1.1/OpenRGB_1.1_Windows_64_8e16de2.zip' -OutFile $backend }
if ((Get-FileHash $backend -Algorithm SHA256).Hash -ne '63291726C6FC84EB479EF2EE752E97E1187F6CE9C49FD27EEE40DED588A8172A') { throw 'OpenRGB checksum mismatch' }
Expand-Archive -LiteralPath $backend -DestinationPath "$repo\vendor\OpenRGB" -Force
New-Item -ItemType Directory -Force "$stage\OpenRGB" | Out-Null
Get-ChildItem -LiteralPath "$repo\vendor\OpenRGB\OpenRGB Windows 64-bit" | Copy-Item -Destination "$stage\OpenRGB" -Recurse -Force
# PawnIO: the signed driver needed for RAM/motherboard RGB and CPU sensors. The Setup EXE installs it silently;
# a copy also ships in drivers\ so the app can offer a one-click install for portable or repaired setups.
$pawnIoVersion = '2.2.0'
$pawnIo = Join-Path $repo "vendor\PawnIO_setup-$pawnIoVersion.exe"
if (-not (Test-Path $pawnIo)) { Invoke-WebRequest "https://github.com/namazso/PawnIO.Setup/releases/download/$pawnIoVersion/PawnIO_setup.exe" -OutFile $pawnIo }
if ((Get-FileHash $pawnIo -Algorithm SHA256).Hash -ne '1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032') { throw 'PawnIO installer checksum mismatch' }
New-Item -ItemType Directory -Force "$stage\drivers" | Out-Null
Copy-Item -LiteralPath $pawnIo -Destination "$stage\drivers\PawnIO_setup.exe" -Force


Copy-Item -LiteralPath "$repo\LICENSE","$repo\THIRD-PARTY-NOTICES.md" -Destination $stage -Force
Copy-Item -LiteralPath "$repo\licenses" -Destination $stage -Recurse -Force

# Deterministic component identities are based on relative paths; WiX generates stable GUIDs.
# Works in Windows PowerShell 5.1 and PowerShell 7 (same uppercase hex as Convert.ToHexString).
function Id([string]$value) { $sha = [Security.Cryptography.SHA256]::Create(); try { 'C' + ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($value))) -replace '-', '').Substring(0,24) } finally { $sha.Dispose() } }
function Xml([string]$value) { [Security.SecurityElement]::Escape($value) }
$components = [Collections.Generic.List[string]]::new()
function DirectoryXml([string]$folder,[string]$relative) {
    $result = [Text.StringBuilder]::new()
    foreach ($file in Get-ChildItem -LiteralPath $folder -File | Sort-Object Name) {
        $rel = if($relative) { "$relative\$($file.Name)" } else { $file.Name }
        $id = Id $rel
        $components.Add($id)
        [void]$result.Append('<Component Id="'+$id+'" Guid="*"><File Id="F'+$id+'" Source="'+(Xml $file.FullName)+'" KeyPath="yes" />')
        if ($rel -eq 'MkRgb.Service.exe') {
            [void]$result.Append('<ServiceInstall Id="InstallService" Name="MkRgbHardware" DisplayName="MK RGB Hardware" Description="Local hardware monitoring and cooling control" Type="ownProcess" Start="auto" ErrorControl="normal" Account="LocalSystem" Arguments="--owner-sid [UserSID]"><util:ServiceConfig FirstFailureActionType="restart" SecondFailureActionType="restart" ThirdFailureActionType="restart" RestartServiceDelayInSeconds="5" ResetPeriodInDays="1" /></ServiceInstall><ServiceControl Id="ControlService" Name="MkRgbHardware" Start="install" Stop="both" Remove="uninstall" Wait="yes" />')
        }
        if ($rel -eq 'MK RGB.exe') { [void]$result.Append('<Shortcut Id="StartMenuShortcut" Directory="ProgramMenuFolder" Name="MK RGB" Advertise="yes" WorkingDirectory="INSTALLFOLDER" />') }
        [void]$result.Append('</Component>')
    }
    foreach ($directory in Get-ChildItem -LiteralPath $folder -Directory | Sort-Object Name) {
        $rel = if($relative) { "$relative\$($directory.Name)" } else { $directory.Name }
        [void]$result.Append('<Directory Id="D'+(Id $rel)+'" Name="'+(Xml $directory.Name)+'">')
        [void]$result.Append((DirectoryXml $directory.FullName $rel))
        [void]$result.Append('</Directory>')
    }
    $result.ToString()
}
$tree = DirectoryXml $stage ''
$refs = ($components | ForEach-Object { '<ComponentRef Id="'+$_+'" />' }) -join ''
$source = @"
<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs" xmlns:util="http://wixtoolset.org/schemas/v4/wxs/util">
  <Package Name="MK RGB" Manufacturer="MK RGB" Version="$Version" UpgradeCode="8CCF329A-9A64-443D-BCC9-A12A8E9B9D21" Scope="perMachine" Compressed="yes">
    <MajorUpgrade DowngradeErrorMessage="A newer MK RGB version is already installed." Schedule="afterInstallInitialize" AllowSameVersionUpgrades="yes" />
    <!-- Always write our own files. Otherwise Windows skips any the old version has a newer copy of, then removes that copy. -->
    <Property Id="REINSTALLMODE" Value="amus" />
    <!-- MK RGB keeps running next to the clock. It is closed before Windows looks which files are in use, so an update never needs a restart.
         It is asked the way Windows does at a shutdown, and then saves and ends. Versions up to 1.3.0 don't listen to that, so those are ended. -->
    <util:CloseApplication Id="CloseMkRgb" Target="MK RGB.exe" EndSessionMessage="yes" RebootPrompt="no" Timeout="8" />
    <SetProperty Action="SetEndMkRgb" Id="WixSilentExecCmdLine" Value="&quot;[System64Folder]taskkill.exe&quot; /f /im &quot;MK RGB.exe&quot;" Before="EndMkRgb" Sequence="execute" />
    <CustomAction Id="EndMkRgb" BinaryRef="Wix4UtilCA_X64" DllEntry="WixSilentExec" Execute="immediate" Return="ignore" />
    <!-- Uninstalling also takes back "Start with Windows". An update leaves it alone. -->
    <SetProperty Action="SetForgetStart" Id="WixSilentExecCmdLine" Value="&quot;[System64Folder]reg.exe&quot; delete HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v &quot;MK RGB&quot; /f" Before="ForgetStart" Sequence="execute" Condition="REMOVE~=&quot;ALL&quot; AND NOT UPGRADINGPRODUCTCODE" />
    <CustomAction Id="ForgetStart" BinaryRef="Wix4UtilCA_X64" DllEntry="WixSilentExec" Execute="immediate" Return="ignore" />
    <InstallExecuteSequence>
      <Custom Action="override Wix4CloseApplications_X64" Before="EndMkRgb" />
      <Custom Action="EndMkRgb" Before="InstallValidate" />
      <Custom Action="ForgetStart" Before="InstallFinalize" Condition="REMOVE~=&quot;ALL&quot; AND NOT UPGRADINGPRODUCTCODE" />
    </InstallExecuteSequence>
    <MediaTemplate EmbedCab="yes" CompressionLevel="high" />
    <StandardDirectory Id="ProgramFiles64Folder"><Directory Id="INSTALLFOLDER" Name="MK RGB">$tree</Directory></StandardDirectory>
    <StandardDirectory Id="ProgramMenuFolder" />
    <Feature Id="Complete" Title="MK RGB" Level="1">$refs</Feature>
  </Package>
</Wix>
"@
$wxs = Join-Path $repo 'artifacts\MkRgb.wxs'
[IO.File]::WriteAllText($wxs,$source)
Checked $Wix @('build','-ext','WixToolset.Util.wixext','-arch','x64',$wxs,'-out',"$out\MK-RGB-$Version-win-x64.msi",'-pdbtype','none')
& (Join-Path $PSScriptRoot 'bundle.ps1') -Msi "$out\MK-RGB-$Version-win-x64.msi" -PawnIO $pawnIo -PawnIOVersion "$pawnIoVersion.0" -Wix $Wix -Version $Version
# The licenses of the bundled programs ask for their source code next to the installer. Skip this only for a build you keep to yourself.
if (-not $NoSources) {
    foreach ($source in (Get-Content (Join-Path $PSScriptRoot 'sources.json') -Raw | ConvertFrom-Json)) {
        $archive = Join-Path $repo ('vendor\' + $source.File)
        if (-not (Test-Path -LiteralPath $archive)) { Invoke-WebRequest $source.Url -OutFile $archive }
        if ((Get-FileHash $archive -Algorithm SHA256).Hash.ToLower() -ne $source.Sha256) { throw "Source checksum mismatch: $($source.File)" }
        Copy-Item -LiteralPath $archive -Destination $out -Force
    }
}
Get-ChildItem $out -File | Where-Object Name -ne 'SHA256SUMS.txt' | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower())  $($_.Name)" } | ForEach-Object -Begin { $sums = @() } -Process { $sums += $_ } -End { [IO.File]::WriteAllLines("$out\SHA256SUMS.txt", [string[]]$sums, [Text.UTF8Encoding]::new($false)) }
Write-Output "Release artifacts: $out"
