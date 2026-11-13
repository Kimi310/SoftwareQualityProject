FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Api/Api.csproj Api/
COPY Database/Database.csproj Database/
COPY Service/Service.csproj Service/
RUN dotnet restore Api/Api.csproj

COPY Api/ Api/
COPY Database/ Database/
COPY Service/ Service/
RUN dotnet publish Api/Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "Api.dll"]
