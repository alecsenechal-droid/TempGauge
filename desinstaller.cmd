@echo off
rem Desinstalle completement TempGauge (tache, programme, pilote PawnIO).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0uninstall.ps1"
pause
