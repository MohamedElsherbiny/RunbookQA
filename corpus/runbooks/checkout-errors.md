---
id: rb-checkout-errors
title: Checkout API returning 5xx errors
type: runbook
service: checkout-api
---

# Checkout API returning 5xx errors

Use this runbook when the "Checkout 5xx rate" alert fires (more than 2% of checkout requests failing over 5 minutes) or customers report that they cannot place orders.

## First five minutes

1. Open the **Checkout** dashboard in Application Insights and check whether failures started at a deploy. Release markers are shown as vertical lines.
2. Group failures by exception type. A single new exception type that started at a release points to the release.
3. Post in #incident-checkout that you are investigating. If more than 5% of checkouts fail, declare a SEV1 (see the on-call runbook).

## Kill switches

Most checkout features ship behind feature flags in Azure App Configuration (store `shop-config`). Turning a flag off takes effect within 30 seconds, without a deploy.

| Feature | Flag |
|---|---|
| Loyalty discount | `loyalty-discount` |
| Gift card payments | `gift-cards` |
| Address autocomplete | `address-autocomplete` |

To turn the loyalty discount off in production:

```
az appconfig feature disable --name shop-config --feature loyalty-discount --label production --yes
```

Turning a flag off is always safer than a rollback: it is instant and does not undo unrelated changes.

## If no flag covers the failing code

Roll back the release (see the rollback runbook). Checkout has no database migrations of its own, so a rollback is safe.

## Escalation

The checkout team owns this service. Page the checkout on-call through PagerDuty service "Checkout". If payments fail rather than checkout itself, use the payment provider runbook instead.
