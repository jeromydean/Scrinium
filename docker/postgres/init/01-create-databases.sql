-- Runs once, when the postgres-data volume is empty. The application database
-- (POSTGRES_DB, default "scrinium") is created by the image itself.
CREATE DATABASE keycloak;
