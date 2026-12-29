#!/bin/sh
set -eu

repo_file="/etc/yum.repos.d/openza-reader.repo"
if [ "${1:-0}" -eq 0 ]; then
  if [ -f "$repo_file" ] && grep -Fq '# Managed by openza-reader package' "$repo_file" 2>/dev/null; then
    rm -f "$repo_file"

    # Openza Tasks skips its own entry when Reader's is there. Give it one, or it stops updating.
    tasks_repo="/etc/yum.repos.d/openza-tasks.repo"
    if [ -f /usr/share/applications/openza-tasks.desktop ] \
      && [ -f /etc/pki/rpm-gpg/RPM-GPG-KEY-openza-tasks ] \
      && [ ! -f /etc/default/openza-tasks-no-repo ] \
      && [ ! -f "$tasks_repo" ]; then
      cat >"$tasks_repo" <<'REPO'
# Managed by openza-tasks package
[openza-tasks]
name=Openza Tasks
baseurl=https://packages.openza.org/rpm/x86_64
enabled=1
gpgcheck=1
repo_gpgcheck=1
gpgkey=file:///etc/pki/rpm-gpg/RPM-GPG-KEY-openza-tasks
REPO
      chmod 0644 "$tasks_repo"
    fi
  fi
fi

if command -v update-desktop-database >/dev/null 2>&1; then
  update-desktop-database -q /usr/share/applications || true
fi

if command -v gtk-update-icon-cache >/dev/null 2>&1; then
  gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor || true
fi
