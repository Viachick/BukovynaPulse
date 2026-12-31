ARG REGISTRY=mcr.microsoft
FROM ${REGISTRY}.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["BukovynaPulse/BukovynaPulse.csproj", "BukovynaPulse/"]
RUN dotnet restore "BukovynaPulse/BukovynaPulse.csproj"
COPY . .
WORKDIR "/src/BukovynaPulse"
RUN dotnet publish "BukovynaPulse.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM ${REGISTRY}.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 && rm -rf /var/lib/apt/lists/*
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "BukovynaPulse.dll"]
