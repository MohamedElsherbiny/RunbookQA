---
id: rb-database-migrations
title: Running database migrations
type: runbook
service: accounts-api
---

# Running database migrations

Schema changes for accounts-api and orders-api are SQL scripts in `db/migrations`. They are **not yet run by the release pipeline**, so whoever deploys must run them by hand.

## Order of operations

1. Run the migration **before** deploying the service that depends on it. New code that reads a column that does not exist yet fails immediately with `SqlException: Invalid column name '<column>'`.
2. Deploy the service.
3. Only after the new version has been healthy for 24 hours, run any clean-up script that drops old columns. Dropping columns early makes a rollback impossible.

## Running a script

```
sqlcmd -S shop-sql.database.windows.net -d shop -G -i db/migrations/<script>.sql
```

The `-G` flag signs in with your Microsoft Entra ID account. You need the `db-migrators` group.

## Rules

- Never run migrations between 12:00 and 14:00 UTC, the daily peak.
- Scripts that touch a table with more than 10 million rows (Orders, OrderLines, Events) need approval from a DBA in #dba-requests first.
- Every script must be safe to run twice. Use `IF NOT EXISTS` checks.

## Checking whether a migration has run

```
SELECT COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS
WHERE TABLE_NAME = 'Profiles';
```

If the service is already deployed and failing with `Invalid column name`, run the missing migration now. That is faster than rolling back, as long as the script is additive (adds columns or tables only).
