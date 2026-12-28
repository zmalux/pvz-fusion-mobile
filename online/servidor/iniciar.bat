@echo off
chcp 65001 >nul
title Servidor de salas
cd /d "%~dp0"
where node >nul 2>nul || (echo Falta o Node.js. Instale com:  winget install OpenJS.NodeJS.LTS & echo Depois abra este arquivo de novo. & pause & exit /b 1)
where cloudflared >nul 2>nul || (echo Falta o cloudflared. Instale com:  winget install Cloudflare.cloudflared & echo Depois abra este arquivo de novo. & pause & exit /b 1)
if not exist node_modules\ws call npm install --omit=dev --no-audit --no-fund || (pause & exit /b 1)
start "Servidor de salas" cmd /k node servidor.js
echo.
echo Procure abaixo o endereco que termina em trycloudflare.com.
echo E ele que vai no campo "Endereco do servidor" do jogo. Ele muda toda vez que voce abre este arquivo.
echo Deixe as duas janelas abertas enquanto jogam.
echo.
cloudflared tunnel --url http://localhost:8080
pause
