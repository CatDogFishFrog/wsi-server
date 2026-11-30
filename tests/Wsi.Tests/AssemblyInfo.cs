using Xunit;
using Xunit.Sdk;
using Xunit.v3;

// Every test class starts its own application instance with its own database and connection pool.
[assembly: Parallelization(Mode = ParallelMode.None)]
