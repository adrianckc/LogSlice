param([string]$OutputDirectory = (Join-Path $PSScriptRoot '..\target\release'))
$ErrorActionPreference='Stop'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Build requires the Windows .NET Framework 4.x C# compiler.' }
$null=New-Item -Type Directory -Path $OutputDirectory -Force
& $compiler /nologo /optimize+ /platform:x64 /target:winexe /utf8output /codepage:65001 /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.Core.dll ("/out:"+ (Join-Path $OutputDirectory 'LogSliceDesk.exe')) (Join-Path $PSScriptRoot '..\windows\LogSliceDesk.cs')
if ($LASTEXITCODE -ne 0) { throw 'Viewer compilation failed.' }
