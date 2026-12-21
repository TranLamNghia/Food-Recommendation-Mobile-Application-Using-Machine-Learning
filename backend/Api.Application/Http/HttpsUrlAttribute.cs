using System.ComponentModel.DataAnnotations;

namespace Api.Http;

/// <summary>
/// An absolute <c>https://</c> URL, or nothing at all.
/// </summary>
///
/// <remarks>
/// <para>Written for <c>foods.image_url</c>, and the <c>https</c> part is
/// the point rather than a preference. The release build of the app
/// refuses cleartext outright — Android has blocked it since API 28, and
/// the file that permits it lives only in <c>src/debug/</c>. A dish whose
/// photo is an <c>http://</c> URL therefore shows no photo on a real
/// phone, with nothing in the logs of either side to say why.</para>
///
/// <para>Blank passes. A dish without a photo is the ordinary case — 771
/// of them have none — and <c>[Required]</c> is how a field says
/// otherwise.</para>
///
/// <para>What is NOT checked: whether anything is actually there. A URL
/// that parses can still 404, and finding out would mean fetching it,
/// which turns saving a dish into a request to someone else's server.</para>
/// </remarks>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
public sealed class HttpsUrlAttribute : ValidationAttribute
{
    public override bool IsValid(object? value)
    {
        if (value is not string text || string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri))
        {
            ErrorMessage = "Địa chỉ ảnh không hợp lệ";
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttps)
        {
            ErrorMessage =
                "Địa chỉ ảnh phải bắt đầu bằng https:// — bản phát hành của "
                + "app chặn http, nên ảnh sẽ không hiện trên điện thoại";
            return false;
        }

        return true;
    }
}
