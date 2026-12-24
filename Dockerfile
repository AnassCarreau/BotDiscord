FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY DiscordServerSetup.csproj .
RUN dotnet restore DiscordServerSetup.csproj
COPY . .
RUN dotnet publish DiscordServerSetup.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
RUN mkdir /data && chown $APP_UID /data
ENV BOT_DB_PATH=/data/bot.db
VOLUME /data
USER $APP_UID
ENTRYPOINT ["dotnet", "DiscordServerSetup.dll"]
