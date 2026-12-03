@echo off
rem Builds the self-contained release zip: release\VRTochki-<version>-win-x64.zip
setlocal
cd /d "%~dp0"
set VERSION=0.1.0
set OUT=release\VRTochki
if exist release rmdir /s /q release
dotnet publish src\VRTochki\VRTochki.csproj -c Release -r win-x64 --self-contained true -o "%OUT%" --nologo -v q
if errorlevel 1 (
  echo Build failed.
  exit /b 1
)
del /q "%OUT%\*.pdb" 2>nul
copy /y README.md "%OUT%\" >nul
copy /y README.ru.md "%OUT%\" >nul
copy /y LICENSE "%OUT%\LICENSE.txt" >nul
copy /y THIRD-PARTY-NOTICES.txt "%OUT%\" >nul
copy /y CHANGELOG.md "%OUT%\" >nul
xcopy /y /i /q images "%OUT%\images" >nul
powershell -NoProfile -Command "Compress-Archive -Path '%OUT%' -DestinationPath 'release\VRTochki-%VERSION%-win-x64.zip' -Force"
if errorlevel 1 exit /b 1
echo Done: release\VRTochki-%VERSION%-win-x64.zip
