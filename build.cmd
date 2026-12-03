@echo off
rem Builds VR Tochki into dist\VRTochki. Close the running program first.
cd /d "%~dp0"
dotnet publish src\VRTochki\VRTochki.csproj -c Release -o dist\VRTochki --nologo -v q
if errorlevel 1 (
  echo Build failed. If VR Tochki is running, close it and try again.
  pause
  exit /b 1
)
echo Done: dist\VRTochki\VRTochki.exe
