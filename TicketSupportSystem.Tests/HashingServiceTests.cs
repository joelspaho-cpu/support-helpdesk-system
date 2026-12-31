using TicketSupportSystem.Services;

namespace TicketSupportSystem.Tests;

public class HashingServiceTests
{
    private readonly HashingService _sut = new();
    [Fact]
    public void Hash_produces_different_output_for_the_same_password()
    {
         var hash1 = _sut.Hash("Test123%.*");
         var hash2 = _sut.Hash("Test123%.*");

        Assert.NotEqual(hash1, hash2);
    }
    [Fact]
    public void Verify_returns_Failed_for_a_non_base64_hash()
    {
        string passwordHash = "asdfokpg@$FA223";

        var result = _sut.Verify("Test123%.*", passwordHash);

        Assert.Equal(HashCheckResult.Failed, result);
    }
}