@echo off
REM ============================================================
REM  PayGuard — Start All APIs Locally
REM  Opens two terminal windows for User API and Admin API
REM ============================================================
echo.
echo ============================================================
echo  PayGuard — Starting All APIs
echo ============================================================
echo.
echo Starting User API on port 5105...
start "PayGuard.Web" cmd /c "cd /d C:\source\repos\PayGuard && dotnet run --project src\PayGuard.Web"
timeout /t 3 /nobreak > nul

echo Starting Admin API on port 5002...
start "PayGuard.AdminApi" cmd /c "cd /d C:\source\repos\PayGuard && dotnet run --project src\PayGuard.AdminApi"
timeout /t 3 /nobreak > nul

echo.
echo ============================================================
echo  APIs starting in separate windows...
echo ============================================================
echo.
echo   User API :  http://localhost:5105  (Swagger: /swagger)
echo   Admin API:  http://localhost:5002  (Admin Portal: /admin)
echo.
echo   Wait ~30 seconds for full startup.
echo.
echo   To stop: close the terminal windows or press Ctrl+C.
echo.
echo ============================================================
pause
