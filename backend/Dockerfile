FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish NeuroLearn.API/NeuroLearn.API.csproj -c Release -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
RUN mkdir -p /data/private-uploads /data/key-ring && chown -R "$APP_UID" /data
COPY --from=build /publish .
ENV ASPNETCORE_HTTP_PORTS=8080 Files__Root=/data/private-uploads Auth__KeyRingPath=/data/key-ring
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "NeuroLearn.API.dll"]
