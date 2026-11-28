using Xunit;

// Every test class starts its own application instance with its own database and connection pool.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
