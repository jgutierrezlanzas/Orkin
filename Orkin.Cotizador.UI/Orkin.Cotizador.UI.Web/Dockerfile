# Host de la web (Blazor WASM). El contexto de build es la RAÍZ del repo:
# el proyecto Web referencia a Web.Client, y Web.Client referencia a UI.Shared.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["Orkin.Cotizador.UI/Orkin.Cotizador.UI.Web/Orkin.Cotizador.UI.Web.csproj", "Orkin.Cotizador.UI/Orkin.Cotizador.UI.Web/"]
COPY ["Orkin.Cotizador.UI/Orkin.Cotizador.UI.Web.Client/Orkin.Cotizador.UI.Web.Client.csproj", "Orkin.Cotizador.UI/Orkin.Cotizador.UI.Web.Client/"]
COPY ["Orkin.Cotizador.UI/Orkin.Cotizador.UI.Shared/Orkin.Cotizador.UI.Shared.csproj", "Orkin.Cotizador.UI/Orkin.Cotizador.UI.Shared/"]

RUN dotnet restore "Orkin.Cotizador.UI/Orkin.Cotizador.UI.Web/Orkin.Cotizador.UI.Web.csproj"

COPY . .
RUN dotnet publish "Orkin.Cotizador.UI/Orkin.Cotizador.UI.Web/Orkin.Cotizador.UI.Web.csproj" \
    -c Release \
    -o /app/publish \
    --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
# curl es únicamente para la sonda de salud del compose.
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /app/publish .
COPY ["deploy/entrypoint-web.sh", "/usr/local/bin/entrypoint-web.sh"]
RUN chmod +x /usr/local/bin/entrypoint-web.sh

EXPOSE 8080

ENTRYPOINT ["/usr/local/bin/entrypoint-web.sh"]
