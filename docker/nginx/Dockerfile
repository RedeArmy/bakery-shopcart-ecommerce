# Borde: la imagen de nginx sin privilegios con los paquetes de Alpine al día (ADR-0039). La configuración la monta compose.
FROM nginxinc/nginx-unprivileged:1.31-alpine
# La imagen publicada va por detrás de los parches de Alpine; el escaneo del CI falla con un aviso alto que ya tiene corrección
USER root
RUN apk upgrade --no-cache
USER 101
