@echo off
chcp 65001 >nul
rem 一键重新编译：只需要 Windows 自带的 .NET Framework 4.x
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo 未找到 csc.exe，需要安装 .NET Framework 4.x
  pause
  exit /b 1
)
cd /d "%~dp0"
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /win32icon:icon.ico /out:"长截图工具.exe" /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll src\LongShot.cs src\Stitcher.cs src\Engine.cs
if errorlevel 1 (
  echo 编译失败
  pause
  exit /b 1
)
echo 编译完成：长截图工具.exe
pause