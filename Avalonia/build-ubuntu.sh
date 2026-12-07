#!/usr/bin/env bash
set -euo pipefail

source_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
lazarus_dir="${LAZARUS_DIR:?請設定 LAZARUS_DIR，指向已建置 lazbuild 的 Lazarus 4.8 原始碼目錄}"
output_dir="$(realpath -m "${1:-$source_dir/Avalonia/bin/publish-ubuntu}")"
settings="$source_dir/.build/lazarus-linux"
package_name=ChequeWorkbench-Avalonia-ubuntu-x64
package_dir="$output_dir/$package_name"

mkdir -p "$settings" "$package_dir" "$source_dir/Avalonia/bin"
lazbuild=("$lazarus_dir/lazbuild" "--lazarusdir=$lazarus_dir" "--pcp=$settings" --ws=gtk2)
"${lazbuild[@]}" --add-package-link "$lazarus_dir/components/lazreport/source/lazreport.lpk"
"${lazbuild[@]}" --quiet "$source_dir/Avalonia/ReportBridge.lpi"
chmod +x "$source_dir/Avalonia/bin/ReportBridge"
cp -r "$source_dir/languages" "$source_dir/Avalonia/bin/"

dotnet publish "$source_dir/Avalonia/ChequeWorkbench.Avalonia.csproj" -c Release -r linux-x64 \
    --self-contained -o "$package_dir" -p:AssemblyName="$package_name" \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false

install -m 0755 "$source_dir/Avalonia/bin/ReportBridge" "$package_dir/ReportBridge"
cp -r "$source_dir/languages" "$package_dir/"
cp "$source_dir/LICENSE" "$package_dir/"
cp -r "$source_dir/licenses" "$package_dir/"
cp "$source_dir/Avalonia/README.md" "$package_dir/README.md"
cp "$source_dir/examples/template-example.lrf" "$package_dir/"

tar -czf "$output_dir/$package_name.tar.gz" --directory "$output_dir" "$package_name"
