#!/usr/bin/env bash
# Generate docs/ui/MOBILE_UI_IMPLEMENTATION.md from mobile app source files
set -euo pipefail

OUTPUT="docs/ui/MOBILE_UI_IMPLEMENTATION.md"
BASE="src/PayGuard.Mobile"

echo '# PayGuard Mobile App — Full UI Implementation' > "$OUTPUT"
echo '' >> "$OUTPUT"
echo '> **Generated:** July 27, 2026' >> "$OUTPUT"
echo '> **Total:** 59 TypeScript/TSX files, ~3,542 lines' >> "$OUTPUT"
echo '> **Purpose:** Complete reference for re-implementing the React Native mobile app (PayGuard.Mobile) if lost or corrupted.' >> "$OUTPUT"
echo '' >> "$OUTPUT"
echo '---' >> "$OUTPUT"
echo '' >> "$OUTPUT"

# Find all mobile source files and append them in order
find "$BASE" -type f \( -name "*.ts" -o -name "*.tsx" -o -name "*.js" -o -name "*.jsx" -o -name "*.css" \) \
  ! -path "*/node_modules/*" ! -path "*/android/*" ! -path "*/ios/*" \
  | sort | while read -r file; do
    relative_path="${file#$BASE/}"
    ext="${file##*.}"
    echo "## File: $relative_path" >> "$OUTPUT"
    echo '' >> "$OUTPUT"
    echo '```'"$ext" >> "$OUTPUT"
    cat "$file" >> "$OUTPUT"
    echo '' >> "$OUTPUT"
    echo '```' >> "$OUTPUT"
    echo '' >> "$OUTPUT"
done

echo '---' >> "$OUTPUT"
echo '' >> "$OUTPUT"
echo '**End of PayGuard Mobile App — Full UI Implementation**' >> "$OUTPUT"

echo "Generated: $(wc -l < "$OUTPUT") lines"
