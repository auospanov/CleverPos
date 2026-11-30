FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY MarketPos.BackOffice/MarketPos.BackOffice.csproj MarketPos.BackOffice/
RUN dotnet restore MarketPos.BackOffice/MarketPos.BackOffice.csproj
COPY MarketPos.BackOffice/ MarketPos.BackOffice/
RUN dotnet publish MarketPos.BackOffice/MarketPos.BackOffice.csproj -c Release -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_URLS=http://+:5090
EXPOSE 5090
ENTRYPOINT ["dotnet", "MarketPos.BackOffice.dll"]
