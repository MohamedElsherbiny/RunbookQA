---
id: rb-order-queue-backlog
title: Order events queue backlog
type: runbook
service: order-processor
---

# Order events queue backlog

Placed orders are published to the Service Bus queue `order-events`. order-processor reads them, reserves stock and sends confirmation emails. A backlog means customers get confirmation emails late, and stock may be oversold.

## Alert

The "order-events backlog" alert fires when more than **10,000** messages are waiting for more than 10 minutes.

## Steps

1. Check that order-processor is running and not crash-looping (App Service, then **Log stream**).
2. If it is healthy but too slow, scale it out. It can safely run up to 12 instances:

```
az webapp scale --resource-group shop-prod --name order-processor --instance-count 12
```

Each instance processes about 400 messages per minute.

3. Scale back to the usual 3 instances once the backlog is under 1,000 messages.

## Dead-letter queue

Messages that fail 10 times move to the dead-letter queue `order-events/$deadletterqueue`. Every dead-lettered message is a real customer order.

- **Never purge** the dead-letter queue without written approval from the orders team lead. Purging deletes orders.
- To retry dead-lettered messages after a fix, use the "Resubmit" function in Service Bus Explorer.
