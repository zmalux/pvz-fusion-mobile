@echo off
chcp 65001 >nul
title Servidor de salas
cd /d "%~dp0"
where node >nul 2>nul || (echo Falta o Node.js. Instale com:  winget install OpenJS.NodeJS.LTS & pause & exit /b 1)
net session >nul 2>nul || (powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'" & exit /b)
node instalar.js remover
pause
