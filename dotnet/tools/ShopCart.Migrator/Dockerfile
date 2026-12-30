# syntax=docker/dockerfile:1
# El contexto de construcción es la raíz del repositorio, como en las demás imágenes.

# --- Etapa 1: compilación ----------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Primero solo lo necesario para restaurar; --locked-mode: el packages.lock.json fija cada dependencia
COPY dotnet/global.json dotnet/Directory.Build.props dotnet/Directory.Packages.props dotnet/.editorconfig ./
COPY dotnet/tools/ShopCart.Migrator/ShopCart.Migrator.csproj dotnet/tools/ShopCart.Migrator/packages.lock.json tools/ShopCart.Migrator/
RUN dotnet restore tools/ShopCart.Migrator/ShopCart.Migrator.csproj --locked-mode

COPY dotnet/tools/ShopCart.Migrator tools/ShopCart.Migrator
# El código de contraseñas es el del backend, enlazado desde el proyecto
COPY dotnet/src/Contexts/Identity/ShopCart.Identity/Infrastructure/Argon2idPasswordHasher.cs src/Contexts/Identity/ShopCart.Identity/Infrastructure/
RUN dotnet publish tools/ShopCart.Migrator/ShopCart.Migrator.csproj --configuration Release --no-restore --output /out

# --- Etapa 2: ejecución ------------------------------------------------------------------------
# Imagen "chiseled": sin shell ni gestor de paquetes, con usuario no root y con ICU, que SqlClient necesita
FROM mcr.microsoft.com/dotnet/runtime:10.0-noble-chiseled-extra AS runtime
WORKDIR /app
COPY --from=build /out .
# Solo los scripts SQL que la herramienta aplica
COPY db/migrations db/migrations
COPY db/seed db/seed
ENV DB_SCRIPTS_ROOT=/app/db
# Aplica lo pendiente y termina: compose espera a que acabe antes de arrancar la API (es idempotente)
ENTRYPOINT ["dotnet", "ShopCart.Migrator.dll"]
CMD ["migrate"]
