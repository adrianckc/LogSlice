param([Parameter(Mandatory)][string]$Archive,[Parameter(Mandatory)][string]$ExtractDirectory)
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$archive=(Resolve-Path -LiteralPath $Archive).Path
$checksum=(Get-Content -LiteralPath ($archive+'.sha256') -Raw).Split(' ')[0]
$actual=(Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
if($actual -ne $checksum){throw 'Archive checksum mismatch'}
python (Join-Path $root 'scripts/check_archive.py') $archive
if($LASTEXITCODE -ne 0){throw 'Archive privacy/CRC check failed'}
if(Test-Path -LiteralPath $ExtractDirectory){throw 'Use a new extraction directory'}
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($archive,$ExtractDirectory)
$extract=(Resolve-Path -LiteralPath $ExtractDirectory).Path
$cli=Join-Path $extract 'logslice.exe'
foreach($script in @('scripts/check.py','scripts/check_v2.py')){
    python (Join-Path $root $script) $cli --work $extract
    if($LASTEXITCODE -ne 0){throw 'Extracted CLI acceptance failed'}
}
# GUI --smoke uses a new owned folder, no visible windows.
$smoke=Join-Path $extract 'smoke'
$null=New-Item -ItemType Directory -Path $smoke
$p=Start-Process (Join-Path $extract 'LogSliceDesk.exe') -ArgumentList '--smoke','smoke' -WorkingDirectory $extract -PassThru -Wait -WindowStyle Hidden
if($p.ExitCode -ne 0){throw "Extracted GUI smoke failed (exit $($p.ExitCode))"}
if(Test-Path -LiteralPath (Join-Path $smoke 'metrics.json')){Get-Content -LiteralPath (Join-Path $smoke 'metrics.json')}
"Verified extracted archive SHA256: $actual"
