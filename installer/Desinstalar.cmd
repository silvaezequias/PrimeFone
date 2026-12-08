@echo off
:: Remove o PrimeFone (pede permissao de administrador)
net session >nul 2>&1 || (powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs" & exit /b)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0instalar.ps1" -Remover
pause