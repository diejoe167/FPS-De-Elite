@echo off
:: Compila o OtimizaPC e copia o .exe para C:\dev\_saidas\OtimizaPC (pasta que vai pros amigos).
:: Antes, grava as configuracoes DESTE PC (do Diego) em src\referencia.txt e embute no .exe:
:: o relatorio dos amigos compara as configuracoes deles com estas.
:: Dica: rode com o PC no estado "pra jogar" (ex.: depois do Modo Games), que e o que voce quer que eles copiem.
cd /d "%~dp0"
dotnet build src -c Release -nologo -v q || (pause & exit /b 1)
"src\bin\Release\net48\OtimizaPC.exe" --exportar-referencia "src\referencia.txt" --nome Diego || (pause & exit /b 1)
dotnet build src -c Release -nologo -v q || (pause & exit /b 1)
if not exist "C:\dev\_saidas\OtimizaPC" mkdir "C:\dev\_saidas\OtimizaPC"
copy /y "src\bin\Release\net48\OtimizaPC.exe" "C:\dev\_saidas\OtimizaPC\OtimizaPC.exe" >nul || (echo. & echo ERRO: feche o OtimizaPC.exe que esta aberto e rode de novo. & pause & exit /b 1)
echo.
echo Pronto: C:\dev\_saidas\OtimizaPC\OtimizaPC.exe
pause
