using System.Security.Cryptography;
using System.Text;

namespace Api.Assistant;

/// <summary>
/// The id a rating gets when it comes from a request that can be retried.
/// </summary>
///
/// <remarks>
/// <para>Derived from the user and the request, so the same request always
/// asks for the same primary key and MySQL refuses the second row itself.
/// That holds across instances and restarts, and needs no table of request
/// keys.</para>
///
/// <para><b>It does not stop someone changing their mind.</b> A new
/// sentence is a new <c>requestId</c>, hence a new row, which is what
/// §7.8.1 wants: taste changes, and both answers are kept.</para>
///
/// <para>The user id is in the hash so that one account cannot collide with,
/// or probe for, another account's requests.</para>
/// </remarks>
public static class AssistantIds
{
    public static string Rating(string uid, string requestId)
    {
        var hash = SHA256.HashData(
            Encoding.UTF8.GetBytes($"assistant-rating:{uid}:{requestId}"));
        return new Guid(hash.AsSpan(0, 16)).ToString();
    }
}
