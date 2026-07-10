@echo off
setlocal
chcp 65001 >nul 2>&1
set "SCRIPT_DIR=%~dp0"
set "PROJECT_DIR=%SCRIPT_DIR%..\.."
set "PYTHON=%PROJECT_DIR%\.venv-asr\Scripts\python.exe"
set PYTHONIOENCODING=utf-8
if not exist "%PYTHON%" (
  echo Local ASR Python environment is missing: %PYTHON% 1>&2
  exit /b 2
)
"%PYTHON%" "%SCRIPT_DIR%sensevoice_asr.py" %*
