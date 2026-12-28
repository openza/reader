#!/bin/sh
set -eu

sources_file="/etc/apt/sources.list.d/openza-reader.sources"
if [ "${1:-}" = "remove" ] || [ "${1:-}" = "purge" ]; then
  if [ -f "$sources_file" ] && grep -Fq '# Managed by openza-reader package' "$sources_file" 2>/dev/null; then
    rm -f "$sources_file"

    # Openza Tasks may have been relying on this entry. Give it its own, or it stops updating.
    tasks_sources="/etc/apt/sources.list.d/openza-tasks.sources"
    if [ -f /usr/share/applications/openza-tasks.desktop ] \
      && [ -f /usr/share/keyrings/openza-tasks-archive-keyring.gpg ] \
      && [ ! -f /etc/default/openza-tasks-no-repo ] \
      && [ ! -f "$tasks_sources" ]; then
      cat >"$tasks_sources" <<'SOURCES'
# Managed by openza-tasks package
Types: deb
URIs: https://packages.openza.org/apt
Suites: stable
Components: main
Architectures: amd64
Signed-By: /usr/share/keyrings/openza-tasks-archive-keyring.gpg
SOURCES
      chmod 0644 "$tasks_sources"
    fi
  fi
fi

if command -v update-desktop-database >/dev/null 2>&1; then
  update-desktop-database -q /usr/share/applications || true
fi

if command -v gtk-update-icon-cache >/dev/null 2>&1; then
  gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor || true
fi
