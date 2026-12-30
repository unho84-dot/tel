@echo off
setlocal
cd /d "%~dp0"
set "DOTNET_EXE=dotnet"
if exist "%~dp0..\.tools\dotnet10\dotnet.exe" set "DOTNET_EXE=%~dp0..\.tools\dotnet10\dotnet.exe"
set "DOTNET_CLI_HOME=%~dp0.tools\dotnet-home"
set "NUGET_PACKAGES=%~dp0.tools\nuget-packages"
set "APPDATA=%~dp0.tools\appdata"
set "VSTEST_ARTIFACTS_DIRECTORY=%~dp0test-results"
%DOTNET_EXE% restore tests\TelegramBatchManager.Tests\TelegramBatchManager.Tests.csproj --configfile NuGet.Config
if errorlevel 1 exit /b %errorlevel%
%DOTNET_EXE% test tests\TelegramBatchManager.Tests\TelegramBatchManager.Tests.csproj -c Release --no-restore
exit /b %errorlevel%
