@echo off
:: Compila o OtimizaPC e copia o .exe para C:\dev\_saidas\OtimizaPC (pasta que vai pros amigos)
cd /d "%~dp0"
dotnet build src -c Release -nologo -v q || (pause & exit /b 1)
if not exist "C:\dev\_saidas\OtimizaPC" mkdir "C:\dev\_saidas\OtimizaPC"
copy /y "src\bin\Release\net48\OtimizaPC.exe" "C:\dev\_saidas\OtimizaPC\OtimizaPC.exe" >nul
echo.
echo Pronto: C:\dev\_saidas\OtimizaPC\OtimizaPC.exe
pause
