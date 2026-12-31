param([string]$OutputDirectory = (Join-Path $PSScriptRoot '..\dist'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$null=New-Item -ItemType Directory -Path $OutputDirectory -Force
$zip=Join-Path (Resolve-Path $OutputDirectory) 'LogSlice-0.1.0-windows-x64.zip'
if ((Test-Path -LiteralPath $zip) -or (Test-Path -LiteralPath ($zip+'.sha256'))) { throw 'Destination exists. Choose a new output directory.' }
$files=[ordered]@{'target/release/logslice.exe'='logslice.exe';'target/release/LogSliceDesk.exe'='LogSliceDesk.exe'}
foreach($f in @('README.md','README.zh-HK.md','LICENSE-APACHE','LICENSE-MIT','THIRD-PARTY-NOTICES.txt','examples/demo.log','docs/RESEARCH.md','docs/VALIDATION.md','docs/benchmark-windows.json','docs/cli-validation.json')){$files[$f]=$f}
$z=[IO.Compression.ZipFile]::Open($zip,[IO.Compression.ZipArchiveMode]::Create)
try{foreach ($item in $files.GetEnumerator()){
    $null=[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z,(Join-Path $root $item.Key),$item.Value,[IO.Compression.CompressionLevel]::Optimal)
}}finally{$z.Dispose()}
$hash=(Get-FileHash -Algorithm SHA256 -LiteralPath $zip).Hash.ToLowerInvariant()
[IO.File]::WriteAllText($zip+'.sha256',($hash+'  '+[IO.Path]::GetFileName($zip)+[char]10),[Text.Encoding]::ASCII)
Write-Host "$hash  $zip"
