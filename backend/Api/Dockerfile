FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Backend.slnx ./
COPY Api/Api.csproj Api/
COPY Database/Database.csproj Database/
RUN dotnet restore Backend.slnx

COPY Api/ Api/
COPY Database/ Database/
RUN dotnet publish Api -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "Api.dll"]
