@echo off
setlocal
cd /d "%~dp0"
set "DOTNET_EXE=dotnet"
if exist "%~dp0..\.tools\dotnet10\dotnet.exe" set "DOTNET_EXE=%~dp0..\.tools\dotnet10\dotnet.exe"
set "DOTNET_CLI_HOME=%~dp0.tools\dotnet-home"
set "NUGET_PACKAGES=%~dp0.tools\nuget-packages"
set "APPDATA=%~dp0.tools\appdata"
%DOTNET_EXE% restore TelegramBatchManagerV2.sln --configfile NuGet.Config
if errorlevel 1 exit /b %errorlevel%
%DOTNET_EXE% build TelegramBatchManagerV2.sln -c Debug --no-restore
exit /b %errorlevel%
