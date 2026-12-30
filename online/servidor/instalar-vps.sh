#!/usr/bin/env bash
# Instala o servidor de salas em uma VPS Ubuntu e deixa ligado sozinho, com TLS e aviso para os celulares.
# Uso, dentro desta pasta e com o chave.json nela: sudo bash instalar-vps.sh [endereço]
# Sem endereço, usa o IP público com o sslip.io (1-2-3-4.sslip.io), que não precisa de domínio nem de conta.
# Libere antes as portas TCP 80 e 443 no painel da VPS.
set -euo pipefail
PORTA=6768
PASTA=/opt/salas-fusion
[ "$(id -u)" = 0 ] || { echo "Rode com sudo."; exit 1; }
cd "$(dirname "$0")"
[ -f chave.json ] || { echo "Falta o chave.json nesta pasta."; exit 1; }
if [ $# -gt 0 ]; then ENDERECO="$1"; else
  IP="$(curl -4fsS -m 10 https://api.ipify.org)"
  [[ "$IP" =~ ^[0-9]+(\.[0-9]+){3}$ ]] || { echo "Não descobri o IP público. Passe o endereço no comando."; exit 1; }
  ENDERECO="${IP//./-}.sslip.io"
fi
[[ "$ENDERECO" =~ ^[a-z0-9-]+(\.[a-z0-9-]+)+$ ]] || { echo "Endereço inválido: $ENDERECO"; exit 1; }

export DEBIAN_FRONTEND=noninteractive
apt-get update -q
apt-get install -yq curl ca-certificates caddy
if ! command -v node >/dev/null || [ "$(node -p 'process.versions.node.split(".")[0]')" -lt 24 ]; then
  curl -fsSL https://deb.nodesource.com/setup_24.x | bash -
  apt-get install -yq nodejs
fi

id -u salas >/dev/null 2>&1 || useradd --system --no-create-home --shell /usr/sbin/nologin salas
install -d -m 755 "$PASTA"
install -m 644 servidor.js iniciar.js aviso.js package.json package-lock.json "$PASTA/"
install -m 640 -o root -g salas chave.json "$PASTA/chave.json"
printf '%s\n' "$ENDERECO" > "$PASTA/endereco.txt"
chmod 644 "$PASTA/endereco.txt"
(cd "$PASTA" && npm ci --omit=dev --no-audit --no-fund)

cat > /etc/systemd/system/salas-fusion.service <<UNIDADE
[Unit]
Description=Salas do multiplayer
After=network-online.target
Wants=network-online.target
[Service]
Environment=PORT=$PORTA NODE_ENV=production
WorkingDirectory=$PASTA
ExecStart=$(command -v node) iniciar.js
User=salas
NoNewPrivileges=yes
CapabilityBoundingSet=
ProtectSystem=strict
ProtectHome=yes
PrivateTmp=yes
PrivateDevices=yes
RestrictAddressFamilies=AF_INET AF_INET6 AF_UNIX
Restart=always
RestartSec=2
[Install]
WantedBy=multi-user.target
UNIDADE

# O Caddy cuida do certificado e entrega para o servidor, que só escuta dentro da máquina.
cat > /etc/caddy/Caddyfile <<CADDY
$ENDERECO {
	reverse_proxy 127.0.0.1:$PORTA
}
CADDY

# As imagens Ubuntu da Oracle bloqueiam portas no iptables, além do painel.
if iptables -S INPUT 2>/dev/null | grep -q REJECT; then
  for p in 80 443; do
    iptables -C INPUT -p tcp --dport "$p" -j ACCEPT 2>/dev/null || iptables -I INPUT 1 -p tcp --dport "$p" -j ACCEPT
  done
  if command -v netfilter-persistent >/dev/null; then netfilter-persistent save; fi
fi
systemctl daemon-reload
systemctl enable salas-fusion caddy
systemctl restart salas-fusion caddy

echo "Esperando o certificado de $ENDERECO..."
for _ in $(seq 60); do
  if [ "$(curl -fsS -m 5 "https://$ENDERECO/" 2>/dev/null)" = ok ]; then
    echo "Pronto: https://$ENDERECO responde. Veja o que ele faz com: journalctl -u salas-fusion -f"; exit 0
  fi
  sleep 2
done
echo "Ainda não respondeu de fora. Confira as portas 80 e 443 no painel e: journalctl -u caddy -n 30"; exit 1
