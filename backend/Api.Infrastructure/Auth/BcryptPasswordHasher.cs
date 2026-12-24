namespace Api.Auth;

/// <inheritdoc cref="IPasswordHasher"/>
public sealed class BcryptPasswordHasher : IPasswordHasher
{
    public string Hash(string password)
        => BCrypt.Net.BCrypt.HashPassword(password);

    public bool Verify(string password, string hash)
        => BCrypt.Net.BCrypt.Verify(password, hash);

    /// <summary>
    /// The BCrypt hash of a password nobody knows. The particular value does
    /// not matter — it only has to be a valid BCrypt hash so that
    /// <c>Verify</c> performs the full number of rounds, which is what makes
    /// "no such email" take as long as "wrong password".
    /// </summary>
    public string DummyHash { get; } =
        "$2a$11$N9qo8uLOickgx2ZMRZoMye"
        + "IjZAgcfl7p92ldGxad68LJZdL17lhWy";
}
