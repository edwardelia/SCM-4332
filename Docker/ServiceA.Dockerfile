FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish ServiceA/ServiceA.csproj -c Release -o /app
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
ENV APP_URL=http://0.0.0.0:5101
ENTRYPOINT ["dotnet","ServiceA.dll"]
