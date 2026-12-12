using System.ComponentModel.DataAnnotations;
using Api.Http;

namespace Api.Tests;

/// <summary>
/// The rule on <c>foods.image_url</c>.
/// </summary>
///
/// <remarks>
/// The `https` part is not a preference. The release build of the app
/// refuses cleartext — Android has blocked it since API 28, and the file
/// that permits it lives only in `src/debug/`. An `http://` photo URL
/// therefore shows nothing on a real phone, and neither side logs a word
/// about it. Catching it at the point it is typed is the only place the
/// mistake is still cheap.
/// </remarks>
public class HttpsUrlTests
{
    private sealed class Holder
    {
        [HttpsUrl]
        public string? Url { get; init; }
    }

    private static bool Ok(string? url)
    {
        var results = new List<ValidationResult>();
        var holder = new Holder { Url = url };
        return Validator.TryValidateObject(
            holder, new ValidationContext(holder), results,
            validateAllProperties: true);
    }

    [Theory]
    [InlineData("https://res.cloudinary.com/demo/image/upload/pho.jpg")]
    [InlineData("https://example.com/a.png?v=2")]
    public void An_https_url_passes(string url) => Assert.True(Ok(url));

    /// <summary>
    /// Blank is the ordinary case: 771 dishes have no photo, and a field
    /// that insisted on one would make every edit impossible until
    /// somebody found an image.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Nothing_passes(string? url) => Assert.True(Ok(url));

    [Theory]
    [InlineData("http://res.cloudinary.com/demo/image/upload/pho.jpg")]
    [InlineData("HTTP://example.com/a.png")]
    public void Cleartext_is_refused(string url) => Assert.False(Ok(url));

    [Theory]
    [InlineData("res.cloudinary.com/demo/pho.jpg")]   // no scheme
    [InlineData("/images/pho.jpg")]                   // relative
    [InlineData("ftp://example.com/a.png")]
    [InlineData("javascript:alert(1)")]
    public void Anything_that_is_not_an_absolute_https_url_is_refused(
        string url) => Assert.False(Ok(url));

    /// <summary>
    /// The message names the consequence, not the rule. "Phải là https"
    /// tells somebody what the validator wants; saying the photo will not
    /// appear on a phone tells them why they should care.
    /// </summary>
    [Fact]
    public void The_message_says_what_breaks()
    {
        var results = new List<ValidationResult>();
        var holder = new Holder { Url = "http://example.com/a.png" };
        Validator.TryValidateObject(
            holder, new ValidationContext(holder), results,
            validateAllProperties: true);

        var message = Assert.Single(results).ErrorMessage;
        Assert.Contains("https://", message);
        Assert.Contains("điện thoại", message);
    }
}
