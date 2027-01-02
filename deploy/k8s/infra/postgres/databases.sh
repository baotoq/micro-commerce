#!/bin/bash
# Makes each service a database and a login of its own, so that no other service's login can read it (037 SR-001).
# PostgreSQL's image runs this once, when its volume is still empty. For each service, the environment has <SERVICE>_DB_PASSWORD.
set -euo pipefail

for variable in $(compgen -e | grep '_DB_PASSWORD$'); do
  service=$(echo "${variable%_DB_PASSWORD}" | tr '[:upper:]' '[:lower:]')
  psql --set ON_ERROR_STOP=1 --username "$POSTGRES_USER" --set service="$service" --set database="$service-db" --set password="${!variable}" <<'SQL'
CREATE ROLE :"service" LOGIN PASSWORD :'password';
CREATE DATABASE :"database" OWNER :"service";
REVOKE CONNECT ON DATABASE :"database" FROM PUBLIC;
SQL
done

# For search by meaning. Only a superuser may add it, so Catalog can't do it itself.
psql --set ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname catalog-db --command 'CREATE EXTENSION vector'
