param([string]$OutputDirectory = (Join-Path $PSScriptRoot '..\target\release'))
$ErrorActionPreference='Stop'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Build requires Windows .NET Framework 4.x C# compiler.' }
$null=New-Item -Type Directory -Path $OutputDirectory -Force
$manifest=Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\Cargo.toml') -Raw
$m=[regex]::Match($manifest,'(?m)^version\s*=\s*"([0-9A-Za-z.-]+)"\s*$')
if(-not $m.Success){throw 'Package version missing'}
$version=$m.Groups[1].Value
$info=Join-Path $OutputDirectory 'LogSliceVersion.generated.cs'
[IO.File]::WriteAllText($info,('[assembly:System.Reflection.AssemblyInformationalVersion("'+$version+'")]'),[Text.UTF8Encoding]::new($false))
& $compiler /nologo /optimize+ /platform:x64 /target:winexe ("/win32manifest:"+ (Join-Path $PSScriptRoot '..\windows\LogSliceDesk.manifest')) /utf8output /codepage:65001 /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.Core.dll ("/out:"+ (Join-Path $OutputDirectory 'LogSliceDesk.exe')) (Join-Path $PSScriptRoot '..\windows\LogSliceDesk.cs') $info
if ($LASTEXITCODE -ne 0) { throw 'Viewer compilation failed.' }
