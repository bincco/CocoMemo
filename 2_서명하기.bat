@echo off
set "EXE=%~dp0cocomemo\bin\Release\net48\cocomemo.exe"
if not exist "%EXE%" ( echo Build first: select Release and press Ctrl+Shift+B & pause & exit /b )
start "" /wait "%EXE%" --sign "%EXE%"
explorer "%~dp0cocomemo\bin\Release\net48"
