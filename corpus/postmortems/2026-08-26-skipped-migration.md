---
id: pm-2026-08-26-skipped-migration
title: "Postmortem: profile pages failing after accounts-api release"
type: postmortem
date: 2026-08-26
---

# Postmortem: profile pages failing after accounts-api release

**Severity:** SEV2

## Summary

A release of accounts-api read a new column, `MarketingOptIn`, from the Profiles table. The migration that adds the column had not been run, so every profile request failed with `SqlException: Invalid column name 'MarketingOptIn'`.

## Impact

Customers could not open their profile or account pages for 42 minutes. Checkout was not affected, because it does not read profiles. Only accounts-api was affected.

## Timeline (UTC)

- 15:10 accounts-api release swapped into production.
- 15:14 The accounts-api failure-rate alert pages the accounts on-call.
- 15:31 On-call finds the `Invalid column name` errors and realises the migration was not run.
- 15:49 The migration script is run by hand.
- 15:52 Errors stop. Customer impact ends.

## Root cause

Database migrations are run by hand and are not part of the release pipeline. The release checklist mentions them, but the engineer deploying did not know this release had a migration, because the pull request did not say so.

## Action items

- Run migrations from the release pipeline, before the slot swap (owner: Tom Becker, due 2026-10-31).
- Add a "Contains a migration" checkbox to the pull request template (owner: accounts team, done).
