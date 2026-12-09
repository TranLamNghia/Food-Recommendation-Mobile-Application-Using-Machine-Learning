namespace Api.Http;

/// <summary>
/// Where the server should listen, when a hosting platform is the one
/// deciding.
/// </summary>
///
/// <remarks>
/// <para>Pulled out of <c>Program.cs</c> so it can be tested. The rule has
/// four branches and a silent failure mode, which is more than belongs in
/// a top-level statement nothing can reach.</para>
///
/// <para>The failure it exists to prevent: a platform assigns a port,
/// announces it in <c>PORT</c>, and routes traffic there. A service that
/// ignores the variable starts on its own default and listens where nobody
/// is calling. The log says the application started. Every request times
/// out. It reads as a network fault and is not one.</para>
/// </remarks>
public static class ListenAddress
{
    /// <summary>
    /// The URL to listen on, or <c>null</c> to leave the host's own
    /// default alone.
    /// </summary>
    ///
    /// <param name="port">
    /// The platform's <c>PORT</c> variable, as it was read -- possibly
    /// absent, blank, or something that is not a number at all.
    /// </param>
    /// <param name="urlsAlreadySet">
    /// Whether <c>--urls</c> or <c>ASPNETCORE_URLS</c> said something
    /// first. Both win: they are what a person typed, and this is only
    /// meant to answer the case where nobody did.
    /// </param>
    public static string? Resolve(string? port, bool urlsAlreadySet)
    {
        if (urlsAlreadySet)
        {
            return null;
        }

        // A value that is not a usable port is IGNORED rather than
        // believed. A typo in a platform's settings page should not take
        // the service down, and `http://0.0.0.0:0` would bind an arbitrary
        // port -- the one failure worse than not starting, because it
        // starts and serves nothing.
        if (!int.TryParse(port, out var number) || number is <= 0 or > 65535)
        {
            return null;
        }

        // `0.0.0.0`, never `localhost`: inside a container `localhost` is
        // the container, and the proxy in front of it is somewhere else.
        return $"http://0.0.0.0:{number}";
    }
}
