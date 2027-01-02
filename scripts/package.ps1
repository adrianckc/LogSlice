param([string]$OutputDirectory = (Join-Path $PSScriptRoot '..\dist'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$m=[regex]::Match((Get-Content -LiteralPath (Join-Path $root 'Cargo.toml') -Raw),'(?m)^version\s*=\s*"([0-9A-Za-z.-]+)"\s*$')
if(-not $m.Success){throw 'Version missing'}
$version=$m.Groups[1].Value
$cli=Join-Path $root 'target\release\logslice.exe'
$gui=Join-Path $root 'target\release\LogSliceDesk.exe'
$reported=(& $cli --version) -join ''
if($LASTEXITCODE -ne 0 -or $reported -ne "logslice $version"){throw 'CLI binary and package manifest versions differ'}
if((Get-Item -LiteralPath $gui).VersionInfo.ProductVersion -ne $version){throw 'Desktop binary and package manifest versions differ'}
$null=New-Item -ItemType Directory -Path $OutputDirectory -Force
$zip=Join-Path (Resolve-Path $OutputDirectory) "LogSlice-$version-windows-x64.zip"
if ((Test-Path -LiteralPath $zip) -or (Test-Path -LiteralPath ($zip+'.sha256'))) { throw 'Destination exists. Choose a new output directory.' }
$files=[ordered]@{'target/release/logslice.exe'='logslice.exe';'target/release/LogSliceDesk.exe'='LogSliceDesk.exe'}
foreach($f in @('README.md','README.zh-HK.md','SECURITY.md','LICENSE-APACHE','LICENSE-MIT','THIRD-PARTY-NOTICES.txt','examples/demo.log','docs/RESEARCH.md','docs/ROADMAP.md','docs/RELEASE.md','docs/SESSION-EXPERIMENT.md','docs/GUI-SESSION-EXPERIMENT.md','docs/GUI-SESSION-ITERATION2.md','docs/VALIDATION.md','docs/VALIDATION-v0.1.md','docs/benchmark-windows.json','docs/receipt-v2.schema.json','docs/dependency-sbom.cdx.json','docs/benchmark-rc-1gib.json','docs/benchmark-rc-10gib.json','docs/benchmark-rc-20gib-dense.json','docs/cli-validation.json','docs/validation-v2.json','docs/gui-validation.json','docs/gui-layout-validation.json','docs/rc-published-validation.json','docs/demo.png','docs/demo-dark-zh-HK.png','scripts/verify_receipt.py')){$files[$f]=$f}
$z=[IO.Compression.ZipFile]::Open($zip,[IO.Compression.ZipArchiveMode]::Create)
try{foreach($item in $files.GetEnumerator()){
    $null=[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z,(Join-Path $root $item.Key),$item.Value,[IO.Compression.CompressionLevel]::Optimal)
}}finally{$z.Dispose()}
$hash=(Get-FileHash -Algorithm SHA256 -LiteralPath $zip).Hash.ToLowerInvariant()
[IO.File]::WriteAllText($zip+'.sha256',($hash+'  '+[IO.Path]::GetFileName($zip)+[char]10),[Text.Encoding]::ASCII)
Write-Host "$hash  $zip"
