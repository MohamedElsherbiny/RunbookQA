---
id: pm-2026-04-03-redis-sessions
title: "Postmortem: all customers logged out after Redis flush"
type: postmortem
date: 2026-04-03
---

# Postmortem: all customers logged out after Redis flush

**Severity:** SEV2

## Summary

While freeing memory on the Redis cache, an engineer ran `FLUSHDB` without selecting a database. It ran against database 0, which holds sessions and carts, and logged every customer out.

## Impact

Every signed-in customer (about 14,000) was logged out and lost the contents of their cart. Customers could sign in again and keep shopping. The web front end (web-frontend) was affected; no orders were lost.

## Timeline (UTC)

- 09:15 `FLUSHDB` runs against database 0 instead of database 2.
- 09:21 Support raises the alarm after a spike in chats from customers who were logged out.
- 09:24 The engineer realises what happened and reports it in #incident-web.
- 09:55 Sign-in rates return to normal as customers sign back in. The incident is closed.

## Root cause

`redis-cli` runs commands against database 0 unless you pass `-n`. The old runbook showed the command without `-n 2`, and nothing stopped a destructive command against the sessions database.

## Action items

- Update the Redis runbook to always use `-n 2` and to warn about database 0 (done).
- Rename the `FLUSHDB` and `FLUSHALL` commands on the production cache so they can't be run by accident (owner: platform team).
- Store carts in SQL as well as Redis, so they survive a cache loss (owner: web team).
