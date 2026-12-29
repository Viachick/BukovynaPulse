ARG REGISTRY=mcr.microsoft
FROM ${REGISTRY}.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["BukovynaPulse/BukovynaPulse.csproj", "BukovynaPulse/"]
RUN dotnet restore "BukovynaPulse/BukovynaPulse.csproj"
COPY . .
WORKDIR "/src/BukovynaPulse"
RUN dotnet publish "BukovynaPulse.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM https://microsoft.com AS final
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "BukovynaPulse.dll"]
