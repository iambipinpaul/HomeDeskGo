-- The official image runs this once over its local socket before accepting TCP.
-- Leave cluster administration to local "docker compose exec postgres psql -U postgres".
\getenv app_password POSTGRES_PASSWORD
BEGIN;
CREATE ROLE homedeskgo LOGIN PASSWORD :'app_password';
ALTER DATABASE homedeskgo OWNER TO homedeskgo;
ALTER ROLE postgres PASSWORD NULL;
COMMIT;
