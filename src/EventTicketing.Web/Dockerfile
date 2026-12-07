FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY src/EventTicketing.Shared/EventTicketing.Shared.csproj src/EventTicketing.Shared/
COPY src/EventTicketing.Web/EventTicketing.Web.csproj src/EventTicketing.Web/
RUN dotnet restore src/EventTicketing.Web/EventTicketing.Web.csproj
COPY src/EventTicketing.Shared/ src/EventTicketing.Shared/
COPY src/EventTicketing.Web/ src/EventTicketing.Web/
RUN dotnet publish src/EventTicketing.Web/EventTicketing.Web.csproj -c Release --no-restore -o /publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
RUN mkdir -p /app/keys && chown $APP_UID:$APP_UID /app/keys
EXPOSE 8080
COPY --from=build /publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "EventTicketing.Web.dll"]
