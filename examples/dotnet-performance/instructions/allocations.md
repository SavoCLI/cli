# Reducing allocations

Allocation patterns that show up constantly in .NET codebases:

- **String building in loops** — use `StringBuilder`, or interpolation into a
  single call. String concatenation in a loop creates a new string per iteration.
- **LINQ chains** — each operator allocates an iterator object. In hot paths,
  write plain `for` loops.
- **Closures** — capturing variables in lambdas allocates a display class.
  Hoist handlers to static methods where possible.
- **Boxing** — passing value types to `object` parameters, or non-generic
  collections, boxes on the heap.
- **Regex** — construct once and reuse; consider source-generated regexes
  (`[GeneratedRegex]`) for hot paths.
- **Large temporary arrays** — rent from `ArrayPool<T>.Shared` and return them.

Measure with `GC.GetAllocatedBytesForCurrentThread()` around the suspect code,
or capture a trace with `dotnet-trace`.
