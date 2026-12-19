@echo off
setlocal
cd /d "%~dp0"
echo ============================================
echo  OasisManager startup checker
echo ============================================
echo.
if not exist "%~dp0OasisManager.App.exe" (
  echo ERROR: OasisManager.App.exe is missing from this folder.
  echo Extract the ENTIRE ZIP before running this file.
  goto :failed
)
echo Starting OasisManager...
echo If nothing opens, keep this window open and note the exit code below.
echo.
start "" /wait "%~dp0OasisManager.App.exe"
set "EXITCODE=%ERRORLEVEL%"
echo.
echo OasisManager exited with code %EXITCODE%.
if "%EXITCODE%"=="0" goto :closed
:failed
echo.
echo Common fixes:
echo 1. Extract the whole ZIP, then run inside the extracted folder.
echo 2. Use the Full Portable package, which does not require .NET installation.
echo 3. If Windows shows Microsoft Defender SmartScreen, open Properties and choose Unblock only if you trust this download.
echo 4. Copy the folder to a short local path such as C:\OasisManager.
echo 5. Check that Windows is not blocking the EXE and that your antivirus has not quarantined it.
echo.
pause
exit /b %EXITCODE%
:closed
pause
exit /b 0
