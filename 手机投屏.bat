@echo off
setlocal
cd /d "%~dp0"

if not exist "%~dp0scrcpy\scrcpy.exe" (
  echo   scrcpy not found. Run this first:
  echo     powershell -ExecutionPolicy Bypass -File "%~dp0setup.ps1"
  echo.
  pause
  exit /b 1
)
if not exist "%~dp0PhoneToggle.exe" call "%~dp0build.bat"

rem detect physical screen width so the window sticks to the top-right corner
set SW=0
for /f "usebackq delims=" %%i in (`powershell -NoProfile -Command "$w=0; foreach($v in Get-CimInstance Win32_VideoController){if($v.CurrentHorizontalResolution -gt $w){$w=$v.CurrentHorizontalResolution}}; if($w -eq 0){Add-Type -AssemblyName System.Windows.Forms; $w=[System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Width*2}; $w"`) do set SW=%%i
if "%SW%"=="" set SW=1920
set /a WX=%SW%-420
if %WX% LSS 0 set WX=0

rem side button / Ctrl+Alt+F9 toggles minimize
start "" "%~dp0PhoneToggle.exe" /button:2

echo.
echo   Phone mirror: top-right, always on top, borderless.
echo   Alt+drag: move    Side button: minimize    Ctrl+Alt+F10: close
echo   Right-click = BACK, middle-click = HOME.
echo.

cd /d "%~dp0scrcpy"
scrcpy.exe --always-on-top --window-borderless --window-title="Phone" --window-x=%WX% --window-y=60 --window-width=380 --keyboard=uhid --keep-active --no-audio --max-fps=30

if errorlevel 1 pause
endlocal
