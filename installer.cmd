@echo off
rem Installe TempGauge : double-clic. Une invite UAC s'affiche une fois.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1"
pause
