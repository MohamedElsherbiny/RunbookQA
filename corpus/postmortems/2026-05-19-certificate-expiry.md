---
id: pm-2026-05-19-certificate-expiry
title: "Postmortem: API certificate expired"
type: postmortem
date: 2026-05-19
---

# Postmortem: API certificate expired

**Severity:** SEV1

## Summary

The TLS certificate for `api.shop.example` expired at midnight. The mobile apps and the checkout flow on the website could not reach the APIs until a new certificate was installed.

## Impact

For 72 minutes, every request to `api.shop.example` failed with a certificate error. This took down checkout-api and every other public API, and with them the mobile apps.

## Timeline (UTC)

- 00:00 The certificate expires.
- 00:07 The synthetic login check fails and pages the platform on-call.
- 00:19 On-call finds the expired certificate and declares a SEV1.
- 00:58 A new certificate version is issued by hand in Key Vault.
- 01:12 After a forced sync, App Service serves the new certificate and traffic recovers.

## Root cause

Automatic renewal had been failing for 30 days. During a DNS migration in April, the `_acme-challenge` TXT record was not copied, so the certificate authority could not validate the domain. The "expires in 21 days" alert went to an email list that had been deleted.

## Action items

- Send certificate alerts to PagerDuty instead of email (owner: platform team).
- Add the DNS records that certificate renewal needs to the DNS migration checklist (owner: platform team).
- Lower the "renew by hand" alert from 3 days to 7 days (owner: platform team).
