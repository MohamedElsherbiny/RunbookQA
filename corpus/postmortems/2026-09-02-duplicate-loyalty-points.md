---
id: pm-2026-09-02-duplicate-loyalty-points
title: "Postmortem: loyalty points awarded twice"
type: postmortem
date: 2026-09-02
---

# Postmortem: loyalty points awarded twice

**Severity:** SEV2

## Summary

The nightly job that awards loyalty points for the previous day's orders ran twice. The scheduler was restarted during maintenance while the job was running, and it started the job again from the beginning. The job is not idempotent, so about 9,000 customers received double points. No code had changed.

## Impact

Customers saw inflated points balances in loyalty-api and the app, and some spent the extra points. Points kept being double-counted on each nightly run until the fix, because the restarted schedule kept two triggers.

## Timeline (UTC)

- 30 August, 22:00 The scheduler restarts during maintenance and the points job runs a second time.
- 1 September, 09:00 Support reports several customers asking about unexpectedly high balances.
- 1 September, 11:20 The loyalty team finds the duplicate scheduler trigger.
- 1 September, 15:30 The duplicate trigger is removed and a guard against double awards is deployed. Duplicate awards stop; customer impact ends.
- 2 September, 16:00 Clean-up of the duplicated points is finished.

## Root cause

The points job assumed it would only run once per day and did not record which orders it had already processed. Restarting the scheduler created a second trigger for the same job.

## Action items

- Make the points job idempotent by recording processed order IDs (owner: loyalty team).
- Alert when the total points awarded in a night is more than twice the 30-day average (owner: loyalty team).
