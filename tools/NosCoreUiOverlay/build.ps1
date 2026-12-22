$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$vcvars = "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars32.bat"
$out = Join-Path $here "noscore_ui.dll"
$cmd = "`"$vcvars`" && cl /nologo /LD /O2 /W3 /utf-8 /D_CRT_SECURE_NO_WARNINGS `"$here\noscore_ui.c`" /Fe:`"$out`" /link /DLL ws2_32.lib user32.lib gdi32.lib"
cmd /c $cmd
if ($LASTEXITCODE -ne 0) { throw "cl failed" }
$game = "D:\Local_nos\Nostale\noscore_ui.dll"
Copy-Item -LiteralPath $out -Destination $game -Force
Write-Host "OK $game"
