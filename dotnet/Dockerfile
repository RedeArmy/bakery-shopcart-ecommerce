# syntax=docker/dockerfile:1
# El contexto de construcción es la raíz del repositorio, como en las demás imágenes.

# --- Etapa 1: compilación ----------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
WORKDIR /src

# Primero solo lo necesario para restaurar: mientras no cambien los proyectos ni las versiones, la capa se reutiliza.
# --locked-mode: los packages.lock.json fijan cada dependencia y un cambio sin actualizarlos hace fallar la construcción.
COPY dotnet/global.json dotnet/Directory.Build.props dotnet/Directory.Packages.props dotnet/.editorconfig ./
COPY dotnet/src/ShopCart.PersistenceKernel/ShopCart.PersistenceKernel.csproj dotnet/src/ShopCart.PersistenceKernel/packages.lock.json src/ShopCart.PersistenceKernel/
COPY dotnet/src/ShopCart.SharedKernel/ShopCart.SharedKernel.csproj dotnet/src/ShopCart.SharedKernel/packages.lock.json src/ShopCart.SharedKernel/
COPY dotnet/src/ShopCart.WebKernel/ShopCart.WebKernel.csproj dotnet/src/ShopCart.WebKernel/packages.lock.json src/ShopCart.WebKernel/
COPY dotnet/src/Contexts/Catalogue/ShopCart.Catalogue/ShopCart.Catalogue.csproj dotnet/src/Contexts/Catalogue/ShopCart.Catalogue/packages.lock.json src/Contexts/Catalogue/ShopCart.Catalogue/
COPY dotnet/src/Contexts/Audit/ShopCart.Audit/ShopCart.Audit.csproj dotnet/src/Contexts/Audit/ShopCart.Audit/packages.lock.json src/Contexts/Audit/ShopCart.Audit/
COPY dotnet/src/Contexts/Dashboard/ShopCart.Dashboard/ShopCart.Dashboard.csproj dotnet/src/Contexts/Dashboard/ShopCart.Dashboard/packages.lock.json src/Contexts/Dashboard/ShopCart.Dashboard/
COPY dotnet/src/Contexts/Identity/ShopCart.Identity/ShopCart.Identity.csproj dotnet/src/Contexts/Identity/ShopCart.Identity/packages.lock.json src/Contexts/Identity/ShopCart.Identity/
COPY dotnet/src/Contexts/Payments/ShopCart.Payments/ShopCart.Payments.csproj dotnet/src/Contexts/Payments/ShopCart.Payments/packages.lock.json src/Contexts/Payments/ShopCart.Payments/
COPY dotnet/src/Contexts/Inventory/ShopCart.Inventory/ShopCart.Inventory.csproj dotnet/src/Contexts/Inventory/ShopCart.Inventory/packages.lock.json src/Contexts/Inventory/ShopCart.Inventory/
COPY dotnet/src/Contexts/Coupons/ShopCart.Coupons/ShopCart.Coupons.csproj dotnet/src/Contexts/Coupons/ShopCart.Coupons/packages.lock.json src/Contexts/Coupons/ShopCart.Coupons/
COPY dotnet/src/Contexts/Pricing/ShopCart.Pricing/ShopCart.Pricing.csproj dotnet/src/Contexts/Pricing/ShopCart.Pricing/packages.lock.json src/Contexts/Pricing/ShopCart.Pricing/
COPY dotnet/src/Contexts/Cart/ShopCart.Cart/ShopCart.Cart.csproj dotnet/src/Contexts/Cart/ShopCart.Cart/packages.lock.json src/Contexts/Cart/ShopCart.Cart/
COPY dotnet/src/Contexts/Branches/ShopCart.Branches/ShopCart.Branches.csproj dotnet/src/Contexts/Branches/ShopCart.Branches/packages.lock.json src/Contexts/Branches/ShopCart.Branches/
COPY dotnet/src/Contexts/Platform/ShopCart.Platform.Domain/ShopCart.Platform.Domain.csproj dotnet/src/Contexts/Platform/ShopCart.Platform.Domain/packages.lock.json src/Contexts/Platform/ShopCart.Platform.Domain/
COPY dotnet/src/Contexts/Platform/ShopCart.Platform/ShopCart.Platform.csproj dotnet/src/Contexts/Platform/ShopCart.Platform/packages.lock.json src/Contexts/Platform/ShopCart.Platform/
COPY dotnet/src/Contexts/Orders/ShopCart.Orders/ShopCart.Orders.csproj dotnet/src/Contexts/Orders/ShopCart.Orders/packages.lock.json src/Contexts/Orders/ShopCart.Orders/
COPY dotnet/src/ShopCart.Host/ShopCart.Host.csproj dotnet/src/ShopCart.Host/packages.lock.json src/ShopCart.Host/
RUN dotnet restore src/ShopCart.Host/ShopCart.Host.csproj --locked-mode

COPY dotnet/src src
RUN dotnet publish src/ShopCart.Host/ShopCart.Host.csproj --configuration Release --no-restore --output /out

# --- Etapa 2: ejecución ------------------------------------------------------------------------
# Imagen "chiseled": sin shell ni gestor de paquetes, con usuario no root y con ICU, que SqlClient necesita
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra@sha256:d423e62cc92855b5bfcd0ddde7d03d11731d5e689ec82f7e93a1756302a400a8 AS runtime
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=0
EXPOSE 8080
# Sin shell ni curl: el propio ejecutable hace de sonda (HealthProbe)
HEALTHCHECK --interval=10s --timeout=5s --retries=6 CMD ["dotnet", "ShopCart.Host.dll", "--healthcheck"]
ENTRYPOINT ["dotnet", "ShopCart.Host.dll"]
