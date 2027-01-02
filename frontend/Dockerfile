# syntax=docker/dockerfile:1
# El contexto de construcción es la raíz del repositorio: el lockfile y los workspaces viven allí.

# --- Etapa 1: compilación de la aplicación estática ------------------------------------------
FROM node:26-slim@sha256:a74d637856659a6f5bb7e8e815a0c9c0be1901711ae0d0279c1e8a53e8d0c27e AS build
WORKDIR /app
COPY package.json package-lock.json ./
COPY frontend/package.json frontend/
COPY db/tests/scripts/package.json db/tests/scripts/
COPY tools/scripts/package.json tools/scripts/
RUN npm ci --ignore-scripts
COPY tsconfig.base.json ./
COPY frontend frontend
RUN npm run build --workspace=frontend

# --- Etapa 2: servidor estático sin privilegios ------------------------------------------------
FROM nginxinc/nginx-unprivileged:1.31-alpine@sha256:b5047b9b76845eac124358373c6852377c52e4b05834a47647e955dd91cb8f1e AS runtime
# La imagen publicada va por detrás de los parches de Alpine; el escaneo del CI falla con un aviso alto que ya tiene corrección
USER root
RUN apk upgrade --no-cache
USER 101
COPY frontend/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/frontend/dist /usr/share/nginx/html
EXPOSE 8080
