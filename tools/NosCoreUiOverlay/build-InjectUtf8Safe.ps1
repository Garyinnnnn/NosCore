$ErrorActionPreference = "Stop"
$csc = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$helper = "D:\nostudy\tools\NosCoreClientLauncher\NostaleClientCount.cs"
$out = Join-Path $here "InjectUtf8Safe.exe"
& $csc /nologo /target:winexe /platform:x86 /optimize+ /r:System.dll /win32manifest:"$here\admin.manifest" /out:$out "$here\InjectUtf8Safe.cs" $helper
if ($LASTEXITCODE -ne 0) { throw "csc failed" }
Copy-Item -LiteralPath $out -Destination "D:\Local_nos\Nostale\InjectUtf8Safe.exe" -Force
Write-Host "OK built+deployed $out"
