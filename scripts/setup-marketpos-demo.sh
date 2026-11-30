#!/usr/bin/env bash
# Create marketpos_demo MySQL DB + POS schema on the deploy host.
set -euo pipefail
ROOT="${1:-/var/www/apilicense}"
SCHEMA="${ROOT}/LogicPOS.UI/Resources/Database/MySql/databaseschema.sql"
MYSQL_PWD="${MYSQL_ROOT_PASSWORD:-Asd+12345678}"
export MYSQL_PWD

if [ ! -f "$SCHEMA" ]; then
  SCHEMA="${ROOT}/CleverPos.License.Api/Provisioning/databaseschema.sql"
fi
if [ ! -f "$SCHEMA" ]; then
  echo "Schema not found"
  exit 1
fi

mysql -uroot <<'SQL'
CREATE DATABASE IF NOT EXISTS marketpos_demo CHARACTER SET utf8 COLLATE utf8_general_ci;
SQL

# Apply schema only if fin_article missing
EXISTS=$(mysql -uroot -N -e "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema='marketpos_demo' AND table_name='fin_article';")
if [ "$EXISTS" = "0" ]; then
  echo "Applying POS schema to marketpos_demo..."
  mysql -uroot marketpos_demo < "$SCHEMA"
else
  echo "Schema already present in marketpos_demo"
fi

echo "Demo DB ready: marketpos_demo"
mysql -uroot -N -e "SELECT COUNT(*) AS tables_count FROM information_schema.tables WHERE table_schema='marketpos_demo';"
