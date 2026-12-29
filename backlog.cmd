@echo off
setlocal
cd /d "%~dp0" || exit /b 1
if not exist "tools\tracker\node_modules\backlog.md\cli.js" (
    echo Run npm.cmd ci --prefix tools/tracker --ignore-scripts --no-audit --no-fund first. 1>&2
    exit /b 1
)
node.exe "tools\tracker\node_modules\backlog.md\cli.js" %*
exit /b %errorlevel%
