@echo off
rem Two Track Games asset QA: drag a .blend, .fbx or .obj onto this file.
rem It runs Blender in the background, writes the report to Tools\asset_qa\reports\<asset>\ and opens it.
rem Extra options go after the file, e.g.  asset_qa.bat model.fbx --profile weapon --fix
setlocal
set "BLENDER=%BLENDER_EXE%"
if "%BLENDER%"=="" set "BLENDER=C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
if not exist "%BLENDER%" (
	echo Blender was not found at "%BLENDER%".
	echo Set the BLENDER_EXE environment variable to your blender.exe and run this again.
	pause
	exit /b 1
)
if "%~1"=="" (
	echo Drag a .blend, .fbx or .obj file onto asset_qa.bat
	pause
	exit /b 1
)
if not exist "%~dp0reports" mkdir "%~dp0reports"
if exist "%~dp0reports\last_report.txt" del "%~dp0reports\last_report.txt"
echo Checking "%~nx1" ... (log: Tools\asset_qa\reports\last_run.log)
"%BLENDER%" -b --factory-startup --python "%~dp0blender\run_qa.py" -- --asset "%~1" %2 %3 %4 %5 %6 > "%~dp0reports\last_run.log" 2>&1
if not exist "%~dp0reports\last_report.txt" (
	echo The check did not finish. The log is in Tools\asset_qa\reports\last_run.log - tell Claude and it will read it.
	pause
	exit /b 1
)
for /f "usebackq delims=" %%r in ("%~dp0reports\last_report.txt") do start "" "%%r"
endlocal
