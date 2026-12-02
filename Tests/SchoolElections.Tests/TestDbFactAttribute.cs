using Xunit;

namespace SchoolElections.Tests;

// Skips DB-backed integration tests cleanly when ConnectionStrings__SchoolElectionsDB is not configured.
public sealed class TestDbFactAttribute : FactAttribute
{
    public TestDbFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ConnectionStrings__SchoolElectionsDB")))
        {
            Skip = "Set ConnectionStrings__SchoolElectionsDB (pointing to a *_Test database) to run integration tests.";
        }
    }
}
