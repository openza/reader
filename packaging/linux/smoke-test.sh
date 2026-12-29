#!/usr/bin/env bash
# Installs the built package in a throwaway Ubuntu or Fedora container, opens a file, and checks the
# shared packages.openza.org entry. Usage (inside the container, as root):
#   smoke-test.sh <packages-dir> <output-dir>
set -Eeuo pipefail
packages="$1"
out="$2"

if command -v apt-get >/dev/null 2>&1; then
  distro=ubuntu
  export DEBIAN_FRONTEND=noninteractive
  apt-get update -qq
  apt-get install -y -qq "$packages"/openza-reader_*_amd64.deb >/dev/null
  apt-get install -y -qq xvfb xauth x11-utils imagemagick fonts-dejavu-core ca-certificates >/dev/null
  entry=/etc/apt/sources.list.d/openza-reader.sources
  test -f "$entry"
  # The live repository must be readable with the key inside the package.
  apt-get update 2>&1 | tee /tmp/update.log
  grep -q 'packages.openza.org' /tmp/update.log
  if grep -Eq '^(W|E):.*openza' /tmp/update.log; then echo 'apt could not use the repository.' >&2; exit 1; fi
else
  distro=fedora
  dnf install -y -q --nogpgcheck "$packages"/openza-reader-*.x86_64.rpm
  dnf install -y -q xorg-x11-server-Xvfb xorg-x11-xauth xwininfo ImageMagick dejavu-sans-fonts
  entry=/etc/yum.repos.d/openza-reader.repo
  test -f "$entry"
  dnf -y makecache --repo openza-reader
fi

printf '# Openza Reader on %s\n\nSome **bold** text.\n\n- one\n- two\n\n## Second heading\n' "$distro" > /tmp/sample.md
export OPENZA_READER_DATA_DIR=/tmp/reader-data
xvfb-run -a -s '-screen 0 1200x800x24' bash -c '
  set -e
  openza-reader /tmp/sample.md >/tmp/run.log 2>&1 &
  app=$!
  sleep 12
  import -window root "$1"
  xwininfo -root -tree | grep -q "sample.md - Openza Reader" || { cat /tmp/run.log; exit 1; }
  kill -0 "$app"
  kill "$app"
' _ "$out/reader-$distro.png"

# Removing Reader must leave an installed Openza Tasks able to update. Tasks is stood in for here.
mkdir -p /usr/share/applications /usr/share/keyrings /etc/pki/rpm-gpg
touch /usr/share/applications/openza-tasks.desktop
if [[ $distro == ubuntu ]]; then
  cp /usr/share/keyrings/openza-reader-archive-keyring.gpg /usr/share/keyrings/openza-tasks-archive-keyring.gpg
  apt-get remove -y -qq openza-reader >/dev/null
  test ! -f "$entry"
  test -f /etc/apt/sources.list.d/openza-tasks.sources
  apt-get update 2>&1 | tee /tmp/update.log
  if grep -Eq '^(W|E):.*openza' /tmp/update.log; then echo 'apt could not use the repository.' >&2; exit 1; fi
else
  cp /etc/pki/rpm-gpg/RPM-GPG-KEY-openza-reader /etc/pki/rpm-gpg/RPM-GPG-KEY-openza-tasks
  dnf remove -y -q openza-reader
  test ! -f "$entry"
  test -f /etc/yum.repos.d/openza-tasks.repo
  dnf -y makecache --repo openza-tasks
fi
echo "Smoke test passed on $distro."
