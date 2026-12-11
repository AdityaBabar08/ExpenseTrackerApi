# Build from the repository root: docker build -t expense-tracker-api .
#
# Required environment variables at run time:
#   ConnectionStrings__DefaultConnection
#   Jwt__Key
#
# To email budget alerts, also set Email__SmtpHost and Email__From, and usually Email__Username and Email__Password.
# The port is Email__SmtpPort (587 by default).
#
# Before starting a new version, update the database by running the image once with the argument "migrate":
#   docker run --rm -e ConnectionStrings__DefaultConnection=... expense-tracker-api migrate
# It only needs the connection string. If it exits with an error, keep the old version running.
#
# Health checks for the hosting platform: /health/live (restart the app if it fails) and /health/ready (send it traffic
# only if it succeeds). There is no HEALTHCHECK here because this image has no shell or curl to run one with.

FROM mcr.microsoft.com/dotnet/sdk:10.0.405-noble AS build
WORKDIR /src

# Restoring before copying the code lets Docker reuse the packages until the project file changes.
COPY ExpenseTracker/ExpenseTracker.csproj ExpenseTracker/
RUN dotnet restore ExpenseTracker/ExpenseTracker.csproj

COPY ExpenseTracker/ ExpenseTracker/
RUN dotnet publish ExpenseTracker/ExpenseTracker.csproj -c Release -o /app --no-restore -p:UseAppHost=false

# Use 10.0.16 or later: earlier runtimes are affected by CVE-2026-128145.
# The chiseled image has no shell or package manager.
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble-chiseled
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "ExpenseTracker.dll"]
