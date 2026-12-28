[CmdletBinding()]
param(
    # Checkout of the release that is live in the Microsoft Store (the WinUI app).
    [Parameter(Mandatory)] [string]$BaselineRoot,
    # Checkout of the update.
    [Parameter(Mandatory)] [string]$CandidateRoot,
    # Folder for screenshots. Holds made-up data only.
    [Parameter(Mandatory)] [string]$OutputDirectory
)

# Installs the Store release on a throwaway Windows machine, gives it settings and recent files,
# updates it in place to the new package and checks that they carried over. Both packages are
# signed with a temporary test certificate that never leaves the machine; this is not Store signing.
# It replaces any installed Openza Reader, so it runs only on a disposable CI runner.

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This test replaces the installed Openza Reader. It runs only on a disposable GitHub Actions runner.' }
if (Get-AppxPackage -Name 'Openza.OpenzaReader') { throw 'Openza Reader is already installed on this machine. Refusing to replace it.' }

$publisher = 'CN=DAC3BFD1-0B27-4912-85AF-DB96E18108D1'
$BaselineRoot = (Resolve-Path $BaselineRoot).Path
$CandidateRoot = (Resolve-Path $CandidateRoot).Path
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$OutputDirectory = (Resolve-Path $OutputDirectory).Path
$work = Join-Path $env:RUNNER_TEMP 'openza-reader-upgrade'
New-Item -ItemType Directory -Force -Path $work | Out-Null
$failures = [System.Collections.Generic.List[string]]::new()
function Fail([string]$text) { $failures.Add($text); Write-Host "::error::$text" }

function Find-SdkTool([string]$name) {
    $bin = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/bin'
    $tool = Get-ChildItem -LiteralPath $bin -Directory |
        Where-Object { Test-Path (Join-Path $_.FullName "x64/$name") } |
        Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    if (-not $tool) { throw "$name was not found in the Windows SDK." }
    Join-Path $tool.FullName "x64/$name"
}

function Get-Manifest([string]$package, [string]$label) {
    $folder = Join-Path $work "inspect-$label"
    & $makeappx unpack /p $package /d $folder /o | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not unpack the $label package." }
    [xml](Get-Content (Join-Path $folder 'AppxManifest.xml') -Raw)
}

# Runs Windows PowerShell as part of the installed package, so it reads and writes the app's own settings.
function Invoke-InPackage([string]$script) {
    $done = Join-Path $work ([Guid]::NewGuid().ToString('N') + '.json')
    $full = "`$ErrorActionPreference = 'Stop'`ntry {`n$script`n} catch { `$result = @{ error = `"`$_`" } }`n" +
        "`$result | ConvertTo-Json -Compress | Set-Content -LiteralPath '$done.tmp' -Encoding utf8`nMove-Item '$done.tmp' '$done'"
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($full))
    Invoke-CommandInDesktopPackage -PackageFamilyName $family -AppId 'App' -Command 'powershell.exe' -Args "-NoProfile -NonInteractive -EncodedCommand $encoded"
    $deadline = (Get-Date).AddSeconds(60)
    while (-not (Test-Path $done)) {
        if ((Get-Date) -gt $deadline) { throw 'The step inside the package did not finish.' }
        Start-Sleep -Seconds 1
    }
    $result = Get-Content $done -Raw | ConvertFrom-Json
    if ($result.PSObject.Properties['error']) { throw "Inside the package: $($result.error)" }
    $result
}

$settingsType = '$null = [Windows.Storage.ApplicationData, Windows.Storage, ContentType = WindowsRuntime]; $values = [Windows.Storage.ApplicationData]::Current.LocalSettings.Values'
function Get-Settings {
    Invoke-InPackage "$settingsType`n`$result = @{}; foreach (`$key in `$values.Keys) { `$result[`$key] = `$values[`$key] }"
}

function Save-Screenshot([string]$name) {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bitmap = [System.Drawing.Bitmap]::new($bounds.Width, $bounds.Height)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
    $bitmap.Save((Join-Path $OutputDirectory "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose(); $bitmap.Dispose()
}

function Start-Reader([string]$label) {
    Start-Process "shell:AppsFolder\$family!App"
    $deadline = (Get-Date).AddSeconds(60)
    $process = $null
    while (-not $process -and (Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 1
        $process = Get-Process -Name 'Openza.Reader' -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
    }
    if (-not $process) { Save-Screenshot "$label-no-window"; Fail "$label did not open a window."; return }
    Start-Sleep -Seconds 15
    Save-Screenshot $label
    if ($process.HasExited) { Fail "$label closed on its own (exit code $($process.ExitCode))."; return }
    [void]$process.CloseMainWindow()
    if (-not $process.WaitForExit(20000)) { Fail "$label did not close; stopping it."; $process.Kill() }
    Start-Sleep -Seconds 2
}

$makeappx = Find-SdkTool 'makeappx.exe'
$signtool = Find-SdkTool 'signtool.exe'

Write-Host '::group::Build the Store release'
$baselineOut = Join-Path $work 'baseline-package'
& dotnet build (Join-Path $BaselineRoot 'src/Openza.Reader/Openza.Reader.csproj') -c Release -p:GenerateAppxPackageOnBuild=true `
    -p:AppxPackageSigningEnabled=false -p:UapAppxPackageBuildMode=SideloadOnly "-p:AppxPackageDir=$baselineOut\"
if ($LASTEXITCODE -ne 0) { throw 'The Store release did not build.' }
$baselinePackage = (Get-ChildItem -LiteralPath $baselineOut -Recurse -Filter 'Openza.Reader*.msix' | Select-Object -First 1).FullName
if (-not $baselinePackage) { throw 'The Store release build made no package.' }
Write-Host '::endgroup::'

Write-Host '::group::Build the update'
$lines = & (Join-Path $CandidateRoot 'scripts/windows/package-msix.ps1') -MakeAppxPath $makeappx 2>&1 | ForEach-Object { "$_" }
$lines | Out-Host
$candidatePackage = ($lines | Where-Object { $_ -match '^MSIX: ' } | Select-Object -Last 1) -replace '^MSIX: ', ''
if (-not $candidatePackage) { throw 'The update build printed no package path.' }
Write-Host '::endgroup::'

$old = (Get-Manifest $baselinePackage 'baseline').Package
$new = (Get-Manifest $candidatePackage 'candidate').Package
Write-Host "Store release $($old.Identity.Version), update $($new.Identity.Version)"
if ($new.Identity.Name -cne $old.Identity.Name -or $new.Identity.Publisher -cne $old.Identity.Publisher -or
    $new.Identity.ProcessorArchitecture -cne $old.Identity.ProcessorArchitecture) { Fail 'The package identity does not match the Store release.' }
if ([version]$new.Identity.Version -le [version]$old.Identity.Version) { Fail 'The version is not higher than the Store release.' }
if ($new.Applications.Application.Id -cne $old.Applications.Application.Id) { Fail 'The application id changed.' }

$cert = New-SelfSignedCertificate -Type Custom -Subject $publisher -KeyUsage DigitalSignature -FriendlyName 'Openza CI throwaway test signing' `
    -CertStoreLocation 'Cert:\CurrentUser\My' -NotAfter (Get-Date).AddDays(1) -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
$cer = Join-Path $work 'test-signing.cer'
Export-Certificate -Cert $cert -FilePath $cer | Out-Null
Import-Certificate -FilePath $cer -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null
function Sign-Copy([string]$package, [string]$name) {
    $copy = Join-Path $work "$name-signed.msix"
    Copy-Item $package $copy -Force
    & $signtool sign /fd SHA256 /sha1 $cert.Thumbprint /s My $copy | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Signing the $name test copy failed." }
    $copy
}
# Needed to run a command inside a package.
reg add 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock' /v AllowDevelopmentWithoutDevLicense /t REG_DWORD /d 1 /f | Out-Null

Add-AppxPackage -Path (Sign-Copy $baselinePackage 'baseline')
$family = (Get-AppxPackage -Name 'Openza.OpenzaReader').PackageFamilyName

$documents = Join-Path $work 'documents'
New-Item -ItemType Directory -Force -Path $documents | Out-Null
$files = foreach ($name in 'garden-notes.md', 'reading-list.md') {
    $path = Join-Path $documents $name
    Set-Content -LiteralPath $path -Value "# $name`n`nMade-up text for the update check."
    $path
}
$recent = ConvertTo-Json @($files) -Compress
Invoke-InPackage @"
$settingsType
`$values['ReaderTheme'] = 'Dark'
`$values['DefaultViewMode'] = 'SideBySide'
`$values['RemoteImages'] = 'Block'
`$values['ShowDocumentStats'] = `$false
`$values['RecentFiles'] = '$($recent.Replace("'", "''"))'
`$result = @{ ok = `$true }
"@ | Out-Null

Start-Reader 'store-release'
$before = Get-Settings

Add-AppxPackage -Path (Sign-Copy $candidatePackage 'candidate') -ForceApplicationShutdown
$installed = Get-AppxPackage -Name 'Openza.OpenzaReader'
if ($installed.Version -ne $new.Identity.Version) { Fail "Installed version is $($installed.Version) after the update." }
if ($installed.PackageFamilyName -cne $family) { Fail 'The package family changed.' }

# The screenshot should show the dark theme and both recent files.
Start-Reader 'after-update'
$after = Get-Settings
foreach ($property in $before.PSObject.Properties) {
    $now = $after.PSObject.Properties[$property.Name]
    if (-not $now) { Fail "Setting $($property.Name) disappeared after the update." }
    elseif ("$($now.Value)" -cne "$($property.Value)") { Fail "Setting $($property.Name) changed: $($property.Value) -> $($now.Value)" }
}
Write-Host "Settings after the update: $($after | ConvertTo-Json -Compress)"

Get-AppxPackage -Name 'Openza.OpenzaReader' | Remove-AppxPackage
if ($failures.Count -gt 0) { Write-Host "$($failures.Count) problem(s) found."; exit 1 }
Write-Host 'Store update check passed.'
