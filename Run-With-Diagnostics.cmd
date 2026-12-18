@echo off
setlocal
set "APP=%~dp0BatchVideoStudio.exe"
set "LOG=%LOCALAPPDATA%\BatchVideoStudio\logs\startup.log"
if not exist "%APP%" (
  echo BatchVideoStudio.exe was not found next to this launcher.
  pause
  exit /b 2
)
"%APP%"
set "EXITCODE=%ERRORLEVEL%"
if not "%EXITCODE%"=="0" (
  echo.
  echo The application exited with code %EXITCODE%.
  if exist "%LOG%" (
    echo Opening diagnostic log: %LOG%
    start "" notepad.exe "%LOG%"
  ) else (
    echo No diagnostic log was created.
  )
  pause
)
exit /b %EXITCODE%
