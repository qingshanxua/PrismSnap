#requires -Version 5.1
[CmdletBinding()] param([switch] $Live,[switch] $Office,[switch] $VirtualPdf,[switch] $ShellProof, [switch] $Net9, [string] $ExePath = '', [string] $Artifacts = (Join-Path $env:TEMP ("PrismSnapCheck-" + [Guid]::NewGuid().ToString('N'))))
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $Artifacts) {throw "Use a new, empty test location."}
$Artifacts = (New-Item -ItemType Directory -Path $Artifacts).FullName
Write-Output "Results: $Artifacts"
function Invoke-CheckedTool ([string] $Command, [string[]] $Parameters, [string] $Log = '') {
    if ($Log) {
        $rows = New-Object 'System.Collections.Generic.List[string]'
        & $Command @Parameters | ForEach-Object { $rows.Add([string]$_); Write-Output $_ }
        [IO.File]::WriteAllLines((Join-Path (Get-Location).Path $Log), $rows, [Text.UTF8Encoding]::new($false))
    } else { & $Command @Parameters }
    if ($LASTEXITCODE -ne 0) { throw "Failed: $Command $Parameters" }
}
if(!$ExePath){$ExePath=Join-Path $PSScriptRoot '..\out\Portable\PrismSnap.exe'}
$exe = (Resolve-Path -LiteralPath $ExePath).Path
# The component test loads Magick and performs a PNG round trip in both standalone and framework-dependent builds.
$env:DOTNET_NOLOGO='1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$folder = (New-Item -ItemType Directory -Path (Join-Path $Artifacts 'GUI')).FullName
$interopFolder=(New-Item -ItemType Directory -Path (Join-Path $folder 'interchange')).FullName
foreach($fixture in @('independent.fsc','ranges.fsc')){
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "fixtures/$fixture") -Destination $interopFolder
}
# Independent process with only the transparent capture bar and its foreground timer.
$idleDir=Join-Path $folder 'idle'
$idle=Start-Process -FilePath $exe -ArgumentList @('--idle-test', ('"'+$idleDir+'"')) -WindowStyle Hidden -PassThru
$timer=[Diagnostics.Stopwatch]::StartNew()
$samples=New-Object 'System.Collections.Generic.List[object]'
while(-not $idle.WaitForExit(2000)){
    if($timer.Elapsed.TotalSeconds -gt 150){Stop-Process -InputObject $idle -Force; throw 'Idle sampling timed out.'}
    try{
        $idle.Refresh()
        if(!$idle.HasExited -and $idle.WorkingSet64 -gt 0){
            $samples.Add([ordered]@{ElapsedMs=$timer.ElapsedMilliseconds; WorkingSet=$idle.WorkingSet64; PrivateBytes=$idle.PrivateMemorySize64; CpuMs=[int64]$idle.TotalProcessorTime.TotalMilliseconds; Handles=$idle.HandleCount})
        }
    }catch{if(-not $idle.HasExited){throw}}
}
if($idle.ExitCode -ne 0 -or $samples.Count -lt 5 -or (Test-Path -LiteralPath (Join-Path $idleDir 'errors.txt'))){throw 'Idle sampling failed.'}
[IO.File]::WriteAllText((Join-Path $idleDir 'witness.json'),(ConvertTo-Json -InputObject $samples.ToArray()),[Text.UTF8Encoding]::new($false))
Get-Content -LiteralPath (Join-Path $idleDir 'idle.tsv') -Encoding UTF8
$mode = if($Live){'--self-test-live'}else{'--self-test'}
$result = Start-Process -FilePath $exe -ArgumentList @($mode, ('"' + $folder + '"')) -WindowStyle Hidden -PassThru
if(-not $result.WaitForExit(600000)) {Stop-Process -InputObject $result -Force; throw 'Self test timed out.'}
Get-Content -LiteralPath (Join-Path $folder 'checks.txt') -Encoding UTF8
if ($result.ExitCode -ne 0 -or (Test-Path -LiteralPath (Join-Path $folder 'errors.txt'))) { throw 'GUI test failed. Check errors.txt and checks.txt.' }
if($ShellProof) {
    $localOnly=Join-Path $folder 'shell'
    $proof=Start-Process -FilePath $exe -ArgumentList @('--shell-test', ('"'+$localOnly+'"')) -WindowStyle Hidden -PassThru
    if(-not $proof.WaitForExit(90000)) { Stop-Process -InputObject $proof -Force; throw 'Local shell test timed out.' }
    if($proof.ExitCode -ne 0 -or (Test-Path -LiteralPath (Join-Path $localOnly 'errors.txt'))) { throw 'Local shell test failed.' }
    Get-Content -LiteralPath (Join-Path $localOnly 'shell.tsv') -Encoding UTF8
}
foreach ($suite in @('captest','sheet','ftps','rec-test')) {
    $src = (Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot $suite) -Filter '*.csproj').FullName
    $out = (New-Item -ItemType Directory -Path (Join-Path $Artifacts $suite)).FullName
    $buildArgs = @('build',$src,'-c','Release','--artifacts-path',(Join-Path $Artifacts 'build'),'-o',(Join-Path $out 'bin')); if($Net9){$buildArgs += '-p:PrismNet9=true'}; Invoke-CheckedTool dotnet $buildArgs
    $name = (Join-Path $out ('bin\' + [IO.Path]::GetFileNameWithoutExtension($src) + '.dll'))
    Push-Location -LiteralPath $out
    try {
        if($suite -eq 'rec-test') {
            Invoke-CheckedTool ffmpeg @('-loglevel','error','-f','lavfi','-i','testsrc2=size=384x216:duration=4:rate=24','-f','lavfi','-i','anullsrc=r=48000:cl=stereo:d=4','-c:v','libx264','-c:a','aac','src.mp4')
            Invoke-CheckedTool ffmpeg @('-loglevel','error','-f','lavfi','-i','color=c=yellow@0.3:s=384x216,format=rgba','-frames:v','1','ink.png')
            Invoke-CheckedTool ffmpeg @('-loglevel','error','-i','src.mp4','-an','-c:v','copy','00001.mkv')
            Invoke-CheckedTool ffmpeg @('-loglevel','error','-i','src.mp4','-vn','00001-mic.wav')
        }
        Invoke-CheckedTool dotnet @($name) 'log.txt'
        if($suite -eq 'rec-test') {
            Invoke-CheckedTool dotnet @($name,'--project') 'ui.txt'
            if($Office){Invoke-CheckedTool dotnet @($name,'--office')}
            if($Live) {Invoke-CheckedTool dotnet @($name,'--fixture') 'live.txt'}
        }
        if($suite -eq 'sheet' -and $VirtualPdf) {
            $device=Get-Printer -Name "Microsoft Print to PDF" -ErrorAction Stop
            if ($device.Type -ne 'Local' -or $device.Shared -or $device.DriverName -ne 'Microsoft Print To PDF' -or $device.PortName -ne 'PORTPROMPT:') {throw 'Virtual printer changed. No test submitted.'}
            Invoke-CheckedTool dotnet @($name,'--virtual-pdf')
        }
        if($suite -eq 'captest' -and $Live) {Invoke-CheckedTool dotnet @($name,'live') 'live.txt'}
    } finally {Pop-Location}
}
Write-Output 'All suites passed.'

