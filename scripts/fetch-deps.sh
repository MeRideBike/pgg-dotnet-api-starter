#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
packages_dir="${repo_root}/packages"
mkdir -p "${packages_dir}"

file_name="PGG.Diagnostics.AspNetCore.0.1.0.nupkg"
expected_sha256="b01eda2eb46a7c41ced99cda5fd7f916b454d145c7418a8d6597caf09f8feda9"
url="https://github.com/MeRideBike/pgg-diagnostics-aspnet/releases/download/v0.1.0/${file_name}"
dest="${packages_dir}/${file_name}"

check_hash() {
  local target="$1"
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum "$target" | awk '{print tolower($1)}'
  else
    shasum -a 256 "$target" | awk '{print tolower($1)}'
  fi
}

if [[ -f "${dest}" ]]; then
  existing="$(check_hash "${dest}")"
  if [[ "${existing}" == "${expected_sha256}" ]]; then
    echo "Verified existing ${file_name} (${existing})."
    exit 0
  fi
  echo "WARNING: Existing ${file_name} hash mismatch (${existing}); removing and re-downloading." >&2
  rm -f "${dest}"
fi

tmp="$(mktemp "${packages_dir}/.fetch-deps.XXXXXX")"
trap 'rm -f "${tmp}"' EXIT
curl --proto '=https' --tlsv1.2 -fsSL --retry 3 --retry-delay 2 --max-time 60 -o "${tmp}" "${url}"
actual="$(check_hash "${tmp}")"
if [[ "${actual}" != "${expected_sha256}" ]]; then
  echo "ERROR: SHA-256 verification failed for ${file_name}! Expected ${expected_sha256}, got ${actual}." >&2
  exit 1
fi
mv -f "${tmp}" "${dest}"
echo "Downloaded and verified ${file_name} (${actual})."
