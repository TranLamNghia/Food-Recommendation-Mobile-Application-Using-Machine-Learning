# Backend — ASP.NET Core 10
#
# A Dockerfile and not the platform's own guesswork, for two reasons. The
# first is that .NET 10 is new enough that a platform may not recognise it.
# The second matters more: a Dockerfile runs the same everywhere. What is
# written here works on Railway, on Google Cloud Run and on this machine,
# so choosing a host stops being a decision that costs a rewrite.
#
# Build context is the REPOSITORY ROOT, not `backend/`:
#
#     docker build -f backend/Dockerfile -t nutrition-api .
#
# The solution has five projects -- `Api`, `Api.Application`, `Api.Domain`,
# `Api.Infrastructure` and `Api.Tests` -- so a context of
# `backend/` alone would still work. Keeping every service in this
# repository on the same context means one rule to remember rather than one
# per service.

# ── Build ────────────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# The project files alone first, so `restore` is cached on its own layer.
# Editing a controller then costs a compile and not a download of every
# package again.
#
# BOTH projects, because `Api.csproj` carries a ProjectReference to
# `Api.Domain`. Copying only `Api/` makes `restore` fail on a path that is
# not in the image -- and it fails HERE, at deploy time, while
# `dotnet build` on a developer machine stays green. Add a project to the
# solution and this is the file to remember.
COPY backend/Api.Domain/Api.Domain.csproj backend/Api.Domain/
COPY backend/Api.Application/Api.Application.csproj backend/Api.Application/
COPY backend/Api.Infrastructure/Api.Infrastructure.csproj backend/Api.Infrastructure/
COPY backend/Api/Api.csproj backend/Api/
RUN dotnet restore backend/Api/Api.csproj

COPY backend/Api.Domain/ backend/Api.Domain/
COPY backend/Api.Application/ backend/Api.Application/
COPY backend/Api.Infrastructure/ backend/Api.Infrastructure/
COPY backend/Api/ backend/Api/
RUN dotnet publish backend/Api/Api.csproj \
    -c Release \
    -o /app \
    --no-restore \
    /p:UseAppHost=false

# ── Run ──────────────────────────────────────────────────────────────────
#
# The runtime image, not the SDK: the SDK is about ten times the size and
# carries a compiler the server has no use for.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .

# Production turns OFF the development CORS policy and the OpenAPI page --
# see `Program.cs`. If the administration console cannot reach the API
# after deploying, that is the first place to look, not the last.
ENV ASPNETCORE_ENVIRONMENT=Production

# A default for running this image by hand. On a platform the port is
# assigned at START time through `PORT`, which `Program.cs` reads; this
# line only decides what happens when nobody sets it.
ENV PORT=8080
EXPOSE 8080

# No `ENV` for a secret, and no default value for one either. The four keys
# this service needs -- MYSQL_*, JWT_SIGNING_KEY, ML_INTERNAL_KEY,
# ML_SERVICE_URL -- are set by the platform at run time. A key written into
# an image is a key published with it: the image outlives the deployment
# and anyone who can pull it can read every layer.

ENTRYPOINT ["dotnet", "Api.dll"]
