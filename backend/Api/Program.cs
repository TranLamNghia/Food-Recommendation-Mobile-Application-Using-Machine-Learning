using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Api.Abstractions;
using Api.Admin;
using Api.Assistant;
using Api.Catalogue;
using Api.Diary;
using Api.Feedback;
using Api.Onboarding;
using Api.Planning;
using Api.Progress;
using Api.Profile;
using Api.Auth;
using Api.Data;
using Api.Http;
using Api.Ml;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MySqlConnector;

var builder = WebApplication.CreateBuilder(args);

// ── The port ────────────────────────────────────────────────────────────
//
// A hosting platform picks the port and announces it in `PORT`. The rule
// itself is in `ListenAddress`, where a test can reach it.
var listenOn = ListenAddress.Resolve(
    Environment.GetEnvironmentVariable("PORT"),
    urlsAlreadySet:
        !string.IsNullOrWhiteSpace(builder.Configuration["urls"])
        || !string.IsNullOrWhiteSpace(
            Environment.GetEnvironmentVariable("ASPNETCORE_URLS")));
if (listenOn is not null)
{
    builder.WebHost.UseUrls(listenOn);
}

// ── Configuration ───────────────────────────────────────────────────────
//
// The connection string and the JWT signing key are read from environment
// variables, NOT from appsettings.json: this repository is public, and the
// project's `db/.env` already keeps MYSQL_USER / MYSQL_PASSWORD that way. A
// signing key sitting in a committed file means anyone who can read the
// repository can sign valid tokens.
//
// Note on language: every `Message` written into an `ApiError` below stays in
// Vietnamese. Those are the `error.message` of specification §2.5, which end
// users read; `error.code` is the stable string the frontend branches on.
// Startup exceptions and log lines are developer-facing, so they are in
// English.
var jwt = new JwtOptions();
builder.Configuration.GetSection(JwtOptions.Section).Bind(jwt);
jwt.SigningKey = builder.Configuration["Jwt:SigningKey"]
    ?? Environment.GetEnvironmentVariable("JWT_SIGNING_KEY")
    ?? string.Empty;

var connection = NormalizeConnectionString(
    builder.Configuration.GetConnectionString("MySql")
    ?? Environment.GetEnvironmentVariable("MYSQL_CONNECTION")
    ?? BuildConnectionFromEnv());

// Stop right at startup rather than waiting for the first call. Running
// without a signing key would have the server issue tokens signed with the
// empty string, and that looks perfectly normal until somebody tries it.
if (jwt.SigningKey.Length < 32)
{
    throw new InvalidOperationException(
        "The JWT signing key is missing, or shorter than 32 characters. Set "
        + "the JWT_SIGNING_KEY environment variable (HMAC-SHA256 needs at "
        + "least 256 bits). To generate one: openssl rand -base64 48");
}

builder.Services.AddSingleton(jwt);
builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseMySql(connection, ServerVersion.AutoDetect(connection)));
builder.Services.AddScoped<TokenService>();

// ── Gốc lắp ráp ────────────────────────────────────────────────────────
//
// Mỗi dòng dưới đây nối một CỔNG mà `Api.Application` khai báo với BỘ CÀI
// ĐẶT nằm trong `Api.Infrastructure`. Đây là chỗ duy nhất trong chương
// trình được phép biết cả hai tên — mọi nơi khác chỉ thấy interface.
//
// Scoped, không phải Singleton: một bản cho mỗi request, cùng vòng đời với
// `AppDbContext`. Nếu khác vòng đời thì use case và repository sẽ ghi vào
// hai change tracker khác nhau, và thứ tự ghi mà `IUnitOfWork` sinh ra để
// bảo vệ sẽ mất.
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();

// Lát cắt Catalogue — §7.5
builder.Services.AddScoped<IFoodCatalogueReader, FoodCatalogueReader>();
builder.Services.AddScoped<IFoodRepository, FoodRepository>();
builder.Services.AddScoped<SearchFoods>();
builder.Services.AddScoped<GetFoodDetail>();
builder.Services.AddScoped<CreateOwnFood>();
builder.Services.AddScoped<SetFoodMark>();

// Lát cắt Feedback — §7.8
builder.Services.AddScoped<IFeedbackReader, FeedbackReader>();
builder.Services.AddScoped<IFeedbackRepository, FeedbackRepository>();
builder.Services.AddScoped<RateFood>();
builder.Services.AddScoped<ListMyRatings>();

// Lát cắt Profile — §7.2
builder.Services.AddScoped<IProfileRepository, ProfileRepository>();
builder.Services.AddScoped<GetProfile>();
builder.Services.AddScoped<UpsertProfile>();
builder.Services.AddScoped<GetNutritionTargets>();
builder.Services.AddScoped<GetMyConditions>();
builder.Services.AddScoped<ReplaceMyConditions>();

// Lát cắt Progress — §7.9, §7.10
builder.Services.AddScoped<IWeightLogRepository, WeightLogRepository>();
builder.Services.AddScoped<IProgressReader, ProgressReader>();
builder.Services.AddScoped<LogWeight>();
builder.Services.AddScoped<GetProgressReport>();

// Tra cứu dùng chung — §7.3, và bộ lọc onboarding — §7.4
builder.Services.AddScoped<ILookupReader, LookupReader>();
builder.Services.AddScoped<CountCandidates>();

// Lát cắt Diary — §7.7
builder.Services.AddScoped<IDiaryRepository, DiaryRepository>();
builder.Services.AddScoped<IDiaryViewReader, DiaryViewReader>();
builder.Services.AddScoped<IDiarySummaryReader, DiarySummaryReader>();
builder.Services.AddScoped<ListDiary>();
builder.Services.AddScoped<AddDiaryEntry>();
builder.Services.AddScoped<UpdateDiaryEntry>();
builder.Services.AddScoped<DeleteDiaryEntry>();
builder.Services.AddScoped<GetDiarySummary>();

// Lát cắt Admin — §7.11
builder.Services.AddScoped<IAdminStatsReader, AdminStatsReader>();
builder.Services.AddScoped<IAdminUserRepository, AdminUserRepository>();
builder.Services.AddScoped<ISessionRevoker>(sp => sp.GetRequiredService<TokenService>());
builder.Services.AddScoped<ListAccounts>();
builder.Services.AddScoped<SetAccountActive>();
builder.Services.AddScoped<IAdminConditionRepository, AdminConditionRepository>();
builder.Services.AddScoped<ListConditionRules>();
builder.Services.AddScoped<SaveConditionRule>();
builder.Services.AddScoped<IAdminFoodRepository, AdminFoodRepository>();
builder.Services.AddScoped<ListCatalogue>();
builder.Services.AddScoped<AddCatalogueFood>();
builder.Services.AddScoped<EditCatalogueFood>();

// Lát cắt Auth — §7.1
builder.Services.AddScoped<ITokenIssuer>(sp => sp.GetRequiredService<TokenService>());
builder.Services.AddSingleton<IPasswordHasher, BcryptPasswordHasher>();
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IAccountStatusReader, AccountStatusReader>();
builder.Services.AddScoped<IPasswordResetRepository, PasswordResetRepository>();
builder.Services.AddScoped<IResetCodeChannel, ResetCodeChannel>();
builder.Services.AddScoped<RegisterAccount>();
builder.Services.AddScoped<SignIn>();
builder.Services.AddSingleton(
    GoogleSignInOptions.FromConfiguration(builder.Configuration));
builder.Services.AddSingleton<IGoogleIdentity, GoogleIdentity>();
builder.Services.AddScoped<SignInWithGoogle>();
builder.Services.AddScoped<RefreshSession>();
builder.Services.AddScoped<GetMyAccount>();
builder.Services.AddScoped<RenameAccount>();
builder.Services.AddScoped<RequestResetCode>();
builder.Services.AddScoped<ResetPassword>();
builder.Services.AddScoped<ChangePassword>();

// Lát cắt Onboarding/Survey — §7.4.2, §7.4.3
builder.Services.AddScoped<ISurveyReader, SurveyReader>();
builder.Services.AddScoped<ISurveyRepository, SurveyRepository>();
builder.Services.AddScoped<GetSurveyDeck>();
builder.Services.AddScoped<SubmitSurvey>();

// Lát cắt Planning — §7.6
builder.Services.AddScoped<IMealPlanRepository, MealPlanRepository>();
builder.Services.AddScoped<PlanBuilder>();
builder.Services.AddScoped<GetPlanByDate>();
builder.Services.AddScoped<GetPlanById>();
builder.Services.AddScoped<GeneratePlan>();
builder.Services.AddScoped<RegenerateMeal>();
builder.Services.AddScoped<ListAlternatives>();
builder.Services.AddScoped<ReplacePlanItem>();
builder.Services.AddScoped<SetPlanItemStatus>();

// ── Commands in plain Vietnamese — specification §7.12 ──────────────────
//
// Which model, and whose project pays, is `AssistantOptions` and nowhere
// else. Not configured means 503 on that one endpoint, not a server that
// does not start.
builder.Services.AddSingleton(
    AssistantOptions.FromConfiguration(builder.Configuration));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IGoogleAccess, ApplicationDefaultAccess>();
builder.Services.AddSingleton<IConfirmationTokens, ConfirmationTokens>();
builder.Services.AddScoped<IRequestLock, MySqlRequestLock>();
builder.Services.AddHttpClient<VertexGemini>();
builder.Services.AddTransient<IAssistantModel, VertexAssistantModel>();
builder.Services.AddTransient<ISpeechToText, VertexSpeechToText>();
builder.Services.AddSingleton<IAssistantQuota, AssistantQuota>();
builder.Services.AddScoped<MealReferences>();
builder.Services.AddScoped<AssistantFunctions>();
builder.Services.AddScoped<RunTextCommand>();
builder.Services.AddScoped<RunVoiceCommand>();

// ── Password reset mail — specification §7.1.5 ──────────────────────────
//
// Queued and sent by a background worker, never inside the request: see
// `ResetMailQueue` for why the response time must not depend on whether the
// address is registered.
var mail = MailOptions.FromConfiguration(
    builder.Configuration, builder.Environment.ContentRootPath);
builder.Services.AddSingleton(mail);
builder.Services.AddSingleton<ResetMailQueue>();
builder.Services.AddSingleton<IResetMailSender>(
    mail.SendsForReal
        ? new SmtpResetMailSender(mail)
        : new OutboxResetMailSender(mail));
builder.Services.AddHostedService<ResetMailWorker>();

// ── Per-IP limits on the two public password endpoints ──────────────────
//
// §7.1.5 limits codes per ACCOUNT, which `PasswordController` enforces —
// but an address with no account creates no row to count, so asking about
// strangers' addresses is limited by nothing there. This is the layer the
// specification says must catch that: the same limit for every address,
// so its 429 says nothing about any of them.
//
// Generous on purpose: one household or one office shares an address, and
// `tools/smoke/smoke_backend.py` asks several times per run. Both numbers can be
// raised or lowered through configuration.
// ── CORS, for a browser build of the app ─────────────────────────────
//
// A phone app needs none of this: it is not a web origin and no browser
// polices its requests. A Flutter **web** build does — it is served from
// one origin while the API answers on another, which makes every call
// cross-origin, and without a policy the browser refuses them before the
// server ever sees one.
//
// Two policies, because development and deployment are different problems:
//
//   dev-web   the fixed local ports, applied only under IsDevelopment()
//   web       origins named in CORS_ORIGINS, applied everywhere
//
// The deployed one exists because the administration console IS a browser
// application. Until now the policy was development-only, so a deployed
// API carried no CORS at all and the console could not make a single call
// — the browser would cancel each one before it left. That is the same
// failure found locally on port 8099, in a worse form: not an origin
// missing from a list, but no list.
//
// Named origins, never `AllowAnyOrigin()`. A wildcard here would let any
// page on the internet call this API with a reader's browser, and
// `AllowCredentials()` is refused next to one anyway. `CORS_ORIGINS`
// unset means NO policy rather than an open one: a deployment that forgot
// to name its console should fail visibly, not serve everybody.
const string DevCors = "dev-web";
const string WebCors = "web";

builder.Services.AddCors(o => o.AddPolicy(DevCors, policy => policy
    .WithOrigins(
        // The user app's web build, when it is served for testing.
        "http://localhost:8088",
        "http://127.0.0.1:8088",
        // The administration front end -- `mobile/lib/main_admin.dart`,
        // a real browser application rather than a tab in the app, so it
        // needs an origin of its own here or every call it makes is
        // cancelled by the browser before it is sent.
        "http://localhost:8099",
        "http://127.0.0.1:8099",
        "http://localhost:5173",
        "http://127.0.0.1:5173")
    .AllowAnyHeader()
    .AllowAnyMethod()));

// Comma-separated, trimmed, blanks dropped: `https://admin.example.com`
// or several. Parsed in `CorsOrigins` so a test can reach the rule.
var deployedOrigins = CorsOrigins.Parse(
    builder.Configuration["Cors:Origins"]
    ?? Environment.GetEnvironmentVariable("CORS_ORIGINS"));
if (deployedOrigins.Length > 0)
{
    builder.Services.AddCors(o => o.AddPolicy(WebCors, policy => policy
        .WithOrigins(deployedOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod()));
}

var forgotPerIp = builder.Configuration.GetValue("Auth:ForgotPerIpPerWindow", 30);
var resetPerIp = builder.Configuration.GetValue("Auth:ResetPerIpPerWindow", 30);
builder.Services.AddRateLimiter(o =>
{
    RateLimitPartition<string> PerIp(HttpContext ctx, int limit)
        => RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit,
                Window = PasswordController.CodeLifetime,
                QueueLimit = 0,
            });

    o.AddPolicy(PasswordController.ForgotPolicy, ctx => PerIp(ctx, forgotPerIp));
    o.AddPolicy(PasswordController.ResetPolicy, ctx => PerIp(ctx, resetPerIp));

    // The §2.5 envelope, like every other refusal this API makes.
    o.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        ctx.HttpContext.Response.ContentType = "application/json; charset=utf-8";
        await ctx.HttpContext.Response.WriteAsync(JsonSerializer.Serialize(
            new ApiError
            {
                Error = new ApiError.ErrorBody
                {
                    Code = ErrorCode.RateLimited,
                    Message = "Bạn đã thử quá nhiều lần, hãy đợi 15 phút rồi "
                        + "thử lại",
                    TraceId = ctx.HttpContext.TraceIdentifier,
                },
            },
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            }), ct);
    };
});

// ── The ML service client — specification §8 ────────────────────────────
//
// Deliberately NOT a startup check. `jwt.SigningKey` above throws when it is
// missing, because a server issuing tokens signed with the empty string is
// worse than a server that does not start. The ML key is the opposite case:
// §8.1 requires the backend to keep building meal plans when the ML service
// is unreachable, so refusing to start without the key would turn an
// optional dependency into a required one. A missing key instead makes every
// call return `MlFailureKind.Disabled`, and `MlClient` logs that once at
// error level — see the note on `MlOptions`.
var ml = MlOptions.FromConfiguration(builder.Configuration);
builder.Services.AddSingleton(ml);

// Service-to-service identity, for a platform that gates one service in
// front of another. Opt-in: on this machine the ML service is a process on
// localhost, there is no metadata server, and asking for a token would add
// a failed HTTP call to every single request.
var useIdToken = string.Equals(
    builder.Configuration["Ml:UseIdToken"]
        ?? Environment.GetEnvironmentVariable("ML_USE_ID_TOKEN"),
    "true",
    StringComparison.OrdinalIgnoreCase);
if (useIdToken)
{
    builder.Services
        .AddHttpClient<IMlIdentityToken, MetadataIdentityToken>(c =>
            // The metadata server is link-local and answers at once or not
            // at all. A long wait here would be spent inside the ML call's
            // own budget.
            c.Timeout = TimeSpan.FromSeconds(5));
}
else
{
    builder.Services.AddSingleton<IMlIdentityToken, NoIdentityToken>();
}
builder.Services
    .AddHttpClient<IMlClient, MlClient>(c =>
    {
        c.BaseAddress = new Uri(ml.BaseUrl);
        // Belt as well as braces. `MlClient` enforces the §8.1 budget with a
        // linked CancellationTokenSource, which is what lets a timeout be
        // told apart from the caller giving up; this is the backstop for a
        // response that starts in time and then stalls mid-body, which the
        // token alone would not interrupt. Slightly longer, so that the
        // linked token stays the one that normally fires.
        c.Timeout = TimeSpan.FromMilliseconds(ml.TimeoutMs + 500);
    })
    // 2 minutes rather than the 5-minute default: the ML service runs from
    // `tools/run/run_ml_service.py` during development and is restarted often,
    // and a pooled connection to a process that has gone away fails the
    // first request after every restart.
    .SetHandlerLifetime(TimeSpan.FromMinutes(2));


builder.Services
    .AddControllers(o =>
    {
        // GLOBAL, deliberately. Every authenticated endpoint has to be
        // blocked when the account is disabled or deleted. 38 endpoints are
        // still to be built, and a check that has to be remembered at every
        // one of them is a check that will be forgotten. Removing the
        // protection has to be explicit, with `[AllowAnonymous]`.
        o.Filters.Add<ActiveAccountFilter>();
    })
    .AddJsonOptions(o =>
    {
        // camelCase is the ASP.NET Core default — specification §2.2 already
        // relies on that. Declared explicitly so that if a later .NET changes
        // the default, the API contract does not quietly change with it.
        o.JsonSerializerOptions.PropertyNamingPolicy =
            JsonNamingPolicy.CamelCase;
        // `null` rather than dropping the field — specification §2.3: "an
        // empty field is `null`, NOT an empty string". Dropping the field
        // altogether is not allowed either: the frontend distinguishes "not
        // filled in" from "none".
        o.JsonSerializerOptions.DefaultIgnoreCondition =
            JsonIgnoreCondition.Never;
    })
    .ConfigureApiBehaviorOptions(o =>
    {
        // By default ASP.NET Core returns an RFC 7807 ProblemDetails for a
        // ModelState error. Specification §2.5 uses a different envelope, so
        // it has to be replaced — otherwise validation errors would be the
        // ONLY endpoint answering in the wrong shape, and the frontend could
        // not read `error.code` out of them.
        o.InvalidModelStateResponseFactory = ctx =>
        {
            var details = ctx.ModelState
                .Where(kv => kv.Value?.Errors.Count > 0)
                .SelectMany(kv => kv.Value!.Errors.Select(
                    e => new ApiError.FieldError
                    {
                        Field = JsonNamingPolicy.CamelCase.ConvertName(kv.Key),
                        Message = e.ErrorMessage,
                    }))
                .ToList();

            return ApiProblem.Make(
                StatusCodes.Status400BadRequest,
                ErrorCode.ValidationFailed,
                "Dữ liệu gửi lên không hợp lệ",
                ctx.HttpContext.TraceIdentifier,
                details);
        };
    });

builder.Services.AddOpenApi(o =>
    // Declares the bearer scheme, so Swagger UI gets an Authorize button
    // and "Try it out" actually works. See `BearerSchemeTransformer`.
    o.AddDocumentTransformer<BearerSchemeTransformer>());

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        // Keep the claim names as they are in the token. By default the
        // library maps `sub` onto a long WS-Federation URI, and then
        // `User.FindFirst("sub")` returns null — a silent failure that makes
        // every Protected endpoint believe there is no user.
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwt.SigningKey)),
            ValidateLifetime = true,
            // No tolerance: the library's default is 5 minutes, which means a
            // "1 hour" accessToken really lives 65 minutes. Specification
            // §2.4 says one hour.
            ClockSkew = TimeSpan.Zero,
            NameClaimType = "sub",
            RoleClaimType = "role",
        };
        o.Events = new JwtBearerEvents
        {
            // Specification §4 distinguishes TOKEN_EXPIRED (call
            // /auth/refresh and retry) from TOKEN_INVALID (log out). Merging
            // the two into a bare 401 would have the frontend log the user
            // out every hour.
            OnChallenge = async ctx =>
            {
                ctx.HandleResponse();
                var expired = ctx.AuthenticateFailure
                    is SecurityTokenExpiredException;
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                ctx.Response.ContentType = "application/json; charset=utf-8";
                await ctx.Response.WriteAsync(JsonSerializer.Serialize(
                    new ApiError
                    {
                        Error = new ApiError.ErrorBody
                        {
                            Code = expired
                                ? ErrorCode.TokenExpired
                                : ErrorCode.TokenInvalid,
                            Message = expired
                                ? "accessToken đã hết hạn"
                                : "Token không hợp lệ hoặc đã bị thu hồi",
                            TraceId = ctx.HttpContext.TraceIdentifier,
                        },
                    },
                    new JsonSerializerOptions
                    {
                        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                        DefaultIgnoreCondition =
                            JsonIgnoreCondition.WhenWritingNull,
                    }));
            },
        };
    });

builder.Services.AddAuthorization();

var app = builder.Build();

// ── Behind a proxy that terminates TLS ──────────────────────────────────
//
// A hosting platform answers the internet on HTTPS and forwards to this
// container on plain HTTP, saying so in `X-Forwarded-Proto`. Without
// reading that header the application believes every request arrived over
// `http`, and every absolute URL it builds says so too.
//
// How that showed up: the OpenAPI document declared its own server as
// `http://...run.app/`, so Swagger UI — a page loaded over HTTPS — tried
// to POST to an HTTP address. The browser refused before sending
// anything, and said "URL scheme must be http or https for CORS request",
// which sounds like a CORS problem and is not one.
//
// Also affected, and quieter: the password-reset link, `Request.IsHttps`,
// and any `Location` header on a `201`.
//
// `KnownProxies` and `KnownNetworks` are cleared because the platform's
// front end has no fixed address. That means trusting `X-Forwarded-*`
// from whoever sends it — acceptable here only because nothing but that
// front end can reach the container: Cloud Run gives the container no
// public address of its own.
app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders =
        ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedFor,
    KnownNetworks = { },
    KnownProxies = { },
});

if (!mail.SendsForReal)
{
    // Information in Development, where the outbox is the point; an error
    // anywhere else, where it means nobody can recover a password.
    app.Logger.Log(
        app.Environment.IsDevelopment() ? LogLevel.Information : LogLevel.Error,
        "SMTP_HOST is not set: password reset mails are written to {Dir} "
        + "instead of being sent.",
        mail.OutboxDir);
}

// Said at startup, not only on the first call that needs it. A deployment
// that forgot ML_INTERNAL_KEY otherwise looks healthy until somebody asks
// for a meal plan — and then still looks healthy, because a rule-based plan
// is a plan.
if (!ml.Enabled)
{
    app.Logger.LogError(
        "ML_INTERNAL_KEY is not set: the ML service at {BaseUrl} will not be "
        + "called, and every recommendation will fall back to rule-based "
        + "scoring (specification §8.1). This server still starts, because "
        + "§8.1 requires a plan to be produced with the ML layer down.",
        ml.BaseUrl);
}
else
{
    app.Logger.LogInformation(
        "ML service client ready: {BaseUrl}, timeout {Timeout} ms.",
        ml.BaseUrl, ml.TimeoutMs);
}

// ── An uncaught error also has to use the §2.5 envelope ─────────────────
//
// Without this, an unexpected exception returns Kestrel's HTML error page,
// and a frontend trying to read JSON out of it reports something entirely
// different from the real error.
app.UseExceptionHandler(branch => branch.Run(async ctx =>
{
    var error = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
    app.Logger.LogError(error, "Uncaught error at {Path}", ctx.Request.Path);

    ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
    ctx.Response.ContentType = "application/json; charset=utf-8";
    await ctx.Response.WriteAsync(JsonSerializer.Serialize(
        new ApiError
        {
            Error = new ApiError.ErrorBody
            {
                Code = ErrorCode.InternalError,
                // `error.Message` is never sent out: it can contain the
                // connection string, a table name, or an SQL statement.
                Message = "Lỗi máy chủ, vui lòng thử lại",
                TraceId = ctx.TraceIdentifier,
            },
        },
        new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        }));
}));

// ── The API's own documentation ─────────────────────────────────────────
//
// Served in EVERY environment, deliberately. It used to be behind
// `IsDevelopment()`, which meant the deployed API — the only one anybody
// else can reach — was the one with no way to read it.
//
// What that exposes is a list of endpoints and their shapes, which
// `docs/API_SPECIFICATION.md` already states in more detail and which
// this repository publishes anyway. It exposes no data: every protected
// endpoint still demands a token, and the page offers no way around that.
//
//   /openapi/v1.json   the document
//   /docs              Swagger UI, reading that document
app.MapOpenApi();
app.UseSwaggerUI(o =>
{
    o.SwaggerEndpoint("/openapi/v1.json", "Nutrition API v1");
    o.RoutePrefix = "docs";
    o.DocumentTitle = "API — Ứng dụng khuyến nghị thực đơn dinh dưỡng";
});

if (app.Environment.IsDevelopment())
{
    // Before authentication: a preflight `OPTIONS` carries no token, and
    // answering it with a 401 tells the browser to cancel the real request.
    app.UseCors(DevCors);
}

// And the deployed policy, under the same rule about ordering. Only when
// something was named: an unset `CORS_ORIGINS` leaves the API with no
// policy, exactly as before.
if (deployedOrigins.Length > 0)
{
    app.UseCors(WebCors);
}

// ── Liveness, for whatever is about to send traffic here ────────────────
//
// Deploy tự động dựng một revision rồi chuyển traffic sang nó. Giữa hai
// việc đó phải có một câu hỏi: revision mới có thật sự chạy không? Nếu
// không hỏi, một revision hỏng vẫn nhận 100% traffic, và cái hỏng đó chỉ
// lộ ra khi người dùng gặp nó.
//
// `/openapi/v1.json` không trả lời được câu hỏi đó. Nó chứng minh tiến
// trình đã khởi động và định tuyến chạy — không hơn. Một revision không nối
// được tới Cloud SQL, hoặc nối được nhưng lược đồ thiếu cột mà mã mới đọc,
// vẫn trả tài liệu ấy với 200.
//
// Nên endpoint này chạm thật vào cơ sở dữ liệu, qua EF, trên một bảng
// thật. Nó bắt được: sai mật khẩu, sai host, mạng không thông, kết nối
// cạn, bảng biến mất, ánh xạ lệch trên bảng nó chạm.
//
// Nó KHÔNG bắt được một cột thiếu ở bảng mà nó không chạm — một truy vấn
// không thể bao hết 25 bảng mà vẫn còn là liveness. Cổng này lọc những
// hỏng hóc hay gặp nhất, không phải mọi hỏng hóc.
//
// Không yêu cầu token: thứ gọi nó là hạ tầng deploy, không phải người
// dùng. Nó không trả gì ngoài ok/không — chi tiết lỗi đi vào log, nơi chỉ
// người vận hành đọc được, chứ không ra ngoài.
app.MapGet(Health.Path, async (
    AppDbContext db, ILoggerFactory logs, CancellationToken ct) =>
{
    // Một truy vấn thật, qua EF, trên một bảng thật — xem `Health`.
    var answer = await Health.AskAsync(
        token => db.Foods.Select(f => f.Id).FirstOrDefaultAsync(token), ct);

    if (answer.Failure is { } failure)
    {
        logs.CreateLogger("Health").LogError(
            failure, "Health check could not reach the database.");
    }
    return Results.Json(answer.Body, statusCode: answer.StatusCode);
})
.ExcludeFromDescription()
.AllowAnonymous();

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapControllers();

app.Run();

// ── The connection string is built from the same environment variables
//    that tools/ already uses ────────────────────────────────────────────
//
// `tools/_env.py` reads MYSQL_HOST / MYSQL_PORT / MYSQL_USER /
// MYSQL_PASSWORD / MYSQL_DATABASE from `.env`. The same names are reused so
// that one database does not have to be declared in two places under two
// different sets of names.
/// <summary>
/// Forces <c>GuidFormat=None</c>, because MySqlConnector's default makes
/// every <c>CHAR(36)</c> column read back as a <c>System.Guid</c>.
/// </summary>
//
// The schema has 45 CHAR(36) columns, and all 45 are UUIDs: id, user_id,
// food_id, meal_plan_id, category_id, owner_id, session_id, batch_id,
// replaced_by, replaced_by_food_id. MySqlConnector defaults to
// `GuidFormat=Char36`, so it treats every CHAR(36) as a Guid and returns a
// `System.Guid` — while the entities declare `string`, so EF throws
// `InvalidCastException: Unable to cast object of type 'System.Guid' to type
// 'System.String'` on the FIRST read.
//
// Two ways to fix it, and why this one was chosen:
//
//   1. Declare the entities as `Guid`. A tighter type, but specification §2.3
//      states plainly that the primary keys are "36-character UUID strings",
//      and every query in the system — `tools/*.py` and `ml/*.py` included —
//      compares them as strings. Adding a conversion at the boundary adds one
//      more place where the two sides can disagree on the format.
//   2. `GuidFormat=None`: a CHAR(36) reads back as exactly a string. There is
//      no BINARY(16) column anywhere in the schema, so turning Guid support
//      off entirely costs nothing.
//
// Done here rather than only inside `BuildConnectionFromEnv`, so that a
// connection string the user supplies through `MYSQL_CONNECTION` is
// normalised too — otherwise that configuration would break in exactly this
// way with no sign of why.
//
// Through `MySqlConnectionStringBuilder` rather than string concatenation: an
// earlier version checked `raw.Contains("GuidFormat")` and then appended
// `;GuidFormat=None;`, so a string that already declared
// `GuidFormat=Char36` would be LEFT ALONE — the very configuration that makes
// every CHAR(36) column read back as `System.Guid` and break on the first
// read. The entities declare `string`, so this overrides rather than defers.
static string NormalizeConnectionString(string raw)
{
    MySqlConnectionStringBuilder b;
    try
    {
        b = new MySqlConnectionStringBuilder(raw);
    }
    catch (Exception ex)
    {
        throw new InvalidOperationException(
            "The MySQL connection string could not be parsed. A password "
            + "containing `;` or `\"` has to be wrapped in single quotes: "
            + "Password='a;b'.", ex);
    }
    b.GuidFormat = MySqlGuidFormat.None;
    return b.ConnectionString;
}

static string BuildConnectionFromEnv()
{
    string? Get(string name) => Environment.GetEnvironmentVariable(name);

    var user = Get("MYSQL_USER");
    var pass = Get("MYSQL_PASSWORD");

    if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass))
    {
        throw new InvalidOperationException(
            "The MySQL connection string is missing. Set "
            + "ConnectionStrings:MySql, or MYSQL_CONNECTION, or the "
            + "MYSQL_USER / MYSQL_PASSWORD / MYSQL_DATABASE set that "
            + "tools/_env.py uses.");
    }

    var port = Get("MYSQL_PORT");

    // A builder rather than string interpolation. A `;` in the password ends
    // one key-value pair, so concatenating by hand makes everything after it
    // read as a connection OPTION: the password `a;b` yields `Password=a`
    // plus an option named `b`. That bug does not show up today — it shows up
    // the day the database password changes.
    var b = new MySqlConnectionStringBuilder
    {
        Server = Get("MYSQL_HOST") ?? "localhost",
        Port = uint.TryParse(port, out var p) ? p : 3306u,
        Database = Get("MYSQL_DATABASE") ?? "nutrition_rec",
        UserID = user,
        Password = pass,
        CharacterSet = "utf8mb4",
    };
    return b.ConnectionString;
}
