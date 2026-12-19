---
id: pm-2026-11-27-gift-card-checkout
title: "Postmortem: checkout failing for gift card orders"
type: postmortem
date: 2026-11-27
---

# Postmortem: checkout failing for gift card orders

**Severity:** SEV1

## Summary

Release 2026.11.27.1 of checkout-api changed how order totals are calculated. Orders paid partly with a gift card failed with an `ArgumentNullException`. On a Black Friday morning, that was 7% of all checkouts.

## Impact

7% of checkouts failed for 23 minutes, about 2,300 orders. checkout-api was the only service affected.

## Timeline (UTC)

- 10:05 Release 2026.11.27.1 swapped into production.
- 10:09 The "Checkout 5xx rate" alert pages the checkout on-call.
- 10:16 SEV1 declared. The failures are all `ArgumentNullException` in `OrderTotals.Apply`, starting at the release.
- 10:24 The incident commander decides to roll back, because no feature flag covers the totals change.
- 10:28 The slot swap back completes and failures stop. Customer impact ends.

## Root cause

The new totals code assumed every payment had a card. Gift card payments have none. The tests covered card-only orders and did not include a gift card case.

## Action items

- Put changes to order totals behind a feature flag (owner: checkout team).
- Add gift card and mixed-payment orders to the checkout test suite (owner: checkout team).
- Freeze releases on Black Friday and Cyber Monday (owner: engineering director).
