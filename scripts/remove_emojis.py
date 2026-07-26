#!/usr/bin/env python3
"""Remove all emoji characters from project source files."""

import os
import re
import glob

# Comprehensive emoji regex pattern
# Matches most common emoji characters including:
# - Emoticons (😀-🙏)
# - Symbols (🔒-🔟)
# - Dingbats (✀-➿)
# - Transport (🚀-🏁)
# - Flags (🇦-🇿)
# - Misc symbols (©, ®, ™, etc.)
# - Variant selector (️)
emoji_pat = re.compile(
    '['
    '\U0001F300-\U0001FAFF'  # Misc Symbols and Pictographs through Emoticons
    '\U0001F600-\U0001F64F'  # Emoticons
    '\U0001F680-\U0001F6FF'  # Transport and Map
    '\U0001F1E0-\U0001F1FF'  # Flags
    '\U00002600-\U000027BF'  # Misc symbols
    '\U00002702-\U000027B0'  # Dingbats
    '\U000024C2-\U0001F251'  # Enclosed characters
    '\U00002300-\U000023FF'  # Misc technical
    '\U00002580-\U000025FF'  # Block elements
    '\U00002B00-\U00002BFF'  # Misc Symbols and Arrows
    '\U00002000-\U0000206F'  # General punctuation (some)
    '\U00002100-\U0000214F'  # Letterlike Symbols
    '\U00002190-\U000021FF'  # Arrows
    '\U0000FE0F'             # Variation Selector-16
    '\U0000203C'             # ‼
    '\U00002049'             # ⁉
    '\U00002122'             # ™
    '\U00002139'             # ℹ
    '\U00002194-\U00002199'  # Arrows
    '\U000021A9\U000021AA'   # ↩↪
    '\U0000231A\U0000231B'   # ⌚⌛
    '\U00002328'             # ⌨
    '\U000023CF'             # ⏏
    '\U000023E9-\U000023F3'  # ⏩-⏳
    '\U000023F8-\U000023FA'  # ⏸-⏺
    '\U000024C2'             # Ⓜ
    '\U000025AA\U000025AB'   # ▪▫
    '\U000025B6'             # ▶
    '\U000025C0'             # ◀
    '\U000025FB-\U000025FE'  # ◻◼◽◾
    '\U00002600-\U000026FF'  # ☀-⛿
    '\U00002700-\U000027BF'  # ✀-➿
    '\U00002934\U00002935'   # ⤴⤵
    '\U00002B05-\U00002B07'  # ⬅⬆⬇
    '\U00002B1B\U00002B1C'   # ⬛⬜
    '\U00002B50'             # ⭐
    '\U00002B55'             # ⭕
    '\U00003030'             # 〰
    '\U0000303D'             # 〽
    '\U00003297'             # 🈗
    '\U00003299'             # 🈙
    ']'
)

# Files to process
file_patterns = [
    'src/PayGuard.Web/wwwroot/app/*.js',
    'src/PayGuard.AdminApi/wwwroot/admin/*.js',
    'src/PayGuard.Mobile/src/**/*.ts',
    'src/PayGuard.Mobile/src/**/*.tsx',
]

count = 0
total_removed = 0

for pattern in file_patterns:
    for fp in glob.glob(pattern, recursive=True):
        try:
            with open(fp, 'r', encoding='utf-8') as f:
                content = f.read()

            # Find all emojis (for reporting)
            found = emoji_pat.findall(content)
            if not found:
                continue

            # Remove emojis
            new_content = emoji_pat.sub('', content)
            
            # Count unique emojis removed
            unique = sorted(set(found))
            removed_count = len(found)
            
            with open(fp, 'w', encoding='utf-8') as f:
                f.write(new_content)

            count += 1
            total_removed += removed_count
            print(f'  [{removed_count:3d} removed] {fp}')
            for e in unique:
                print(f'    - {repr(e)}')

        except Exception as e:
            print(f'  ERROR: {fp}: {e}')

print(f'\nDone! Processed {count} files, removed {total_removed} emoji occurrences.')
