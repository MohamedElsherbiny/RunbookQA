---
id: pm-2026-02-11-payment-provider
title: "Postmortem: card payments failing during Contoso Payments outage"
type: postmortem
date: 2026-02-11
---

# Postmortem: card payments failing during Contoso Payments outage

**Severity:** SEV1

## Summary

Our primary payment provider, Contoso Payments, had a regional outage. About 60% of card payments failed until we switched to the secondary provider, Fabrikam Pay.

## Impact

Customers could add items and start checkout, but the payment step failed for roughly 60% of attempts. Around 1,900 payment attempts failed. payments-api was the only service affected.

## Timeline (UTC)

- 13:58 Contoso Payments starts returning HTTP 503 to a large share of requests.
- 14:02 The "payment failure rate" alert pages the payments on-call.
- 14:09 On-call confirms the Contoso Payments status page shows an incident and declares a SEV1.
- 14:24 The incident commander approves switching providers, after checking the extra fees.
- 14:31 `payments-secondary` flag turned on.
- 14:33 Payment success rate back to normal on Fabrikam Pay. Customer impact ends.
- 16:10 Contoso Payments resolves its incident; we switch back after 30 healthy minutes, at 16:40.

## Root cause

An outage at Contoso Payments, outside our control. Our part: the switch to the secondary provider took 22 minutes after the incident was declared because the approval step was not clear.

## Action items

- Pre-approve switching providers for any Contoso Payments outage longer than 10 minutes (owner: Head of Payments).
- Add the provider switch to the payment alert's description so on-call sees it straight away (owner: payments team).
