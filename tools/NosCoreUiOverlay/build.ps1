$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$vcvars = "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars32.bat"
$out = Join-Path $here "noscore_ui.dll"
$sources = @(
    "noscore_ui.c",
    "ns_log.c",
    "ns_config.c",
    "ns_model.c",
    "ns_codec.c",
    "ns_session.c",
    "ns_nsui.c",
    "ns_hook.c",
    "ns_gamewnd.c",
    "ns_draw.c",
    "ns_input.c",
    "ns_overlay.c",
    "ns_hud.c",
    "ns_items.c",
    "ns_gearinfo.c",
    "ns_bagpick.c",
    "ns_text.c",
    "ns_nativewin.c"
) | ForEach-Object { "`"$here\$_`"" }
$src = $sources -join " "
$cmd = "`"$vcvars`" && cl /nologo /LD /O2 /W3 /utf-8 /D_CRT_SECURE_NO_WARNINGS /I `"$here`" $src /Fe:`"$out`" /link /DLL ws2_32.lib user32.lib gdi32.lib msimg32.lib"
cmd /c $cmd
if ($LASTEXITCODE -ne 0) { throw "cl failed" }
$game = "D:\Local_nos\Nostale\noscore_ui.dll"
Copy-Item -LiteralPath $out -Destination $game -Force
Write-Host "OK $game"
