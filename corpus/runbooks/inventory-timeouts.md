---
id: rb-inventory-timeouts
title: Inventory availability timeouts
type: runbook
service: inventory-api
---

# Inventory availability timeouts

inventory-api asks the warehouse system for stock levels. When the warehouse system is slow, `StockClient.GetAvailabilityAsync` throws `TimeoutException`. This is a known, long-standing issue (bug 2150) and is not usually caused by our releases.

## What customers see

Product pages show "Availability unknown" instead of failing. Checkout still works: it reserves stock later, in order-processor.

## Steps

1. Check the warehouse system's status page. If they have an incident, there is little to do on our side; note it in #team-inventory.
2. If timeouts exceed 10% of calls for more than 15 minutes, scale out inventory-api. The plan allows at most **6 instances**:

```
az webapp scale --resource-group shop-prod --name inventory-api --instance-count 6
```

3. The timeout is set by `Inventory:TimeoutMs` in App Configuration. The default is **5000 ms**. You may raise it to 8000 ms during an incident, but return it to the default afterwards: long timeouts tie up threads and make the whole API slower.

## Circuit breaker

After 20 consecutive failures, the circuit breaker opens for 60 seconds and inventory-api stops calling the warehouse system. Seeing "circuit open" in the logs is expected during a warehouse outage and is not a separate problem.
