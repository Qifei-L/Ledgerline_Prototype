FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Ledgerline.slnx ./
COPY src/Ledgerline.Core/Ledgerline.Core.csproj src/Ledgerline.Core/
COPY src/Ledgerline.Modules/Ledgerline.Modules.csproj src/Ledgerline.Modules/
COPY src/Ledgerline.Web/Ledgerline.Web.csproj src/Ledgerline.Web/
RUN dotnet restore src/Ledgerline.Web/Ledgerline.Web.csproj

COPY src/ src/
RUN dotnet publish src/Ledgerline.Web/Ledgerline.Web.csproj -c Release -o /app/publish && ls -la /app/publish/wwwroot/_framework/

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish ./

ENV ASPNETCORE_ENVIRONMENT=Production
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "Ledgerline.Web.dll"]
