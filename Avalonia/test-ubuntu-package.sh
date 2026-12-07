#!/usr/bin/env bash
set -euo pipefail

archive="$(realpath "$1")"
work="$(mktemp -d)"
queue=""
trap 'if [[ -n "$queue" ]]; then sudo lpadmin -x "$queue" || true; fi; rm -rf -- "$work"' EXIT
tar -xzf "$archive" -C "$work"
package="$work/ChequeWorkbench-Avalonia-ubuntu-x64"

sudo systemctl start cups
model="$(lpinfo -m | awk '$1 ~ /\/CUPS-PDF_opt\.ppd$/ && !found { print $1; found=1 }')"
test -n "$model"
queue="ChequeTestPDF-$$"
sudo lpadmin -p "$queue" -E -v cups-pdf:/ -m "$model" -o PageSize=A4
export LPDEST="$queue"
mkdir -p "$HOME/PDF"

jq -n --arg destination "$work/preview.png" '{
  operation: "prepare-preview", layout: "", destination: $destination,
  chequeDate: "2026-12-07", stubDate: "2026-12-07", payee: "預覽測試",
  stubPayee: "預覽測試", memo: "備註測試", amount: 1200, amountWords: "壹仟貳佰元整", extra: {}
}' > "$work/preview-request.json"
xvfb-run -a "$package/ReportBridge" "$work/preview-request.json" "$work/preview-response.json"
cat "$work/preview-response.json"
jq -e '.width >= 594 and .width <= 596 and .height >= 841 and .height <= 843
  and any(.fields[]; .value == "預覽測試") and any(.fields[]; .value == "備註測試")' "$work/preview-response.json"

jq --arg layout "$package/template-example.lrf" --arg destination "$work/custom.png" \
    '.layout = $layout | .destination = $destination | .extra = {REFERENCE: "UBUNTU-TEST", DATE_DUE: "2026-12-10"}' \
    "$work/preview-request.json" > "$work/custom-request.json"
xvfb-run -a "$package/ReportBridge" "$work/custom-request.json" "$work/custom-response.json"
jq -e 'any(.fields[]; .value == "UBUNTU-TEST")' "$work/custom-response.json"

jq '.operation = "print" | .destination = ""' "$work/preview-request.json" > "$work/print-request.json"
timeout 40s xvfb-run -a bash -e -c '
  "$1/ReportBridge" "$2/print-request.json" "$2/print-response.json" &
  printer=$!
  window="$(timeout 20s xdotool search --sync --onlyvisible --limit 1 --name "^列印$")"
  xdotool windowfocus --sync "$window"
  xdotool key Return
  wait "$printer"
' bash "$package" "$work"
jq -e '.printed == true' "$work/print-response.json"

pdf=""
for _ in {1..30}; do
    pdf="$(find "$HOME/PDF" -maxdepth 1 -type f -name '*.pdf' -newer "$work/print-request.json" -print -quit)"
    if [[ -n "$pdf" ]] && pdfinfo "$pdf" > "$work/pdf-info.txt" 2>/dev/null; then
        break
    fi
    sleep 1
done
test -n "$pdf"
awk '/^Pages:/ {one=($2==1)} /^Page size:/ {a4=($3>594 && $3<597 && $5>840 && $5<843)} END {exit !(one && a4)}' "$work/pdf-info.txt"
pdftoppm -singlefile -scale-to 1200 -gray "$pdf" "$work/print"
/usr/bin/python3 - "$work/preview.png" "$work/custom.png" "$work/print.pgm" <<'PY'
from PIL import Image
from sys import argv

for name in argv[1:]:
    with Image.open(name) as image:
        assert image.convert("L").getextrema()[0] < 100, f"Blank page: {name}"

# Expected field origins in millimetres from the physical upper-left A4 corner.
fields = {
    "stub date": (122.32, 16.45), "stub payee": (111.65, 16.45),
    "stub amount": (93.00, 16.65), "stub memo": (74.00, 16.68),
    "cheque date": (128.59, 159.03), "cheque payee": (123.59, 95.44),
    "amount in words": (114.38, 95.44), "numeric amount": (105.12, 95.44),
}
for name in (argv[1], argv[3]):
    with Image.open(name) as image:
        grayscale = image.convert("L")
        sx, sy = image.width / 210, image.height / 297
        for field, (x, y) in fields.items():
            area = (round((x - .3) * sx), round((y - .3) * sy),
                    round((x + 7.2) * sx), round((y + 4.5) * sy))
            assert grayscale.crop(area).getextrema()[0] < 150, f"Missing {field} at A4 coordinates in {name}"
PY

if ! timeout 170s xvfb-run -a bash -e -c '
  DOTNET_TieredCompilation=0 "$1/ChequeWorkbench-Avalonia-ubuntu-x64" --data-directory "$2/data" > "$2/desktop.log" 2>&1 &
  app=$!
  trap "kill $app 2>/dev/null || true" EXIT
  window="$(timeout 150s xdotool search --sync --onlyvisible --limit 1 --name ".")"
  title="$(xdotool getwindowname "$window")"
  [[ "$title" == "印支票 · v"* ]]
  for _ in {1..30}; do
      if [[ -s "$2/data/cheques.sqlite3" ]]; then exit 0; fi
      sleep 0.25
  done
  exit 1
' bash "$package" "$work"; then
    cat "$work/desktop.log"
    exit 1
fi
echo "PASS: Ubuntu desktop startup, native preview, custom template and one-page A4 PDF"
