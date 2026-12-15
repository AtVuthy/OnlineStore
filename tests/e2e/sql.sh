#!/bin/bash
# Runs a query against the test database in the SQL Server container: sql.sh "query" [database]
# Set SQL_CONTAINER / SA_PASSWORD / DB if yours differ.
docker exec "${SQL_CONTAINER:-mssql}" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "${SA_PASSWORD:-Dev_Passw0rd!}" -d "${2:-${DB:-OnlineStoreNew}}" -I -h -1 -W -b -Q "SET NOCOUNT ON; $1"
