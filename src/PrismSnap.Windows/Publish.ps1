#requires -Version 5.1
[CmdletBinding()] param(
    [string] $OutputFolder = '',
    [switch] $Standalone,
    [switch] $Portable,
    [switch] $Net9
)
$ErrorActionPreference = 'Stop'
if ($Portable) { $Standalone = $true }
if (!$OutputFolder) {
    $name = if ($Portable) {'Portable'} elseif ($Standalone) {'App'} else {'FrameworkApp'}
    $OutputFolder = Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) (Join-Path 'out' $name)
}
$OutputFolder = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputFolder)
$project = Join-Path $PSScriptRoot 'PrismSnap.csproj'
$settings = @('-r','win-x64','-p:PublishSingleFile=true','-p:EnableSingleFileAnalyzer=false')
$marker = Join-Path $OutputFolder 'PrismSnap.portable'
if (!$Portable -and (Test-Path -LiteralPath $marker)) { throw "The target is a portable folder. Specify -Portable or select a different output folder." }
if ($Net9) {
    $settings += @('-p:PrismNet9=true')
} else {
    if ([int]((dotnet --version) -split '\.')[0] -lt 10) { throw "Install .NET 10 SDK or pass -Net9 to validate with .NET 9 SDK." }
}
if ($Standalone) {
    $settings += @('-p:SelfContained=true','-p:EnableRuntimePackDownload=true','-p:IncludeNativeLibrariesForSelfExtract=true')
} else {
    $settings += @('-p:SelfContained=false','-p:EnableRuntimePackDownload=false')
}
dotnet restore $project @settings --configfile (Join-Path $PSScriptRoot 'NuGet.Config')
if ($LASTEXITCODE -ne 0) { throw 'dotnet restore failed' }
dotnet publish $project --no-restore -c Release @settings -p:DebugType=None -o $OutputFolder
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
$required = @('PrismSnap.exe','NOTICE.txt','Magick.NET.NOTICE.txt')
if ($Standalone) {
    $assets = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'obj/project.assets.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $cache = ($assets.packageFolders.PSObject.Properties.Name | Select-Object -First 1)
    $packages = ($assets.project.frameworks.PSObject.Properties.Value | Select-Object -First 1).downloadDependencies
    foreach ($entry in @(
        @('Microsoft.NETCore.App.Runtime.win-x64','LICENSE.TXT','DotNet.LICENSE.txt'),
        @('Microsoft.NETCore.App.Runtime.win-x64','THIRD-PARTY-NOTICES.TXT','DotNet.ThirdPartyNotices.txt'),
        @('Microsoft.WindowsDesktop.App.Runtime.win-x64','LICENSE','WindowsDesktop.LICENSE.txt')
    )) {
        $pkg = $packages | Where-Object { $_.name -eq $entry[0] } | Select-Object -First 1
        if ($pkg -and $pkg.version -match '[0-9]+\.[0-9]+\.[0-9]+') {
            $from = Join-Path $cache ($entry[0] + '\' + $Matches[0] + '\' + $entry[1])
            if (Test-Path -LiteralPath $from) {
                Copy-Item -LiteralPath $from -Destination (Join-Path $OutputFolder $entry[2]) -Force
                $required += $entry[2]
            }
        }
    }
} else {
    $required += 'Magick.Native-Q8-x64.dll'
}
if ($Portable) {
    if (!(Test-Path -LiteralPath $marker)) { [IO.File]::WriteAllText($marker, "PrismSnap Portable. Keep this file next to PrismSnap.exe for local settings.") }
    $required += 'PrismSnap.portable'
}
foreach ($file in $required) {
    $item = Join-Path $OutputFolder $file
    if (!(Test-Path -LiteralPath $item -PathType Leaf)) { throw "Missing published file: $item" }
    Get-FileHash -Algorithm SHA256 -LiteralPath $item
}
