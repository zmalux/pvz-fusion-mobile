@echo off
chcp 65001 >nul
title Servidor de salas
cd /d "%~dp0"
where node >nul 2>nul || (echo Falta o Node.js. Instale com:  winget install OpenJS.NodeJS.LTS & echo Depois abra este arquivo de novo. & pause & exit /b 1)
if not exist node_modules\ws call npm install --omit=dev --no-audit --no-fund || (pause & exit /b 1)
node iniciar.js
pause
