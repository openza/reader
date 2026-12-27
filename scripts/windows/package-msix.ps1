# Builds the Store package (MSIX) of the Avalonia Reader. Run on Windows with the Windows SDK.
[CmdletBinding()]
param(
    [string]$CertificatePath,
    [Security.SecureString]$CertificatePassword = [Security.SecureString]::new(),
    [string]$MakeAppxPath = 'makeappx.exe',
    [string]$SignToolPath = 'signtool.exe'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if ($env:OS -ne 'Windows_NT') { throw 'MSIX packaging requires Windows.' }
$makeappxCommand = Get-Command $MakeAppxPath -ErrorAction SilentlyContinue
$makeappx = if ($makeappxCommand) { $makeappxCommand.Source } else { $null }
if (-not $makeappx -and $MakeAppxPath -ceq 'makeappx.exe') {
    $windowsSdkBin = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/bin'
    $makeappxSdk = Get-ChildItem -LiteralPath $windowsSdkBin -Directory -ErrorAction SilentlyContinue |
        Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'x64/MakeAppx.exe') } |
        Sort-Object { [version]$_.Name } -Descending |
        Select-Object -First 1
    if ($makeappxSdk) {
        $makeappx = Join-Path $makeappxSdk.FullName 'x64/MakeAppx.exe'
    }
}
if (-not $makeappx) {
    throw 'MakeAppx was not found. Set -MakeAppxPath or install the Windows 10 SDK.'
}
Write-Output "Using MakeAppx: $makeappx"
$makepri = Join-Path (Split-Path $makeappx -Parent) 'makepri.exe'
if (-not (Test-Path -LiteralPath $makepri)) { throw 'MakePri was not found next to MakeAppx. Install the Windows 10 SDK.' }
$signtool = $null
if ($CertificatePath) {
    $CertificatePath = (Resolve-Path -LiteralPath $CertificatePath).Path
    $signtool = (Get-Command $SignToolPath -ErrorAction Stop).Source
}

$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$output = Join-Path $repo 'artifacts/msix'
$build = Join-Path $output ([Guid]::NewGuid().ToString('N'))
$layout = Join-Path $build 'layout'
New-Item -ItemType Directory -Path $layout -Force | Out-Null

Push-Location $repo
try {
    & dotnet publish src/Openza.Reader.Avalonia/Openza.Reader.Avalonia.csproj -c Release -r win-x64 `
        --self-contained true -p:OpenzaReaderWindows=true -p:Platform=AnyCPU -o $layout
    if ($LASTEXITCODE -ne 0) { throw "Publish failed ($LASTEXITCODE)." }
    Get-ChildItem -LiteralPath $layout -Recurse -Filter '*.pdb' | Where-Object { $_.Name -notlike 'Openza.*' } | Remove-Item

    Copy-Item (Join-Path $repo 'packaging/windows/Package.appxmanifest') (Join-Path $layout 'AppxManifest.xml')
    $assets = Join-Path $layout 'Assets'
    New-Item -ItemType Directory -Path $assets -Force | Out-Null
    Copy-Item (Join-Path $repo 'src/Openza.Reader/Assets/*.png') $assets
    # Without a resource index Windows only finds the plain logo file and draws it on a square in
    # the accent colour on the taskbar. The index makes it find the unplated (no square) images.
    # The light taskbar asks for its own "lightunplated" names; the same transparent art suits both.
    $assets = Join-Path $layout 'Assets'
    foreach ($image in @(Get-ChildItem -LiteralPath $assets -Filter '*_altform-unplated.png')) {
        Copy-Item $image.FullName (Join-Path $assets ($image.Name -replace '_altform-unplated', '_altform-lightunplated'))
    }
    $resourceIndex = Join-Path $layout 'resources.pri'
    if (Test-Path -LiteralPath $resourceIndex) { throw 'The publish output already has a resources.pri; merge it instead of replacing it.' }
    # Index only the manifest's images, not the libraries published beside them.
    $priRoot = Join-Path $build 'pri'
    New-Item -ItemType Directory -Path $priRoot | Out-Null
    Copy-Item $assets (Join-Path $priRoot 'Assets') -Recurse
    Copy-Item (Join-Path $layout 'AppxManifest.xml') $priRoot
    $priConfig = Join-Path $build 'priconfig.xml'
    & $makepri createconfig /cf $priConfig /dq en-US /o
    if ($LASTEXITCODE -ne 0) { throw "MakePri configuration failed ($LASTEXITCODE)." }
    [xml]$config = Get-Content $priConfig -Raw
    # One index file: the default configuration splits scales and languages into extra ones.
    $split = $config.resources.SelectSingleNode('packaging')
    if ($split) { [void]$config.resources.RemoveChild($split) }
    $config.Save($priConfig)
    & $makepri new /pr $priRoot /cf $priConfig /mn (Join-Path $priRoot 'AppxManifest.xml') /of $resourceIndex /o
    if ($LASTEXITCODE -ne 0) { throw "MakePri indexing failed ($LASTEXITCODE)." }
    $priDump = Join-Path $build 'resources.pri.xml'
    & $makepri dump /if $resourceIndex /of $priDump /o
    if ($LASTEXITCODE -ne 0) { throw "MakePri dump failed ($LASTEXITCODE)." }
    $indexed = Get-Content $priDump -Raw
    foreach ($form in @('UNPLATED', 'LIGHTUNPLATED')) {
        if ($indexed -notmatch "ALTFORM-$form\b") { throw "resources.pri is missing the $form taskbar icons." }
    }

    foreach ($file in @('Openza.Reader.exe', 'coreclr.dll', 'Assets/reader.css', 'Assets/prism.js')) {
        if (-not (Test-Path (Join-Path $layout $file))) { throw "The publish output is missing $file." }
    }

    [xml]$manifest = Get-Content (Join-Path $layout 'AppxManifest.xml') -Raw
    $version = $manifest.Package.Identity.Version
    $package = Join-Path $build "Openza.Reader_${version}_x64.msix"
    & $makeappx pack /d $layout /p $package /o
    if ($LASTEXITCODE -ne 0) { throw "MSIX packing failed ($LASTEXITCODE)." }

    if ($CertificatePath) {
        $passwordPointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($CertificatePassword)
        try {
            $password = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($passwordPointer)
            & $signtool sign /fd SHA256 /f $CertificatePath /p $password $package
            if ($LASTEXITCODE -ne 0) { throw "MSIX signing failed ($LASTEXITCODE)." }
        }
        finally {
            $password = $null
            [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($passwordPointer)
        }
        & $signtool verify /pa $package
        if ($LASTEXITCODE -ne 0) { throw "MSIX signature verification failed ($LASTEXITCODE)." }
    }
    Write-Output "MSIX: $package"
}
finally {
    Pop-Location
}
