#!/bin/bash
set -euo pipefail
export PATH=/usr/sbin:/usr/bin:/sbin:/bin
export DEBIAN_FRONTEND=noninteractive

if [[ "$EUID" != 0 || $# != 3 || "$1" != /* || ! -f "$1" \
    || ! "$2" =~ ^[0-9a-fA-F]{64}$ || ! "$3" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
    echo 'Invalid ChequeWorkbench update arguments.' >&2
    exit 1
fi

# Use a root-owned copy so the file installed by APT is the one checked here.
work="$(mktemp -d /var/tmp/chequeworkbench-update.XXXXXXXXXX)"
trap 'rm -rf -- "$work"' EXIT
package="$work/chequeworkbench_${3}_amd64.deb"
timeout 60s cp -- "$1" "$package"
digest="$(sha256sum < "$package")"
if [[ "${digest%% *}" != "${2,,}" || "$(dpkg-deb -f "$package" Package)" != chequeworkbench \
    || "$(dpkg-deb -f "$package" Architecture)" != amd64 || "$(dpkg-deb -f "$package" Version)" != "$3" ]]; then
    echo 'ChequeWorkbench package verification failed.' >&2
    exit 1
fi

chmod 0644 "$package"
chmod 0755 "$work"
apt-get -q -y --no-remove -o DPkg::Lock::Timeout=30 install "$package"
