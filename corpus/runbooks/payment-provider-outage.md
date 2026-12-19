---
id: rb-payment-provider-outage
title: Payment provider outage
type: runbook
service: payments-api
---

# Payment provider outage

Card payments go through our primary provider, Contoso Payments. A secondary provider, Fabrikam Pay, is integrated and tested monthly, but it costs more per transaction, so we only use it during a Contoso Payments outage.

## Signs of a provider outage

- payments-api logs `PaymentProviderException` with HTTP 502 or 503 responses from Contoso Payments.
- The Contoso Payments status page reports an incident.
- Checkout itself is healthy; only the payment step fails.

## Switching to the secondary provider

Turn on the feature flag `payments-secondary` in App Configuration (store `shop-config`, label `production`):

```
az appconfig feature enable --name shop-config --feature payments-secondary --label production --yes
```

New payments use Fabrikam Pay within 30 seconds. Payments already started with Contoso Payments are not moved; customers retry them.

Switching providers needs approval from the incident commander, because Fabrikam Pay fees are about 0.4 percentage points higher.

## Switching back

When Contoso Payments has been healthy for 30 minutes, turn the flag off again. Do not switch back while Contoso Payments' status page still shows an open incident.

## Customer communication

Payment failures are always at least a SEV2. Use the "Payments degraded" template on the status page.
