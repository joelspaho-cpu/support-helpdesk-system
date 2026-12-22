namespace TicketSupportSystem.Tests;

// Every test class marked [Collection(DatabaseCollection.Name)] shares one PostgresTestDatabase,
// and xUnit runs those classes one after another, so no test empties the database under another.
[CollectionDefinition(Name)]
public class DatabaseCollection : ICollectionFixture<PostgresTestDatabase>
{
    public const string Name = "Database";
}
