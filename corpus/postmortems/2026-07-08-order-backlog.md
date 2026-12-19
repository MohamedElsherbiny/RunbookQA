---
id: pm-2026-07-08-order-backlog
title: "Postmortem: order confirmations delayed during summer sale"
type: postmortem
date: 2026-07-08
---

# Postmortem: order confirmations delayed during summer sale

**Severity:** SEV2

## Summary

On the first morning of the summer sale, orders arrived about four times faster than usual. order-processor, running at its usual 3 instances, fell behind, and the `order-events` queue reached 48,000 messages.

## Impact

Orders were accepted, but confirmation emails arrived up to two hours late, and about 120 items were oversold because stock was reserved late. Customers contacted support to ask whether their orders had gone through.

## Timeline (UTC)

- 11:00 The sale starts. The backlog starts growing straight away.
- 11:25 The "order-events backlog" alert fires and pages the orders on-call.
- 11:40 On-call confirms order-processor is healthy but too slow.
- 12:05 order-processor scaled out to 12 instances.
- 13:10 The backlog is cleared and confirmations are on time again. Customer impact ends.

## Root cause

order-processor has no autoscaling, and nobody scaled it up before the sale even though marketing had shared traffic forecasts. The alert threshold (10,000 messages for 10 minutes) also meant we were alerted 25 minutes into the backlog.

## Action items

- Add an autoscale rule to order-processor based on queue length (owner: orders team).
- Add "scale for expected traffic" to the checklist for every planned sale (owner: engineering manager, orders).
- Reserve stock at checkout rather than in order-processor (owner: orders team).
