---
id: rb-on-call
title: On-call and incident severity
type: runbook
service: all
---

# On-call and incident severity

## Severity levels

| Severity | Definition | Response |
|---|---|---|
| SEV1 | Checkout or payments unavailable, or more than 5% of checkouts failing | Page the incident commander immediately. Status page update within 15 minutes. |
| SEV2 | A customer-facing feature is broken or badly degraded, but customers can still buy | Page the owning team. Status page update if customers are affected for more than 30 minutes. |
| SEV3 | Internal tools or a small number of customers affected | Handle in working hours. No page. |

When in doubt, choose the higher severity. Downgrading later is cheap.

## During a SEV1

- The incident commander (IC) leads. The engineer who was paged first stays on as the technical lead.
- Post an update in the incident channel every **30 minutes**, even if nothing has changed.
- The IC decides on rollbacks, provider switches and customer communication.

## After an incident

- SEV1 and SEV2 incidents need a written postmortem within **5 business days**, using the postmortem template.
- Postmortems are blameless: describe what the system allowed to happen, not who made a mistake.
- Every action item has an owner and a due date, and is tracked as a work item tagged `postmortem`.

## Rotation

Each team has a weekly rotation that changes on Mondays at 09:00 UTC. Rotations and phone numbers are kept in PagerDuty, not in this wiki.
