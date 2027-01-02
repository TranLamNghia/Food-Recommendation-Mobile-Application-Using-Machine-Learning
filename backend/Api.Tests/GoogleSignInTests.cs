using Api.Abstractions;
using Api.Auth;
using Api.Entities;
using Api.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Api.Tests;

/// <summary>§7.1.8 and §7.1.9, with Google and the database replaced.</summary>
public class GoogleSignInTests
{
    private static readonly GoogleAccount Nghia = new(
        "sub-1", "Nghia@Gmail.com", true, "Trần Lâm Nghĩa", "https://p/1");

    private sealed class Google(
        GoogleOutcome outcome, GoogleAccount? who) : IGoogleIdentity
    {
        public Task<(GoogleOutcome, GoogleAccount?)> VerifyAsync(
            string idToken, CancellationToken ct)
            => Task.FromResult((outcome, who));
    }

    /// <summary>Both the table and the save, so a race can be staged.</summary>
    private sealed class Store : IUserRepository, IUnitOfWork
    {
        public readonly List<Users> Rows = [];
        private readonly List<Users> _pending = [];

        /// <summary>Written by "someone else" just before the save.</summary>
        public Users? Rival;

        public int Saves;

        public Task<Users?> FindByEmailAsync(string email, CancellationToken ct)
            => Task.FromResult(Rows.Find(u => u.Email == email));
        public Task<Users?> FindAsync(string id, CancellationToken ct)
            => Task.FromResult(Rows.Find(u => u.Id == id));
        public Task<Users?> FindByGoogleAsync(string s, CancellationToken ct)
            => Task.FromResult(Rows.Find(u => u.GoogleSub == s));
        public Task<bool> EmailTakenAsync(string email, CancellationToken ct)
            => Task.FromResult(Rows.Exists(u => u.Email == email));
        public void Add(Users user) => _pending.Add(user);
        public Task<MeResponse?> MeAsync(string id, CancellationToken ct)
            => throw new NotSupportedException();

        public Task<int> SaveChangesAsync(CancellationToken ct = default)
        {
            if (Rival is { } rival)
            {
                Rival = null;
                Rows.Add(rival);
                throw new WriteConflictException(new Exception("duplicate"));
            }
            Saves++;
            Rows.AddRange(_pending);
            _pending.Clear();
            return Task.FromResult(1);
        }

        public void Forget(object entity) => _pending.Remove((Users)entity);
        public void DiscardPendingChanges() => _pending.Clear();
        public Task ReloadAsync(object entity, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(
            CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Tokens : ITokenIssuer
    {
        public readonly List<string> IssuedTo = [];

        public Task<TokenPair> IssueAsync(Users user, bool onboarded)
        {
            IssuedTo.Add(user.Id);
            return Task.FromResult(new TokenPair("A", "R", 3600));
        }

        public Task<TokenPair?> RotateAsync(Users u, bool o, string id)
            => throw new NotSupportedException();
        public Task<(RefreshOutcome, RefreshTokens?)> InspectAsync(string t)
            => throw new NotSupportedException();
        public Task RevokeFamilyAsync(string id)
            => throw new NotSupportedException();
        public Task RevokeAllAsync(string id)
            => throw new NotSupportedException();
    }

    private readonly Store _store = new();
    private readonly Tokens _tokens = new();

    private Task<UseCaseResult<AuthResponse>> SignIn(
        GoogleAccount? who, GoogleOutcome outcome = GoogleOutcome.Valid)
        => new SignInWithGoogle(
                new Google(outcome, who), _store, _store,
                new BcryptPasswordHasher(), _tokens)
            .HandleAsync(new GoogleSignInRequest { IdToken = "t" }, default);

    private static Users Row(string id, string email, string? sub = null)
        => new()
        {
            Id = id, Email = email, GoogleSub = sub, IsActive = true,
            Role = "user", DisplayName = "x",
        };

    private void Refused(
        UseCaseResult<AuthResponse> result, int status, string code)
    {
        Assert.Equal(status, result.Error?.Status);
        Assert.Equal(code, result.Error?.Code);
        Assert.Empty(_tokens.IssuedTo);
    }

    [Fact]
    public async Task The_first_time_creates_an_ordinary_account()
    {
        var result = await SignIn(Nghia);

        Assert.Null(result.Error);
        var row = Assert.Single(_store.Rows);
        Assert.Equal("nghia@gmail.com", row.Email);
        Assert.Equal("sub-1", row.GoogleSub);
        Assert.Equal("user", row.Role);
        Assert.Equal("Trần Lâm Nghĩa", row.DisplayName);
        // A real hash, so a password attempt is wrong rather than a crash.
        Assert.False(new BcryptPasswordHasher().Verify("", row.PasswordHash));
        Assert.Equal([row.Id], _tokens.IssuedTo);
    }

    [Fact]
    public async Task The_next_time_finds_it_even_under_a_new_address()
    {
        await SignIn(Nghia);
        await SignIn(Nghia with { Email = "khac@gmail.com" });

        var row = Assert.Single(_store.Rows);
        Assert.Equal([row.Id, row.Id], _tokens.IssuedTo);
    }

    [Fact]
    public async Task A_password_account_is_never_joined()
    {
        _store.Rows.Add(Row("p", "nghia@gmail.com"));

        Refused(await SignIn(Nghia), 409, ErrorCode.EmailAlreadyExists);
        Assert.Null(Assert.Single(_store.Rows).GoogleSub);
    }

    // ── §7.1.9 ───────────────────────────────────────────────────────────

    private const string Password = "matkhau123";

    private Task<UseCaseResult<AuthResponse>> Link(
        GoogleAccount? who, string password = Password,
        GoogleOutcome outcome = GoogleOutcome.Valid)
        => new SignInWithGoogle(
                new Google(outcome, who), _store, _store,
                new BcryptPasswordHasher(), _tokens)
            .LinkAsync(
                new LinkGoogleRequest { IdToken = "t", Password = password },
                default);

    private Users Registered(string? sub = null)
    {
        var row = Row("p", "nghia@gmail.com", sub);
        row.PasswordHash = new BcryptPasswordHasher().Hash(Password);
        _store.Rows.Add(row);
        return row;
    }

    [Fact]
    public async Task The_right_password_links_and_both_ways_then_open_it()
    {
        var row = Registered();
        var hash = row.PasswordHash;

        Assert.Null((await Link(Nghia)).Error);
        Assert.Equal("sub-1", row.GoogleSub);
        Assert.Equal(hash, row.PasswordHash);
        Assert.Equal(1, _store.Saves);

        Assert.Null((await SignIn(Nghia)).Error);
        Assert.Null((await new SignIn(
                _store, new BcryptPasswordHasher(), _tokens)
            .HandleAsync(
                new LoginRequest { Email = row.Email, Password = Password },
                default)).Error);
        Assert.Equal(["p", "p", "p"], _tokens.IssuedTo);
        Assert.Single(_store.Rows);
    }

    [Fact]
    public async Task A_wrong_password_links_nothing()
    {
        var row = Registered();

        Refused(
            await Link(Nghia, "saimatkhau1"),
            401, ErrorCode.InvalidCredentials);
        Assert.Null(row.GoogleSub);
        Assert.Equal(0, _store.Saves);
    }

    [Fact]
    public async Task The_password_opens_only_the_account_Google_vouches_for()
    {
        var row = Registered();

        Refused(
            await Link(Nghia with { Email = "khac@gmail.com" }),
            401, ErrorCode.InvalidCredentials);
        Assert.Null(row.GoogleSub);
    }

    [Theory]
    [InlineData(GoogleOutcome.Valid, false, 401, ErrorCode.TokenInvalid)]
    [InlineData(GoogleOutcome.Invalid, true, 401, ErrorCode.TokenInvalid)]
    [InlineData(
        GoogleOutcome.Unavailable, true, 503, ErrorCode.GoogleUnavailable)]
    public async Task The_password_alone_links_nothing(
        GoogleOutcome outcome, bool verified, int status, string code)
    {
        var row = Registered();

        Refused(
            await Link(
                Nghia with { EmailVerified = verified }, outcome: outcome),
            status, code);
        Assert.Null(row.GoogleSub);
    }

    [Fact]
    public async Task Another_Google_account_is_not_replaced()
    {
        var row = Registered(sub: "sub-cu");

        Refused(await Link(Nghia), 409, ErrorCode.EmailAlreadyExists);
        Assert.Equal("sub-cu", row.GoogleSub);
    }

    [Fact]
    public async Task A_locked_account_is_not_linked()
    {
        var row = Registered();
        row.IsActive = false;

        Refused(await Link(Nghia), 403, ErrorCode.AccountDisabled);
        Assert.Null(row.GoogleSub);
    }

    [Fact]
    public async Task Linking_twice_logs_in_again()
    {
        Registered();
        await Link(Nghia);

        Assert.Null((await Link(Nghia)).Error);
        Assert.Equal(1, _store.Saves);
    }

    [Fact]
    public async Task An_unverified_address_is_refused()
        => Refused(
            await SignIn(Nghia with { EmailVerified = false }),
            401, ErrorCode.TokenInvalid);

    [Theory]
    [InlineData(GoogleOutcome.Invalid, 401, ErrorCode.TokenInvalid)]
    [InlineData(GoogleOutcome.Unavailable, 503, ErrorCode.GoogleUnavailable)]
    public async Task A_token_that_did_not_check_out_lets_nobody_in(
        GoogleOutcome outcome, int status, string code)
    {
        Refused(await SignIn(null, outcome), status, code);
        Assert.Empty(_store.Rows);
    }

    [Fact]
    public async Task A_disabled_account_stays_out()
    {
        var row = Row("g", "nghia@gmail.com", "sub-1");
        row.IsActive = false;
        _store.Rows.Add(row);

        Refused(await SignIn(Nghia), 403, ErrorCode.AccountDisabled);
    }

    [Fact]
    public async Task Two_first_sign_ins_at_once_share_one_account()
    {
        _store.Rival = Row("winner", "nghia@gmail.com", "sub-1");

        Assert.Null((await SignIn(Nghia)).Error);
        Assert.Equal(["winner"], _tokens.IssuedTo);
        Assert.Single(_store.Rows);
    }

    [Fact]
    public async Task Losing_to_a_registration_is_a_conflict()
    {
        _store.Rival = Row("winner", "nghia@gmail.com");

        Refused(await SignIn(Nghia), 409, ErrorCode.EmailAlreadyExists);
    }

    [Theory]
    [InlineData("  An ", "x@y.vn", "An")]
    [InlineData(null, "nghia@y.vn", "nghia")]
    [InlineData("A", "nghia@y.vn", "nghia")]
    [InlineData("", "n@y.vn", "Người dùng")]
    public void The_name_fits_what_registration_allows(
        string? name, string email, string expected)
        => Assert.Equal(expected, SignInWithGoogle.NameFor(name, email));

    [Fact]
    public async Task Without_a_client_id_nothing_is_accepted()
    {
        var options = GoogleSignInOptions.FromConfiguration(
            new ConfigurationBuilder().Build());
        var (outcome, who) = await new GoogleIdentity(
                options, NullLogger<GoogleIdentity>.Instance)
            .VerifyAsync("a.b.c", default);

        Assert.Equal(GoogleOutcome.Unavailable, outcome);
        Assert.Null(who);
    }

    [Theory]
    [InlineData("rubbish")]
    [InlineData("a.b.c")]
    [InlineData("e30.e30.AAAA")]
    public async Task A_malformed_token_is_refused_not_thrown(string token)
    {
        var (outcome, _) = await new GoogleIdentity(
                new GoogleSignInOptions("client"),
                NullLogger<GoogleIdentity>.Instance)
            .VerifyAsync(token, default);

        Assert.Equal(GoogleOutcome.Invalid, outcome);
    }
}
