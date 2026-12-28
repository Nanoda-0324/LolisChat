@echo off
rem LolisChat installer: runs install.ps1 next to this file (copies LolisChat into VPet\mod).
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1"
