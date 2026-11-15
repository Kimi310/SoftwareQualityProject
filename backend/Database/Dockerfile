FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
RUN dotnet tool install --global dotnet-ef
ENV PATH="$PATH:/root/.dotnet/tools"

COPY Api/Api.csproj Api/
COPY Database/Database.csproj Database/
COPY Service/Service.csproj Service/
RUN dotnet restore Api/Api.csproj

COPY Api/ Api/
COPY Database/ Database/
COPY Service/ Service/
RUN dotnet ef migrations bundle \
    --project Database/Database.csproj \
    --startup-project Api/Api.csproj \
    --self-contained -r linux-x64 \
    -o /efbundle

FROM mcr.microsoft.com/dotnet/runtime-deps:10.0
COPY --from=build /efbundle /efbundle
ENTRYPOINT ["/efbundle"]
