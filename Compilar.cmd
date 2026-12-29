@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
cd /d "%~dp0" || exit /b 1
set "fx=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
set "wm=%SystemRoot%\System32\WinMetadata"
if not exist "%fx%\csc.exe" (
    echo Instale o .NET Framework 4.8 no Windows de 64 bits.
    goto erro
)
if not exist "%wm%\Windows.Media.winmd" (
    echo Confira os componentes de mídia do Windows e use o terminal de 64 bits.
    goto erro
)

if not exist "bin\" mkdir "bin" || goto erro
set "op=/nologo /platform:x64 /codepage:65001 /optimize+ /warnaserror+ /win32manifest:src\app.manifest /win32icon:src\app.ico /resource:src\magias.txt,magias.txt"
set "ref=/r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll"
for %%N in (Runtime.WindowsRuntime Runtime Runtime.InteropServices.WindowsRuntime Threading.Tasks) do call :biblioteca "%fx%\System.%%N.dll"
for %%N in (Foundation Media Graphics Storage Globalization System Security Networking ApplicationModel Devices) do call :biblioteca "%wm%\Windows.%%N.winmd"

"%fx%\csc.exe" %op% %ref% /target:winexe /out:bin\SpellAudio.exe src\*.cs
if errorlevel 1 goto erro
echo Aplicativo gerado em bin\SpellAudio.exe
if /i "%~1"=="testes" (
    "%fx%\csc.exe" %op% %ref% /target:exe /main:Tests /out:bin\Testes.exe src\*.cs tests\*.cs
    if errorlevel 1 goto erro
    "bin\Testes.exe"
    if errorlevel 1 goto erro
    "%fx%\csc.exe" %op% %ref% /target:exe /main:Simulation /out:bin\Simulacao.exe src\Monitor.cs src\Tracking.cs src\Scene.cs src\Pulse.cs src\Events.cs src\Discovery.cs tests\simulacao\*.cs
    if errorlevel 1 goto erro
    "bin\Simulacao.exe"
    if errorlevel 1 goto erro
)
exit /b 0

:biblioteca
set "ref=%ref% /r:%1"
exit /b 0

:erro
echo A compilação ou os testes falharam. Confira as mensagens acima.
if "%~1"=="" pause
exit /b 1
