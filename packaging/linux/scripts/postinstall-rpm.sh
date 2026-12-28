#!/bin/sh
set -eu

if command -v update-desktop-database >/dev/null 2>&1; then
  update-desktop-database -q /usr/share/applications || true
fi

if command -v gtk-update-icon-cache >/dev/null 2>&1; then
  gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor || true
fi

keyfile="/etc/pki/rpm-gpg/RPM-GPG-KEY-openza-reader"
repo_file="/etc/yum.repos.d/openza-reader.repo"

# dnf accepts two entries for one repository, so Reader always keeps its own.
if [ -f "$keyfile" ] \
  && [ "${OPENZA_SKIP_REPO_SETUP:-0}" != "1" ] \
  && [ ! -f /etc/default/openza-reader-no-repo ] \
  && [ -d /etc/yum.repos.d ] \
  && [ ! -f "$repo_file" ]; then
  cat >"$repo_file" <<'REPO'
# Managed by openza-reader package
[openza-reader]
name=Openza Reader
baseurl=https://packages.openza.org/rpm/x86_64
enabled=1
gpgcheck=1
repo_gpgcheck=1
gpgkey=file:///etc/pki/rpm-gpg/RPM-GPG-KEY-openza-reader
REPO
  chmod 0644 "$repo_file"
fi
