@echo off
REM ============================================================
REM  PayGuard — Seed Demo Data
REM  Run this script AFTER starting PayGuard.Web in another terminal
REM ============================================================
set BASE_URL=http://localhost:5105/api/v1

echo.
echo ============================================================
echo  PayGuard Demo Data Seeder
echo ============================================================
echo.
echo Make sure PayGuard.Web is running in another terminal:
echo   dotnet run --project src\PayGuard.Web
echo.
echo The SuperAdmin is created automatically on startup:
echo   Email: admin@payguard.com
echo   Password: Admin@123
echo   Role: SuperAdmin
echo.
echo Registering test users...
echo.

REM ── Register Buyer ──
echo [1/4] Registering Buyer (buyer@payguard.com)...
curl -s -X POST "%BASE_URL%/auth/register" ^
  -H "Content-Type: application/json" ^
  -d "{\"email\":\"buyer@payguard.com\",\"password\":\"Test@123\",\"firstName\":\"Alice\",\"lastName\":\"Johnson\",\"phoneNumber\":\"08010000001\"}" > nul
echo Done.

REM ── Register Seller ──
echo [2/4] Registering Seller (seller@payguard.com)...
curl -s -X POST "%BASE_URL%/auth/register" ^
  -H "Content-Type: application/json" ^
  -d "{\"email\":\"seller@payguard.com\",\"password\":\"Test@123\",\"firstName\":\"Bob\",\"lastName\":\"Smith\",\"phoneNumber\":\"08010000002\"}" > nul
echo Done.

REM ── Register KYC User ──
echo [3/4] Registering KYC User (kycuser@payguard.com)...
curl -s -X POST "%BASE_URL%/auth/register" ^
  -H "Content-Type: application/json" ^
  -d "{\"email\":\"kycuser@payguard.com\",\"password\":\"Test@123\",\"firstName\":\"Charlie\",\"lastName\":\"Brown\",\"phoneNumber\":\"08010000003\"}" > nul
echo Done.

REM ── Register Support Agent ──
echo [4/4] Registering Support (support@payguard.com)...
curl -s -X POST "%BASE_URL%/auth/register" ^
  -H "Content-Type: application/json" ^
  -d "{\"email\":\"support@payguard.com\",\"password\":\"Test@123\",\"firstName\":\"Diana\",\"lastName\":\"Prince\",\"phoneNumber\":\"08010000004\"}" > nul
echo Done.

echo.
echo ============================================================
echo  Demo Data Seeded Successfully!
echo ============================================================
echo.
echo  Test Credentials:
echo  ─────────────────────────────────────────────
echo  SuperAdmin: admin@payguard.com / Admin@123
echo  Buyer:      buyer@payguard.com  / Test@123
echo  Seller:     seller@payguard.com / Test@123
echo  KYC User:   kycuser@payguard.com / Test@123
echo  Support:    support@payguard.com / Test@123
echo.
echo  Admin Login URL: http://localhost:5002
echo  API Swagger:     http://localhost:5001/swagger
echo.
echo ============================================================
