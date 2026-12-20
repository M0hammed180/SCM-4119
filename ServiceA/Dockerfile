FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ServiceA/ ServiceA/
RUN dotnet publish ServiceA/ServiceA.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV HTTP_PORT=5001
EXPOSE 5001
ENTRYPOINT ["dotnet", "ServiceA.dll"]
