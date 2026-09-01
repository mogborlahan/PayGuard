using Xunit;

// Web.Tests share a single WebApplicationFactory (CustomWebApplicationFactory) across
// all integration test classes, and several service/expiry tests spin up their own
// background workers. xUnit's default cross-class parallel execution makes the shared
// factory serve many concurrent HTTP requests (intermittent request-timeout ⅐-service
// 503 from ExceptionHandlingMiddleware) and starves background-service poll windows,
// producing deterministic-ish flakes in the full-solution pre-push gate. Running the
// assembly's test collections serially keeps the pre-push `dotnet test PayGuard.slnx`
// green while preserving full regression coverage.
[assembly: CollectionBehavior(DisableTestParallelization = true)]