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
python (Join-Path $root 'scripts/check_session_verify.py') $cli $extract
if($LASTEXITCODE -ne 0){throw 'Extracted session protocol acceptance failed'}
# GUI --smoke uses a new owned folder, no visible windows.
$smoke=Join-Path $extract 'smoke'
$null=New-Item -ItemType Directory -Path $smoke
$p=Start-Process (Join-Path $extract 'LogSliceDesk.exe') -ArgumentList '--smoke','smoke' -WorkingDirectory $extract -PassThru -Wait -WindowStyle Hidden
if($p.ExitCode -ne 0){throw "Extracted GUI smoke failed (exit $($p.ExitCode))"}
$themeMetrics=Get-Content -LiteralPath (Join-Path $smoke 'metrics.json') -Raw | ConvertFrom-Json
if(!$themeMetrics.disabled_dark_checkbox_native_bitmap_checked -or !$themeMetrics.light_and_high_contrast_paint_policy_checked){throw 'Dark checkbox native bitmap / paint policy gate not verified'}
$themeMetrics | ConvertTo-Json -Depth 5
# Exercise the actual opt-in GUI and matching extracted CLI via synthetic input.
$sessionSmoke=Join-Path $extract 'session-smoke'
$null=New-Item -ItemType Directory -Path $sessionSmoke
$cancelSource=Join-Path $extract 'session-cancel.log'
python (Join-Path $root 'scripts/make_session_fixture.py') $cancelSource
if($LASTEXITCODE -ne 0){throw 'Synthetic session fixture generation failed'}
$p=Start-Process (Join-Path $extract 'LogSliceDesk.exe') -ArgumentList '--session-smoke','session-smoke','session-cancel.log' -WorkingDirectory $extract -PassThru -Wait -WindowStyle Hidden
if($p.ExitCode -ne 0){
    $failure=Join-Path $sessionSmoke 'session-smoke.error.txt'
    if(Test-Path -LiteralPath $failure){Get-Content -LiteralPath $failure}
    throw "Extracted opt-in GUI smoke failed (exit $($p.ExitCode))"
}
$metrics=Get-Content -LiteralPath (Join-Path $sessionSmoke 'session-smoke.json') -Raw | ConvertFrom-Json
if($metrics.passed -ne 37 -or $metrics.sessionStarts -ne 15 -or $metrics.sessionClosed -ne $metrics.sessionStarts){throw 'Incomplete GUI session lifecycle coverage'}
$metrics | ConvertTo-Json -Depth 5
"Verified extracted archive SHA256: $actual"
