# Async programming pitfalls

- **`.Result` / `.Wait()` / `GetAwaiter().GetResult()`** on async methods can
  deadlock when a synchronisation context exists, and always risk thread-pool
  starvation. Make the caller async instead.
- **`async void`** — exceptions disappear into the synchronisation context and
  are effectively unobservable. Only event handlers may be `async void`.
- **Fire-and-forget without observation** — discarded tasks swallow exceptions.
  At minimum, attach a continuation that logs faults.
- **Sequential awaits that could be concurrent** — independent operations
  should be started together and awaited with `Task.WhenAll`.
- **ConfigureAwait(false)** in library code so continuations don't bounce back
  to a captured context.
- **Cancellation** — accept a `CancellationToken`, pass it through every await,
  and honour it in loops. Check `token.ThrowIfCancellationRequested()` in
  CPU-bound sections.
- **Do not block async code with `Thread.Sleep`** — use `Task.Delay`.
