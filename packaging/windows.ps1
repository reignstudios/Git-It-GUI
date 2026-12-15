[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('win-x64', 'win-arm64')]
    [string] $Rid,

    [Parameter(Mandatory)]
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?\z')]
    [string] $Version
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path $root "GitItGUI.UI\bin\Release\net10.0\$Rid\publish"
$artifacts = Join-Path $root 'artifacts'
$name = "Git-It-GUI-$Version-$Rid"

foreach ($file in 'GitItGUI.UI.exe', 'GitItGUI.UI.dll', 'GitItGUI.UI.deps.json', 'coreclr.dll') {
    if (!(Test-Path -LiteralPath (Join-Path $publish $file) -PathType Leaf)) {
        throw "Missing $file in $publish. Publish a self-contained, non-single-file build first."
    }
}

dotnet restore (Join-Path $PSScriptRoot 'InnoSetup.proj')
if ($LASTEXITCODE) { throw 'Could not restore the Inno Setup compiler.' }
$iscc = Join-Path $PSScriptRoot 'obj\packages\tools.innosetup\6.7.3\tools\ISCC.exe'

$arch = if ($Rid -eq 'win-arm64') { 'arm64' } else { 'x64os' }
$numericVersion = ($Version -split '[-+]')[0]
$work = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
New-Item -ItemType Directory -Path $work | Out-Null
try {
    & $iscc /Q "/DPublishDir=$publish" "/DArchitecture=$arch" "/DAppVersion=$Version" `
        "/DNumericVersion=$numericVersion" "/O$work" "/F$name" (Join-Path $PSScriptRoot 'installer.iss')
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed with exit code $LASTEXITCODE." }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($publish, (Join-Path $work "$name.zip"))
    [IO.Directory]::CreateDirectory($artifacts) | Out-Null
    foreach ($file in "$name.exe", "$name.zip") {
        Move-Item -LiteralPath (Join-Path $work $file) -Destination $artifacts -Force
    }
} finally {
    Remove-Item -LiteralPath $work -Recurse -Force
}
