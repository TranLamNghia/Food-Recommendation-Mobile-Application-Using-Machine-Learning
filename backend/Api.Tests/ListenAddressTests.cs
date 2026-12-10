using Api.Http;

namespace Api.Tests;

/// <summary>
/// The port a hosting platform assigns.
/// </summary>
///
/// <remarks>
/// Worth a test file of its own because the failure is invisible: ignore
/// `PORT` and the service starts, logs that it started, and listens where
/// nothing is calling. Nothing in the suite would notice, and on the day
/// it happens it reads as a networking problem.
/// </remarks>
public class ListenAddressTests
{
    [Fact]
    public void The_platform_s_port_is_used_when_nobody_said_otherwise()
        => Assert.Equal(
            "http://0.0.0.0:8080",
            ListenAddress.Resolve("8080", urlsAlreadySet: false));

    /// <summary>
    /// `0.0.0.0`, not `localhost`. Inside a container `localhost` is the
    /// container itself, and the proxy forwarding traffic is outside it —
    /// binding the loopback there serves nobody.
    /// </summary>
    [Fact]
    public void It_binds_every_interface_and_not_the_loopback()
    {
        var url = ListenAddress.Resolve("3000", urlsAlreadySet: false);
        Assert.StartsWith("http://0.0.0.0:", url);
        Assert.DoesNotContain("localhost", url);
        Assert.DoesNotContain("127.0.0.1", url);
    }

    /// <summary>
    /// `--urls` and `ASPNETCORE_URLS` win: they are what a person typed,
    /// and this rule only answers the case where nobody did. On this
    /// machine the backend is started with `--urls`, and `PORT` quietly
    /// overriding it would move the server out from under every tool that
    /// expects it on a known port.
    /// </summary>
    [Fact]
    public void An_explicit_url_wins_over_the_platform()
        => Assert.Null(ListenAddress.Resolve("8080", urlsAlreadySet: true));

    /// <summary>
    /// Nothing set at all: leave the host's own default alone rather than
    /// invent an address.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void No_port_means_no_opinion(string? port)
        => Assert.Null(ListenAddress.Resolve(port, urlsAlreadySet: false));

    /// <summary>
    /// A value that is not a usable port is ignored rather than believed.
    ///
    /// <para>`0` is the one that matters: `http://0.0.0.0:0` does not
    /// fail, it binds an ARBITRARY free port — so the service starts,
    /// reports success, and serves nobody. A typo in a platform's settings
    /// page should not be able to do that.</para>
    /// </summary>
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("65536")]
    [InlineData("8080x")]
    [InlineData("eight thousand")]
    public void A_nonsense_port_is_ignored(string port)
        => Assert.Null(ListenAddress.Resolve(port, urlsAlreadySet: false));
}
