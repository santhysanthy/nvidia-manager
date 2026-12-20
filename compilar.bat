@echo off
REM Compila NVIDIA MANAGER y su instalador con el compilador de .NET Framework 4 (viene con Windows).
setlocal
cd /d "%~dp0"
set "NET=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
set "CSC=%NET%\csc.exe"
if not exist "%CSC%" (echo [ERROR] No encuentro csc.exe de .NET Framework 4. & exit /b 1)
if not exist salida mkdir salida
set "REFS=/r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Security.dll /r:System.Xaml.dll /r:"%NET%\WPF\PresentationCore.dll" /r:"%NET%\WPF\WindowsBase.dll""
set "SRC=Info.cs Datos.cs Motor.cs Ui.cs Principal.cs Escritorio.cs Editor.cs Sonido.cs FondoPropio.cs Pantalla.cs Unishade.cs Liveflow.cs Encima.cs"
if not exist icono.ico (
  "%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 %REFS% /out:salida\icono-tmp.exe %SRC% || exit /b 1
  salida\icono-tmp.exe --crear-icono icono.ico
  salida\icono-tmp.exe --crear-logo logo.png
  del salida\icono-tmp.exe
)
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /win32icon:icono.ico %REFS% /out:salida\NvidiaManager.exe %SRC%
if errorlevel 1 (echo [ERROR] Fallo al compilar. & exit /b 1)
if not exist logo.png salida\NvidiaManager.exe --crear-logo logo.png
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /win32icon:icono.ico /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /resource:salida\NvidiaManager.exe,app.exe /resource:logo.png,logo.png /out:salida\NVIDIA-MANAGER-Setup.exe Setup.cs
if errorlevel 1 (echo [ERROR] Fallo al compilar el instalador. & exit /b 1)
echo Listo: salida\NvidiaManager.exe y salida\NVIDIA-MANAGER-Setup.exe
