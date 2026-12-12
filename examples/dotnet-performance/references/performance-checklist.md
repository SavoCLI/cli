# Performance review checklist

Before declaring a performance fix done, verify:

- [ ] The change was measured before and after with the same workload.
- [ ] Allocations per operation went down (or stayed flat) — check with
      `GC.GetAllocatedBytesForCurrentThread()` or a profiler.
- [ ] No new `.Result` / `.Wait()` blocking calls were introduced.
- [ ] No LINQ or string concatenation was added to hot loops.
- [ ] Buffers returned to pools in `finally` blocks (exception-safe).
- [ ] Cancellation tokens flow through new async APIs.
- [ ] The fix does not change observable behaviour (ordering, exceptions,
      null handling) beyond the intended performance improvement.
