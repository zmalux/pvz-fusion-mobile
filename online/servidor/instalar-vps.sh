#!/usr/bin/env bash
# Instala o servidor de salas em uma VPS Ubuntu/Debian e deixa ligado sozinho.
# Uso, dentro desta pasta: sudo bash instalar-vps.sh [porta]
set -euo pipefail
PORTA="${1:-6768}"
[ "$(id -u)" = 0 ] || { echo "Rode com sudo."; exit 1; }
cd "$(dirname "$0")"
if ! command -v node >/dev/null || [ "$(node -p 'process.versions.node.split(".")[0]')" -lt 20 ]; then
  curl -fsSL https://deb.nodesource.com/setup_24.x | bash -
  apt-get install -y nodejs
fi
install -d /opt/salas-fusion
install -m 644 servidor.js package.json package-lock.json /opt/salas-fusion/
(cd /opt/salas-fusion && npm ci --omit=dev --no-audit --no-fund)
cat > /etc/systemd/system/salas-fusion.service <<UNIDADE
[Unit]
Description=Salas do multiplayer
After=network-online.target
Wants=network-online.target
[Service]
Environment=PORT=$PORTA NODE_ENV=production
WorkingDirectory=/opt/salas-fusion
ExecStart=$(command -v node) servidor.js
DynamicUser=yes
NoNewPrivileges=yes
ProtectSystem=strict
ProtectHome=yes
Restart=always
RestartSec=2
[Install]
WantedBy=multi-user.target
UNIDADE
systemctl daemon-reload
systemctl enable --now salas-fusion
systemctl restart salas-fusion
# As imagens Ubuntu da Oracle bloqueiam portas no iptables, além do painel.
if iptables -S INPUT 2>/dev/null | grep -q REJECT && ! iptables -C INPUT -p tcp --dport "$PORTA" -j ACCEPT 2>/dev/null; then
  iptables -I INPUT 1 -p tcp --dport "$PORTA" -j ACCEPT
  command -v netfilter-persistent >/dev/null && netfilter-persistent save
fi
sleep 1
curl -fsS "http://127.0.0.1:$PORTA/" && echo
echo "Pronto. Libere a porta TCP $PORTA no painel da VPS e use IP_DA_VPS:$PORTA no jogo."
