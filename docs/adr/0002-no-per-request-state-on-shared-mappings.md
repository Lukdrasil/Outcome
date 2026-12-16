# No per-request state on a shared error mapping

An error mapping serves every request of its endpoint, and the application's mapping serves every endpoint without rules of its own, so it is shared across threads. Each answer looks up the rules of its error types once and passes them along; the mapping keeps only its rules, built once per error type. A "last error type" cache on the mapping was tried and removed: it was faster on one thread but each miss wrote to the shared object, and with three or more error types in flight on several threads an answer took several times longer.
