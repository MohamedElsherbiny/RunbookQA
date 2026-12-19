---
id: rb-certificates
title: TLS certificate renewal
type: runbook
service: all
---

# TLS certificate renewal

The certificates for `shop.example` and `api.shop.example` are stored in Key Vault `shop-kv` and renewed automatically 30 days before they expire. App Service picks up a renewed certificate within 24 hours.

## Alerts

- "Certificate expires in 21 days" means automatic renewal has failed. Fix it during working hours.
- "Certificate expires in 3 days" is a SEV2. Renew by hand today.

## Renewing by hand

1. In Key Vault `shop-kv`, open the certificate and choose **New version**. The issuing certificate authority is configured on the certificate policy.
2. Force App Service to pick up the new version straight away:

```
az webapp config ssl sync --resource-group shop-prod --name <app-name> --key-vault shop-kv --key-vault-certificate-name <certificate-name>
```

3. Check the expiry date the site serves:

```
openssl s_client -connect api.shop.example:443 -servername api.shop.example </dev/null | openssl x509 -noout -enddate
```

## Why renewal fails

Usually the certificate authority cannot validate domain ownership because a DNS record was changed. Check the `_acme-challenge` TXT record first.
