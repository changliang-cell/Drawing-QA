@echo off
setlocal EnableExtensions EnableDelayedExpansion
chcp 65001 >nul

set "TARGET_APPDATA=%APPDATA%"
set "SILENT=0"

:parse_args
if "%~1"=="" goto args_done
if /I "%~1"=="/silent" (
  set "SILENT=1"
  shift
  goto parse_args
)
if /I "%~1"=="/test-appdata" (
  set "TARGET_APPDATA=%~2"
  shift
  shift
  goto parse_args
)
shift
goto parse_args
:args_done

echo ============================================================
echo   DrawingAudit - Revit Add-in Uninstaller
echo ============================================================
echo.

set "REMOVED=0"
for %%V in (2024 2025 2026 2027) do (
  set "ADDIN_BASE=%TARGET_APPDATA%\Autodesk\Revit\Addins\%%V"
  if exist "!ADDIN_BASE!\DrawingAudit.addin" (
    del /F /Q "!ADDIN_BASE!\DrawingAudit.addin"
    echo [DEL] !ADDIN_BASE!\DrawingAudit.addin
    set /a REMOVED+=1
  )
  if exist "!ADDIN_BASE!\DrawingAudit" (
    rmdir /S /Q "!ADDIN_BASE!\DrawingAudit"
    echo [DEL] !ADDIN_BASE!\DrawingAudit
    set /a REMOVED+=1
  )
)

echo.
if "%REMOVED%"=="0" (
  echo 未發現已安裝的 DrawingAudit 外掛。
) else (
  echo 已完整移除 DrawingAudit 外掛。
)

if "%SILENT%"=="0" (
  echo.
  pause
)
exit /b 0
