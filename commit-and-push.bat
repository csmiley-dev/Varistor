@echo off
REM ================================================
REM  Commit and push all Varistor/PDC changes to GitHub
REM ================================================
cd /d "%~dp0"

echo.
echo Changes to be saved:
echo ------------------------------------------------
git status --short
echo ------------------------------------------------
echo.

git diff --quiet HEAD -- . 2>nul && (
    git ls-files --others --exclude-standard | findstr . >nul || (
        echo Nothing has changed since the last push.
        pause
        exit /b 0
    )
)

set "MSG="
set /p "MSG=Describe the changes (e.g. Simpro labour fix): "
if "%MSG%"=="" set "MSG=Update Varistor and PDC"

REM Add everything except the stray 'nul' file (a reserved Windows name git can't add)
git add -A -- . ":(exclude)nul"
if errorlevel 1 (
    echo ERROR: git add failed.
    pause
    exit /b 1
)

git commit -m "%MSG%"
if errorlevel 1 (
    echo ERROR: git commit failed.
    pause
    exit /b 1
)

git push
if errorlevel 1 (
    echo ERROR: git push failed. Check your internet connection / GitHub sign-in.
    pause
    exit /b 1
)

echo.
echo Done - changes are on GitHub.
pause
