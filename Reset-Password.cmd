@echo off
cd /d "%~dp0"
echo Closing running MinuAI instances...
taskkill /IM MinuAI.exe /F >nul 2>&1
echo Clearing the dashboard password (providers, tunnels and keys are kept)...
MinuAI.exe --reset-password
pause
