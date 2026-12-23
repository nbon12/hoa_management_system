using System.Net;
using System.Net.Sockets;
using HOAManagementCompany.Features.AiConnections;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.AiConnections;

/// <summary>FR-005: a stranger chooses the metadata address, so the fetch must stay on the public internet.</summary>
public class OAuthClientsTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("100.64.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("192.0.2.1")]
    [InlineData("198.18.0.1")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::1")]
    [InlineData("::")]
    [InlineData("fe80::1")]
    [InlineData("fd00:ec2::254")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("::ffff:169.254.169.254")]
    [InlineData("64:ff9b::a00:1")]
    [InlineData("2002:a00:1::")]
    [InlineData("2001:db8::1")]
    public void InternalAddresses_AreNotPublic(string address) => Assert.False(OAuthClients.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("172.32.0.1")]
    [InlineData("100.128.0.1")]
    [InlineData("::ffff:8.8.8.8")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("2001:4860:4860::8888")]
    public void InternetAddresses_ArePublic(string address) => Assert.True(OAuthClients.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("https://localhost/client.json")]
    [InlineData("https://127.0.0.1/client.json")]
    public async Task TheRealFetch_NeverConnectsToThisMachine(string url)
    {
        using var client = new HttpClient(OAuthClients.CreateHandler());

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(url));

        Assert.Contains("no public address", ex.ToString());
    }

    [Fact]
    public async Task ADeadAddress_IsSkippedForTheNextOne()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var dead = IPAddress.Parse("127.0.0.2"); // nothing listens there

        await using var stream = await OAuthClients.DialAsync([dead, IPAddress.Loopback], port, CancellationToken.None);

        Assert.True(stream.CanWrite);
        await Assert.ThrowsAsync<SocketException>(() => OAuthClients.DialAsync([dead], port, CancellationToken.None));
    }

    [Theory]
    [InlineData("https://a.example/cb", true)]
    [InlineData("http://localhost:1/cb", true)]
    [InlineData("http://[::1]/cb", true)]
    [InlineData("http://a.example/cb", false)]
    [InlineData("custom:/cb", false)]
    [InlineData("https://a.example/cb#f", false)]
    [InlineData("http://a.example\uFF0Fx/cb", false)]
    [InlineData("https://a.example\uFF0Fx/cb", false)]
    [InlineData("/cb", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ReturnAddresses_AreHttpsOrThisComputer(string? value, bool allowed) => Assert.Equal(allowed, OAuthClients.IsAllowedRedirect(value));
}
