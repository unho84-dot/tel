@echo off
setlocal
cd /d "%~dp0"
if exist "%~dp0publish\TelegramBatchManager.exe" (
  start "" "%~dp0publish\TelegramBatchManager.exe"
) else (
  echo Published app not found. Run Publish.cmd first.
  pause
)
endlocal
