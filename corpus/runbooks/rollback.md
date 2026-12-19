---
id: rb-rollback
title: Rolling back a release
type: runbook
service: all
---

# Rolling back a release

Every API is deployed to a `staging` slot in Azure App Service and then swapped into production. Rolling back is swapping the slots again: the previous version is still running in `staging`.

## Steps

1. Confirm that the previous version is still in the staging slot. Open the App Service, then **Deployment slots**, and check the version tag.
2. Swap the slots:

```
az webapp deployment slot swap --resource-group shop-prod --name <app-name> --slot staging --target-slot production
```

3. A swap takes about **3 minutes**, including warm-up. Watch the error rate on the service dashboard until it returns to normal.
4. Post the rollback in the incident channel and mark the release as "Rolled back" in Azure DevOps.

## When not to roll back

- If the release ran a **destructive** migration (dropped or renamed a column), the old version will fail too. Fix forward instead.
- If a feature flag can switch off the broken code, use the flag. It is faster and keeps the rest of the release.

## After a rollback

The next release is blocked until the change that caused the rollback is reverted or fixed, with a link to the incident in the pull request.
