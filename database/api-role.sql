-- Creates or updates the API's login role. Run by the db-roles compose service, as the database owner, after the
-- migrator has created the vms_app group role and its grants:
--   psql -v ON_ERROR_STOP=1 -v api_password="$API_DB_PASSWORD" -f api-role.sql
--
-- vms_api can read and write the application tables but can only SELECT and INSERT audit events, cannot TRUNCATE,
-- cannot change the schema, and is never the table owner, so it can't use the audit maintenance escape hatch.

\if :{?api_password}
\else
    \echo 'Set api_password (API_DB_PASSWORD) before running this script.'
    \quit 1
\endif

SELECT 'CREATE ROLE vms_api LOGIN'
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'vms_api')
\gexec

ALTER ROLE vms_api WITH LOGIN INHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
    CONNECTION LIMIT 50 PASSWORD :'api_password';
GRANT vms_app TO vms_api;
