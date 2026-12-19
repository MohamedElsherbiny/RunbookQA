---
id: rb-redis-cache
title: Redis cache memory pressure
type: runbook
service: redis
---

# Redis cache memory pressure

The shop uses one Azure Cache for Redis instance (`shop-redis`) with several logical databases:

| Database | Contents | Safe to flush? |
|---|---|---|
| 0 | Customer sessions and shopping carts | **No, never.** Flushing logs every customer out and empties their carts. |
| 1 | Rate-limit counters | Yes, but limits reset for everyone |
| 2 | Product catalogue cache | Yes. It rebuilds from SQL within about 10 minutes |

## When memory is above 90%

1. Check which database is growing:

```
redis-cli -h shop-redis.redis.cache.windows.net -p 6380 --tls -a <key> INFO keyspace
```

2. If database 2 (product catalogue) is large, flush it:

```
redis-cli -h shop-redis.redis.cache.windows.net -p 6380 --tls -a <key> -n 2 FLUSHDB
```

Always pass `-n 2`. Without it, `FLUSHDB` runs against database 0, the sessions.

3. If database 0 is the one growing, do not flush it. Scale the cache up one tier in the Azure portal instead. Scaling takes about 20 minutes and does not lose data.

The eviction policy is `volatile-lru`: only keys with an expiry are evicted, so sessions (which have a 14-day expiry) can be evicted under extreme pressure, but carts saved without an expiry cannot.

The access key is in Key Vault `shop-kv` as `redis-primary-key`.
