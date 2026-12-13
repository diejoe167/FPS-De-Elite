@echo off
:: Compila o OtimizaPC e gera dist\OtimizaPC.exe (e copia para C:\dev\_saidas\OtimizaPC, se a pasta existir).
:: Antes, grava as configuracoes DESTE PC (do Diego) em src\referencia.txt e embute no .exe:
:: o relatorio dos amigos compara as configuracoes deles com estas.
:: Dica: rode com o PC no estado "pra jogar" (ex.: depois do Modo Games), que e o que voce quer que eles copiem.
cd /d "%~dp0"
:: Nome que aparece no relatorio ("Comparacao com o PC do ..."): troque pelo seu.
set NOME=Diego
dotnet build src -c Release -nologo -v q || (pause & exit /b 1)
"src\bin\Release\net48\OtimizaPC.exe" --exportar-referencia "src\referencia.txt" --nome %NOME% || (pause & exit /b 1)
dotnet build src -c Release -nologo -v q || (pause & exit /b 1)
if not exist "dist" mkdir "dist"
copy /y "src\bin\Release\net48\OtimizaPC.exe" "dist\OtimizaPC.exe" >nul || (echo. & echo ERRO: feche o OtimizaPC.exe que esta aberto e rode de novo. & pause & exit /b 1)
if exist "C:\dev\_saidas\OtimizaPC" copy /y "dist\OtimizaPC.exe" "C:\dev\_saidas\OtimizaPC\OtimizaPC.exe" >nul
echo.
echo Pronto: %~dp0dist\OtimizaPC.exe
pause
