@echo off
setlocal
cd /d "%~dp0"
set "DOTNET_EXE=dotnet"
if exist "%~dp0..\.tools\dotnet10\dotnet.exe" set "DOTNET_EXE=%~dp0..\.tools\dotnet10\dotnet.exe"
set "DOTNET_CLI_HOME=%~dp0.tools\dotnet-home"
set "NUGET_PACKAGES=%~dp0.tools\nuget-packages"
set "APPDATA=%~dp0.tools\appdata"
%DOTNET_EXE% restore src\TelegramBatchManager.App\TelegramBatchManager.App.csproj -r win-x64 --configfile NuGet.Config
if errorlevel 1 exit /b %errorlevel%
%DOTNET_EXE% publish src\TelegramBatchManager.App\TelegramBatchManager.App.csproj -c Release -r win-x64 --self-contained true -o publish --no-restore
exit /b %errorlevel%
