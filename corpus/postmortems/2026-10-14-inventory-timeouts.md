---
id: pm-2026-10-14-inventory-timeouts
title: "Postmortem: stock levels unavailable during warehouse slowdown"
type: postmortem
date: 2026-10-14
---

# Postmortem: stock levels unavailable during warehouse slowdown

**Severity:** SEV3

## Summary

The warehouse system's database slowed down after a vendor maintenance job. inventory-api calls to it timed out, and product pages showed "Availability unknown".

## Impact

Product pages showed "Availability unknown" for most products. Customers could still buy; stock was reserved correctly later by order-processor. inventory-api was the only affected service.

## Timeline (UTC)

- 08:00 Warehouse system response times rise from 200 ms to over 5 seconds.
- 09:30 An inventory engineer notices the error rate on the team dashboard. No alert had fired, because the timeout alert only counts failed checkouts.
- 09:45 inventory-api scaled out to 6 instances and the timeout raised to 8000 ms; this has little effect.
- 12:00 The vendor rebuilds a missing database index and response times return to normal. Impact ends.

## Root cause

A missing index in the warehouse vendor's database after their maintenance. On our side, we had no alert on inventory-api's own timeout rate.

## Action items

- Add an alert on inventory-api's timeout rate (owner: inventory team).
- Ask the vendor to notify us before maintenance (owner: inventory team lead).
- Return `Inventory:TimeoutMs` to the 5000 ms default (done).
