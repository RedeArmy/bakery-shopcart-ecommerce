# Borde: la imagen de nginx sin privilegios con los paquetes de Alpine al día (ADR-0039). La configuración la monta compose.
FROM nginxinc/nginx-unprivileged:1.31-alpine@sha256:b5047b9b76845eac124358373c6852377c52e4b05834a47647e955dd91cb8f1e
# La imagen publicada va por detrás de los parches de Alpine; el escaneo del CI falla con un aviso alto que ya tiene corrección
USER root
RUN apk upgrade --no-cache
USER 101
