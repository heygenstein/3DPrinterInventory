using System.Net;
using PrintInventory.Scanning;
using PrintInventory.Scanning.Security;

namespace PrintInventory.Tests;

public class SecurityTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("meshcep-test-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private class FakeClock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private class FakeLan : LanAccess
    {
        public override IReadOnlyList<LocalNetwork> GetLocalNetworks() =>
            [new(IPAddress.Parse("192.168.1.47"), IPAddress.Parse("255.255.255.0"))];
    }

    private PairingService NewPairing(TimeProvider? clock = null) =>
        new(new ServerOptions { DataFolder = folder }, clock);

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("192.168.1.23", true)]
    [InlineData("::ffff:192.168.1.23", true)]
    [InlineData("192.168.2.23", false)] // other private network
    [InlineData("25.10.1.2", false)]    // Hamachi
    [InlineData("8.8.8.8", false)]
    public void Only_the_home_subnet_is_allowed(string address, bool expected) =>
        Assert.Equal(expected, new FakeLan().IsAllowedRemote(IPAddress.Parse(address)));

    [Theory]
    [InlineData("192.168.1.47", true)]
    [InlineData("localhost", true)]
    [InlineData("evil.example.com", false)]
    public void Unknown_host_names_are_refused(string host, bool expected) =>
        Assert.Equal(expected, new FakeLan().IsAllowedHost(host));

    [Fact]
    public void A_code_works_once_and_the_token_survives_a_restart()
    {
        PairingService pairing = NewPairing();
        string code = pairing.CurrentCode().Code;

        string? token = pairing.TryPair(code, "iPhone");

        Assert.NotNull(token);
        Assert.Null(pairing.TryPair(code, "second phone"));
        Assert.True(NewPairing().IsValidToken(token));
        Assert.DoesNotContain(token, File.ReadAllText(Path.Combine(folder, "devices.json")));
    }

    [Fact]
    public void Five_wrong_guesses_throw_the_code_away()
    {
        PairingService pairing = NewPairing();
        string code = pairing.CurrentCode().Code;
        for (int i = 0; i < 5; i++)
        {
            Assert.Null(pairing.TryPair("wrong", null));
        }
        Assert.Null(pairing.TryPair(code, null));
    }

    [Fact]
    public void An_expired_code_does_not_work()
    {
        var clock = new FakeClock();
        PairingService pairing = NewPairing(clock);
        string code = pairing.CurrentCode().Code;

        clock.Now += TimeSpan.FromMinutes(11);

        Assert.Null(pairing.TryPair(code, null));
    }

    [Fact]
    public void A_removed_device_loses_access()
    {
        PairingService pairing = NewPairing();
        string token = pairing.TryPair(pairing.CurrentCode().Code, null)!;

        pairing.Remove(pairing.Devices()[0].Id);

        Assert.False(pairing.IsValidToken(token));
    }
}
