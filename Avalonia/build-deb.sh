#!/usr/bin/env bash
set -euo pipefail

if [[ $# -lt 2 || $# -gt 3 || ! "$2" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
    echo "用法：bash Avalonia/build-deb.sh <Ubuntu 版 tar.gz> <版本號> [輸出資料夾]" >&2
    exit 2
fi

source_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
archive="$(realpath "$1")"
version="$2"
output_dir="$(realpath -m "${3:-$source_dir/bin/publish-ubuntu}")"
app_name=ChequeWorkbench-Avalonia-ubuntu-x64
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
mkdir -p "$output_dir" "$work/input"
tar -xzf "$archive" --directory "$work/input"
release="$work/input/$app_name"

package="$work/package"
app="$package/usr/lib/chequeworkbench"
docs="$package/usr/share/doc/chequeworkbench"
mkdir -p "$package/DEBIAN" "$docs" "$app"
install -m 0755 "$release/$app_name" "$release/ReportBridge" "$app/"
install -D -m 0644 "$release/languages/lr_const.zh_TW.po" "$app/languages/lr_const.zh_TW.po"
install -D -m 0644 "$release/languages/lclstrconsts.zh_TW.po" "$app/languages/lclstrconsts.zh_TW.po"
install -m 0644 "$release/LICENSE" "$docs/copyright"
install -m 0644 "$source_dir/README.md" "$docs/README.md"
cp -r "$release/licenses" "$docs/"
install -D -m 0644 "$release/template-example.lrf" "$package/usr/share/chequeworkbench/template-example.lrf"
install -D -m 0755 "$source_dir/packaging/deb/chequeworkbench.sh" "$package/usr/bin/chequeworkbench"
install -m 0755 "$source_dir/packaging/deb/install-update.sh" "$app/install-update"
install -D -m 0644 "$source_dir/packaging/deb/chequeworkbench.desktop" "$package/usr/share/applications/chequeworkbench.desktop"

icon="$package/usr/share/icons/hicolor/256x256/apps/chequeworkbench.png"
mkdir -p "$(dirname "$icon")"
python3 - "$source_dir/Assets/ChequeWorkbench.ico" "$icon" <<'PY'
import sys
from PIL import Image

with Image.open(sys.argv[1]) as icon:
    icon.ico.getimage((256, 256)).save(sys.argv[2], "PNG")
PY

installed_size="$(du --apparent-size -sk "$package/usr" | cut -f1)"
cat > "$package/DEBIAN/control" <<EOF
Package: chequeworkbench
Version: $version
Architecture: amd64
Maintainer: Checkbook contributors <11786712+eric2100@users.noreply.github.com>
Section: office
Priority: optional
Installed-Size: $installed_size
Depends: ca-certificates, tzdata, libc6, libgcc-s1, libstdc++6, libicu74, libssl3t64, libgssapi-krb5-2, zlib1g, libx11-6, libice6, libsm6, libfontconfig1, libgl1, libgtk2.0-0t64, libcups2t64, libsqlite3-0, fonts-noto-cjk, fonts-noto-core, xdg-utils, pkexec
Recommends: cups
Homepage: https://github.com/eric2100/checkbook
Description: Checkbook, a Traditional Chinese cheque printing app
 Fill and preview cheques, print with CUPS, and store records and bank
 templates locally. This package includes the desktop app and report engine.
EOF

dpkg-deb --root-owner-group -Zzstd --build "$package" "$output_dir/chequeworkbench_${version}_amd64.deb"
