@echo off
setlocal
set "APP=%~dp0Wpf\dist\BandHop.exe"
if not exist "%APP%" goto build
if /i "%~1"=="/build-only" goto build
goto launch

:build
dotnet publish "%~dp0Wpf\BandHop.Wpf.csproj" -c Release -r win-x64 --self-contained false -o "%~dp0Wpf\dist"
if errorlevel 1 exit /b 1

:launch
if /i "%~1"=="/build-only" exit /b 0
start "" /d "%~dp0Wpf\dist" "%APP%"
