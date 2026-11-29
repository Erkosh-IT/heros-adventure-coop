@echo off
net session >nul 2>&1
if %errorlevel% neq 0 (
    echo Requesting Administrator privileges to open UDP ports 32181-32188 for Host...
    powershell.exe -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)
netsh advfirewall firewall delete rule name="HerosAdventure Coop Host UDP" >nul 2>&1
netsh advfirewall firewall add rule name="HerosAdventure Coop Host UDP" dir=in action=allow protocol=UDP localport=32181-32188 profile=any
echo.
echo [OK] Inbound UDP ports 32181-32188 allowed for Hero's Adventure Co-op Host!
pause