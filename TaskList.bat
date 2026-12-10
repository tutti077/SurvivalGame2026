@echo off
rem Task list: a local page (http://127.0.0.1:8770) with the Development and Art boards.
rem Close this window (or Ctrl+C) to stop it. README: Tools\task_list\README.md
cd /d "%~dp0"
python Tools\task_list\server.py %*
if errorlevel 1 pause
