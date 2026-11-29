# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props ./
COPY src/Dayanak/Dayanak.csproj src/Dayanak/
RUN dotnet restore src/Dayanak/Dayanak.csproj
COPY src/ src/
RUN dotnet publish src/Dayanak/Dayanak.csproj -c Release -o /app --no-restore

# "extra" keeps ICU: Turkish casing (I/ı, İ/i) needs real culture data. Chiseled images run as non-root and have no shell.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra
WORKDIR /app
COPY --from=build /app ./
COPY samples/*.pdf samples/*.docx samples/*.md /app/samples/
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "Dayanak.dll"]
