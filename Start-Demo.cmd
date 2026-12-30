@echo off
setlocal
cd /d "%~dp0"
if exist "%~dp0publish\TelegramBatchManager.exe" (
  set "TBM2_DATA_ROOT=%~dp0demo-data"
  start "" "%~dp0publish\TelegramBatchManager.exe" --demo
) else (
  echo Published app not found. Run Publish.cmd first.
  pause
)
endlocal
