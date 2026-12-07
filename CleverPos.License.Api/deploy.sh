#!/usr/bin/env bash
# Deploy License API + MarketPos.Web: upload sources, build Docker images ON the server.
#
# Usage (Git Bash / WSL), from this folder:
#   bash deploy.sh
#
# Optional env:
#   DEPLOY_HOST=92.38.49.47
#   DEPLOY_USER=root
#   DEPLOY_PATH=/var/www/apilicense

set -euo pipefail

HOST="${DEPLOY_HOST:-92.38.49.47}"
USER_NAME="${DEPLOY_USER:-root}"
REMOTE_PATH="${DEPLOY_PATH:-/var/www/apilicense}"
API_IMAGE="${DEPLOY_IMAGE:-cleverpos-license-api:latest}"
WEB_IMAGE="${DEPLOY_WEB_IMAGE:-marketpos-web:latest}"
REMOTE="${USER_NAME}@${HOST}"

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"

echo "==> Target ${REMOTE}:${REMOTE_PATH}"

SSH=(ssh)
SCP=(scp)
RSYNC_SSH="ssh"

echo "==> Ensure remote folders"
"${SSH[@]}" "${REMOTE}" "mkdir -p '${REMOTE_PATH}/CleverPos.License.Api' '${REMOTE_PATH}/CleverPos.License.Core' '${REMOTE_PATH}/MarketPos.BackOffice' '${REMOTE_PATH}/LogicPOS.UI/Resources/Database/MySql'"

upload_dir() {
  local src="$1"
  local dst="$2"
  if command -v rsync >/dev/null 2>&1; then
    rsync -az --delete \
      --exclude bin/ --exclude obj/ --exclude .vs/ --exclude '*.user' \
      --exclude .env --exclude '*.tar' --exclude deploy.ps1 \
      -e "${RSYNC_SSH}" \
      "${src}/" \
      "${REMOTE}:${dst}/"
  else
    "${SCP[@]}" -r "${src}/." "${REMOTE}:${dst}/"
  fi
}

echo "==> Upload CleverPos.License.Core"
upload_dir "${REPO_ROOT}/CleverPos.License.Core" "${REMOTE_PATH}/CleverPos.License.Core"

echo "==> Upload CleverPos.License.Api"
upload_dir "${SCRIPT_DIR}" "${REMOTE_PATH}/CleverPos.License.Api"

echo "==> Upload MarketPos.BackOffice (web)"
upload_dir "${REPO_ROOT}/MarketPos.BackOffice" "${REMOTE_PATH}/MarketPos.BackOffice"

echo "==> Upload POS MySQL schema (provisioning)"
if command -v rsync >/dev/null 2>&1; then
  rsync -az -e "${RSYNC_SSH}" \
    "${REPO_ROOT}/LogicPOS.UI/Resources/Database/MySql/databaseschema.sql" \
    "${REMOTE}:${REMOTE_PATH}/LogicPOS.UI/Resources/Database/MySql/databaseschema.sql"
else
  "${SCP[@]}" \
    "${REPO_ROOT}/LogicPOS.UI/Resources/Database/MySql/databaseschema.sql" \
    "${REMOTE}:${REMOTE_PATH}/LogicPOS.UI/Resources/Database/MySql/databaseschema.sql"
fi

echo "==> Build images and start on server"
"${SSH[@]}" "${REMOTE}" "set -e
cd '${REMOTE_PATH}'
cp -f CleverPos.License.Api/docker-compose.prod.yml docker-compose.yml
if [ ! -f .env ]; then
  cp CleverPos.License.Api/.env.example .env
  echo 'Created .env from .env.example — fill LICENSE_DB and the other values, then re-run deploy.'
fi
# Generate missing keys on the server (never in git). Existing values are kept.
ensure_key() {
  if ! grep -qE \"^\$1=.{32,}\" .env || grep -qiE \"^\$1=.*change-me\" .env; then
    sed -i \"/^\$1=/d\" .env
    echo \"\$1=\$(openssl rand -base64 48 | tr -d '\\n')\" >> .env
    echo \"Generated \$1 in .env\"
  fi
}
ensure_key OWNER_JWT_SIGNING_KEY
ensure_key AGENT_JWT_SIGNING_KEY
# ADMIN_API_KEY is also the /admin login password — not generated silently.
if ! grep -qE '^ADMIN_API_KEY=.{16,}' .env || grep -qiE '^ADMIN_API_KEY=.*(change-me|dev-admin-key)' .env; then
  echo 'ERROR: set a strong ADMIN_API_KEY (>=16 chars) in .env (it is the /admin password). Example: openssl rand -base64 24'
  exit 1
fi
mkdir -p data/web-keys
docker build -f CleverPos.License.Api/Dockerfile -t '${API_IMAGE}' .
docker build -f MarketPos.BackOffice/Dockerfile -t '${WEB_IMAGE}' .
docker compose -f docker-compose.yml up -d --force-recreate
# Optional nginx snippet install if sites-available exists
if [ -d /etc/nginx/sites-available ]; then
  cp -f CleverPos.License.Api/nginx.dominium-cabinet.conf /etc/nginx/snippets/marketpos-web.conf 2>/dev/null || true
fi
docker ps --filter name=cleverpos-license-api --filter name=marketpos-web
curl -sS -m 5 http://127.0.0.1:5088/health || true
curl -sS -m 5 http://127.0.0.1:5090/health || true
"

echo "==> Done"
echo "    API:  http://${HOST}:5088"
echo "    Web:  http://${HOST}:5090/office  and  http://${HOST}:5090/pos"
echo "    Nginx: include CleverPos.License.Api/nginx.dominium-cabinet.conf locations for /office /pos /_blazor /_framework"
