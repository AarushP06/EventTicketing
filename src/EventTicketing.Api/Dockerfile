FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY src/EventTicketing.Shared/EventTicketing.Shared.csproj src/EventTicketing.Shared/
COPY src/EventTicketing.Api/EventTicketing.Api.csproj src/EventTicketing.Api/
RUN dotnet restore src/EventTicketing.Api/EventTicketing.Api.csproj
COPY src/EventTicketing.Shared/ src/EventTicketing.Shared/
COPY src/EventTicketing.Api/ src/EventTicketing.Api/
RUN dotnet publish src/EventTicketing.Api/EventTicketing.Api.csproj -c Release --no-restore -o /publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "EventTicketing.Api.dll"]
