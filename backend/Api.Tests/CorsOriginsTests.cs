using Api.Http;

namespace Api.Tests;

/// <summary>
/// Which browser origins a deployed API answers.
/// </summary>
///
/// <remarks>
/// The reason this is tested rather than trusted: the administration
/// console is a browser application, and an empty result here means it
/// cannot make a single call — the browser cancels each one before it is
/// sent, and the server never learns anything happened.
/// </remarks>
public class CorsOriginsTests
{
    [Fact]
    public void One_origin_is_read_as_one()
        => Assert.Equal(
            ["https://admin.example.com"],
            CorsOrigins.Parse("https://admin.example.com"));

    [Fact]
    public void Several_are_split_on_commas_and_trimmed()
        => Assert.Equal(
            ["https://admin.example.com", "https://app.example.com"],
            CorsOrigins.Parse(
                " https://admin.example.com , https://app.example.com "));

    /// <summary>
    /// CORS matching is exact. The browser sends the origin WITHOUT a
    /// trailing slash, so a policy holding one never matches — and the
    /// trailing slash is the most common way to write an origin wrong.
    /// </summary>
    [Fact]
    public void A_trailing_slash_is_removed()
        => Assert.Equal(
            ["https://admin.example.com"],
            CorsOrigins.Parse("https://admin.example.com/"));

    [Fact]
    public void The_same_origin_twice_is_one_origin()
        => Assert.Equal(
            ["https://admin.example.com"],
            CorsOrigins.Parse(
                "https://admin.example.com,HTTPS://Admin.Example.com"));

    /// <summary>
    /// A stray comma is a typo, not an origin.
    /// </summary>
    [Fact]
    public void Blanks_between_commas_are_dropped()
        => Assert.Equal(
            ["https://a.example.com", "https://b.example.com"],
            CorsOrigins.Parse(
                "https://a.example.com,,  ,https://b.example.com,"));

    /// <summary>
    /// Nothing named means NO policy, which is what the caller does with
    /// an empty array — never a wildcard.
    ///
    /// <para>`AllowAnyOrigin()` would let any page on the internet call
    /// this API using a reader's browser, with their session. A
    /// deployment that forgot to name its console should fail where
    /// somebody notices, not quietly open to everyone.</para>
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(",")]
    [InlineData(" , , ")]
    public void Nothing_named_means_no_origins(string? value)
        => Assert.Empty(CorsOrigins.Parse(value));

    /// <summary>
    /// A wildcard is not expanded into one. If somebody writes `*` it
    /// stays the literal string, which matches no browser origin — the
    /// policy then answers nobody, instead of answering everybody.
    /// </summary>
    [Fact]
    public void A_wildcard_is_not_treated_as_permission()
        => Assert.Equal(["*"], CorsOrigins.Parse("*"));
}
