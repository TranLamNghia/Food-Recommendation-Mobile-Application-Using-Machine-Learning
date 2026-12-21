namespace Api.Auth;

/// <summary>
/// Whether an account may still make requests.
/// </summary>
///
/// <remarks>
/// <para>Read on EVERY authenticated request by the filter that enforces
/// §7.1's account lock, which is why it asks for one column rather than the
/// row. The <c>bool?</c> distinguishes three states: no row at all
/// (<c>null</c> — the token's signature is valid but the account was
/// deleted), a row that is disabled (<c>false</c>), and normal
/// (<c>true</c>).</para>
/// </remarks>
public interface IAccountStatusReader
{
    Task<bool?> IsActiveAsync(string userId, CancellationToken ct = default);
}
