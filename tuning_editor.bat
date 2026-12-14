@echo off
rem Tuning editor: a local page (http://127.0.0.1:8765) of spreadsheet tabs over Assets/data/*.json.
rem Close this window (or Ctrl+C) to stop it. README: Tools\tuning_editor\README.md
cd /d "%~dp0"
python Tools\tuning_editor\server.py %*
if errorlevel 1 pause
