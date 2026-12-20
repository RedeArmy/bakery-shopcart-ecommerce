#!/usr/bin/env bash
# cspell:ignore aquasec PATHCONV ignorefile
# Escanea una imagen ya construida y falla si tiene un aviso alto o crítico que ya tenga corrección (ADR-0039).
# Uso: bash tools/scripts/scan-image.sh <imagen>
# La imagen de Trivy va fijada por versión y resumen: sus etiquetas fueron reemplazadas en el incidente de marzo de 2026.
set -euo pipefail

image="${1:?usage: scan-image.sh <image>}"
trivy='aquasec/trivy:0.75.0@sha256:af6acf9a6b85dfe389a1941505c0ce9efef52a4719635e1a962f022a3d855daa'

# En Git Bash, sin esto las rutas de dentro del contenedor se convierten en rutas de Windows
export MSYS_NO_PATHCONV=1

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
# La forma que entiende Docker en cada sistema: en Git Bash, la ruta de Windows
host_path() {
  local dir="$1"
  (cd "$dir" && (pwd -W 2>/dev/null || pwd))
}
work_host="$(host_path "$work")"
docker save --output "$work_host/image.tar" "$image"

mounts=(--volume shopcart-trivy-cache:/root/.cache/trivy --volume "$work_host:/scan:ro")
ignore=()
if [[ -f .trivyignore.yaml ]]; then
  mounts+=(--volume "$(host_path .)/.trivyignore.yaml:/trivyignore.yaml:ro")
  ignore=(--ignorefile /trivyignore.yaml)
fi

# Al contenedor solo llega el archivo de la imagen: no tiene el socket de Docker
docker run --rm "${mounts[@]}" "$trivy" image --input /scan/image.tar \
  --scanners vuln --severity HIGH,CRITICAL --ignore-unfixed --exit-code 1 --no-progress "${ignore[@]}"
