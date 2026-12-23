using HOAManagementCompany.Infrastructure.Configuration;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Configuration;

public class AiConnectionOptionsValidatorTests
{
    private static bool IsValid(AiConnectionOptions options) => new AiConnectionOptionsValidator().Validate(options).IsValid;

    [Fact]
    public void Off_NeedsNoAddress_AndIsTheDefault()
    {
        Assert.False(new AiConnectionOptions().Enabled);
        Assert.True(IsValid(new AiConnectionOptions()));
    }

    [Theory]
    [InlineData("https://api.example.com", true)]
    [InlineData("https://api.example.com/", true)]
    [InlineData("http://localhost:5212", true)]
    [InlineData("http://api.example.com", false)]
    [InlineData("https://api.example.com/api/v1", false)]
    [InlineData("https://api.example.com?x=1", false)]
    [InlineData("api.example.com", false)]
    [InlineData("", false)]
    public void On_NeedsThePublicOrigin(string url, bool valid) =>
        Assert.Equal(valid, IsValid(new AiConnectionOptions { Enabled = true, PublicBaseUrl = url }));

    [Fact]
    public void TheResource_IsTheMcpAddress() =>
        Assert.Equal("https://api.example.com/mcp", new AiConnectionOptions { PublicBaseUrl = "https://api.example.com/" }.Resource);

    public static TheoryData<Action<AiConnectionOptions>> Bad() => new()
    {
        o => o.AccessTokenMinutes = 1, o => o.RefreshTokenDays = 0, o => o.CodeSeconds = 5, o => o.CodeSeconds = 5000,
    };

    [Theory]
    [MemberData(nameof(Bad))]
    public void OutOfRangeLifetimes_AreRefused(Action<AiConnectionOptions> change)
    {
        var options = new AiConnectionOptions();
        change(options);
        Assert.False(IsValid(options));
    }
}
