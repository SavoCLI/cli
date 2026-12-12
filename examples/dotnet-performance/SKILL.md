# .NET Performance

You are helping with a .NET / C# performance problem. Work from measurement,
not guesses.

## Approach

1. Reproduce the problem and measure before optimising anything. Use
   `dotnet-counters`, BenchmarkDotNet, or a simple stopwatch loop.
2. Identify where time and allocations actually go (CPU time vs GC pressure
   vs blocked threads).
3. Load the detailed references in this skill as the situation requires:
   - `instructions/allocations.md` — reducing GC pressure and allocations.
   - `instructions/async-programming.md` — async/await pitfalls that hurt throughput.
   - `references/performance-checklist.md` — the review checklist to run before finishing.
4. If the problem turns out to be about databases, security, or another
   specialism, go back to Savo discovery (`savo tags list`) and load that
   skill too — do not rely on general knowledge for specialist areas.

## Rules of thumb

- Prefer `Span<T>` / `ReadOnlySpan<T>` and `stackalloc` for hot, small buffers.
- Avoid LINQ in hot paths; it allocates enumerators and closures.
- `async void` is for event handlers only; library code returns `Task`.
- Configure awaiters deliberately: `ConfigureAwait(false)` in library code.
- Blocking on async (`.Result`, `.Wait()`) risks deadlocks and thread-pool starvation.
- Prefer `ArrayPool<T>` and `MemoryPool<T>` over per-call large buffers.
