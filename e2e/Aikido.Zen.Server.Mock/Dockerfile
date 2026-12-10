#See https://aka.ms/customizecontainer to learn how to customize your debug container and how Visual Studio uses this Dockerfile to build your images for faster debugging.

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS base
USER app
WORKDIR /app
EXPOSE 8080
EXPOSE 8081

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["Aikido.Zen.Server.Mock/Aikido.Zen.Server.Mock.csproj", "Aikido.Zen.Server.Mock/"]
RUN dotnet restore "./Aikido.Zen.Server.Mock/Aikido.Zen.Server.Mock.csproj"
COPY . .
WORKDIR "/src/Aikido.Zen.Server.Mock"
RUN dotnet build "./Aikido.Zen.Server.Mock.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./Aikido.Zen.Server.Mock.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Aikido.Zen.Server.Mock.dll"]