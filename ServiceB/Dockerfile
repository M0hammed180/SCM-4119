FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY assignment-config.json ./
COPY ServiceB/ ServiceB/
RUN dotnet publish ServiceB/ServiceB.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV GRPC_PORT=5002
EXPOSE 5002
ENTRYPOINT ["dotnet", "ServiceB.dll"]
