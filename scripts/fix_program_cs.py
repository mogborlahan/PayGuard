"""Fix the C# string escaping in Program.cs files.

The issue: the system_configurations INSERT line has \\\"\" (backslash-backslash-quote-quote)
which in C# is interpreted as: \\ (escaped backslash = \), \" (escaped quote = "),
then " ends the string. This is a C# syntax error.

The fix: change \\\"\" to \\\" (just a C#-escaped quote).
In the FILE, this means replacing the 10-character sequence:
  \ \ " " I d " \ \ "
with the 6-character sequence:
  \ " I d \ "
"""

import os

def fix_file(filepath: str) -> bool:
    """Fix the broken C# string escaping in the given file."""
    with open(filepath, 'r', encoding='utf-8') as f:
        content = f.read()
    
    # The broken pattern in the file:
    # \ \ " " I d " \ \ "
    # (two backslashes, two double-quotes, Id, double-quote, two backslashes, double-quote)
    # This appears as: \\\"\"Id\"\\\" in the file
    #
    # The correct pattern should be:
    # \ " I d \ "
    # (backslash, double-quote, Id, backslash, double-quote)
    # This appears as: \"Id\" in the file
    
    # Fix the column names in the INSERT
    # Original: (\\\"\"Id\"\\\", \\\"\"Key\"\\\", ...)
    # Fixed: (\"Id\", \"Key\", ...)
    
    old = '("\\\'\\\'\\"\\"Id\\"\\"\\\'\\\', \\\'\\\'\\"\\"Key\\"\\"\\\'\\\', \\\'\\\'\\"\\"Value\\"\\"\\\'\\\', \\\'\\\'\\"\\"Description\\"\\"\\\'\\\', \\\'\\\'\\"\\"CreatedAt\\"\\"\\\'\\\', \\\'\\\'\\"\\"UpdatedAt\\"\\"\\\'\\\')'
    # Actually let me just use simple string patterns
    
    changes = 0
    
    # Pattern 1: The column list in the INSERT
    # Looking for: \\\"\"Id\"\\\", \\\"\"Key\"\\\"
    # Replace with: \"Id\", \"Key\"
    pattern1_old = '\\\\\\"\\"Id\\"\\\\\\", \\\\\\"\\"Key\\"\\\\\\", \\\\\\"\\"Value\\"\\\\\\", \\\\\\"\\"Description\\"\\\\\\", \\\\\\"\\"CreatedAt\\"\\\\\\", \\\\\\"\\"UpdatedAt\\"\\\\\\"'
    # Wait, this is already in Python string escaping. Let me be careful.
    
    # In the file, the literal characters for \\\"\"Id\"\\\" are:
    # \ (0x5C), \ (0x5C), " (0x22), " (0x22), I, d, " (0x22), \ (0x5C), \ (0x5C), " (0x22)
    
    # In Python string literal:
    # \\ represents a single backslash
    # \" represents a double-quote
    
    # So for file chars: \ \ " " I d " \ \ "
    # Python string: "\\\\\\\"\\\"Id\\\"\\\\\\\""
    #               \\  \\  \"  \"  I d \"  \\  \\  \"
    
    # Replace with: \ " I d \ "
    # Python string: "\\\"Id\\\""
    
    print(f"File length: {len(content)} chars")
    
    # Let me use a different approach - find the exact substring position
    # Search for the keyword INSERT INTO admin.system_configurations and fix from there
    
    idx = content.find('INSERT INTO admin.system_configurations (')
    if idx < 0:
        print(f"No INSERT statement found in {filepath}")
        return False
    
    print(f"Found INSERT at position {idx}")
    
    # Read a few characters after the INSERT to see the exact bytes
    snippet = content[idx:idx+300]
    print(f"Snippet: {repr(snippet[:200])}")
    
    # The broken columns pattern in the file
    old_cols = '\\\\\\"\\"Id\\"\\\\\\", \\\\\\"\\"Key\\"\\\\\\", \\\\\\"\\"Value\\"\\\\\\", \\\\\\"\\"Description\\"\\\\\\", \\\\\\"\\"CreatedAt\\"\\\\\\", \\\\\\"\\"UpdatedAt\\"\\\\\\"'
    
    # Wait, let me think about this differently.
    # The file contains literal characters. When I see \\\"\" in the file:
    # - The read tool showed: \\\"\"Id\"\\\"
    # - These are LITERAL characters in the file
    # - Character-by-character: \, \, ", ", I, d, ", \, \, "
    
    # In a Python string that represents these file characters:
    # - \ in file → \\ in Python string
    # - " in file → \" in Python string (or use single-quote delimited strings)
    
    # So file chars: \ \ " " I d " \ \ "
    # In Python (single-quoted string): '\\\\\\"\\"Id\\"\\\\\\"'
    #   \\ → \ (x2)
    #   \" → " (x2)
    #   Id → Id
    #   \" → "
    #   \\ → \ (x2)
    #   \" → "
    
    # OK let me just use a simpler approach: find the exact position and read raw bytes
    raw = content.encode('utf-8')
    
    # Find the position of the columns pattern within the insert
    insert_text = "INSERT INTO admin.system_configurations "
    insert_pos = raw.find(insert_text.encode('utf-8'))
    
    if insert_pos < 0:
        print("Could not find INSERT")
        return False
    
    # Read about 200 bytes after the insert to find the columns
    after_insert = raw[insert_pos:insert_pos+300]
    
    # Find the opening parenthesis
    paren_pos = after_insert.find(b'(')
    if paren_pos < 0:
        print("Could not find opening paren")
        return False
    
    col_start = insert_pos + paren_pos
    
    # Read the column pattern
    cols_raw = raw[col_start:col_start+200]
    print(f"Columns raw bytes: {cols_raw[:150]}")
    
    # Now I need to construct the correct replacement.
    # The current columns in the file look like: (\\\\\"\"Id\"\\\\\", ...)
    # Which in bytes is: ( \ \ " " I d " \ \ " , ...)
    # Need to change to: ( \"Id\", ...)
    # Which in bytes is: ( \ " I d " , ...)
    
    # Find the pattern \\\\\"\"Id\"\\\\\\" in the bytes
    # Pattern bytes: 5C 5C 22 22 49 64 22 5C 5C 22
    pattern_bytes = bytes([0x5C, 0x5C, 0x22, 0x22, 0x49, 0x64, 0x22, 0x5C, 0x5C, 0x22])
    
    # Replacement bytes: \ " I d \ " = 5C 22 49 64 5C 22
    replace_bytes = bytes([0x5C, 0x22, 0x49, 0x64, 0x5C, 0x22])
    
    # Also fix Key, Value, Description, CreatedAt, UpdatedAt
    replacements = {
        bytes([0x5C, 0x5C, 0x22, 0x22, 0x49, 0x64, 0x22, 0x5C, 0x5C, 0x22]):  # \\\\\"\"Id\"\\\\"
            bytes([0x5C, 0x22, 0x49, 0x64, 0x5C, 0x22]),  # \"Id\"
        bytes([0x5C, 0x5C, 0x22, 0x22, 0x4B, 0x65, 0x79, 0x22, 0x5C, 0x5C, 0x22]):  # \\\\\"\"Key\"\\\\"
            bytes([0x5C, 0x22, 0x4B, 0x65, 0x79, 0x5C, 0x22]),  # \"Key\"
        bytes([0x5C, 0x5C, 0x22, 0x22, 0x56, 0x61, 0x6C, 0x75, 0x65, 0x22, 0x5C, 0x5C, 0x22]):  # \\\\\"\"Value\"\\\\"
            bytes([0x5C, 0x22, 0x56, 0x61, 0x6C, 0x75, 0x65, 0x5C, 0x22]),  # \"Value\"
        bytes([0x5C, 0x5C, 0x22, 0x22, 0x44, 0x65, 0x73, 0x63, 0x72, 0x69, 0x70, 0x74, 0x69, 0x6F, 0x6E, 0x22, 0x5C, 0x5C, 0x22]):  # \\\\\"\"Description\"\\\\"
            bytes([0x5C, 0x22, 0x44, 0x65, 0x73, 0x63, 0x72, 0x69, 0x70, 0x74, 0x69, 0x6F, 0x6E, 0x5C, 0x22]),  # \"Description\"
        bytes([0x5C, 0x5C, 0x22, 0x22, 0x43, 0x72, 0x65, 0x61, 0x74, 0x65, 0x64, 0x41, 0x74, 0x22, 0x5C, 0x5C, 0x22]):  # \\\\\"\"CreatedAt\"\\\\"
            bytes([0x5C, 0x22, 0x43, 0x72, 0x65, 0x61, 0x74, 0x65, 0x64, 0x41, 0x74, 0x5C, 0x22]),  # \"CreatedAt\"
        bytes([0x5C, 0x5C, 0x22, 0x22, 0x55, 0x70, 0x64, 0x61, 0x74, 0x65, 0x64, 0x41, 0x74, 0x22, 0x5C, 0x5C, 0x22]):  # \\\\\"\"UpdatedAt\"\\\\"
            bytes([0x5C, 0x22, 0x55, 0x70, 0x64, 0x61, 0x74, 0x65, 0x64, 0x41, 0x74, 0x5C, 0x22]),  # \"UpdatedAt\"
    }
    
    for old_bytes, new_bytes in replacements.items():
        count = raw.count(old_bytes)
        if count > 0:
            raw = raw.replace(old_bytes, new_bytes)
            changes += count
            print(f"Replaced pattern {old_bytes!r} -> {new_bytes!r} ({count} occurrences)")
    
    if changes > 0:
        with open(filepath, 'wb') as f:
            f.write(raw)
        print(f"Total: {changes} replacements made in {filepath}")
        return True
    else:
        print(f"No changes needed in {filepath}")
        return False


if __name__ == '__main__':
    base = r'C:\source\repos\PayGuard'
    
    web_path = os.path.join(base, 'src', 'PayGuard.Web', 'Program.cs')
    admin_path = os.path.join(base, 'src', 'PayGuard.AdminApi', 'Program.cs')
    
    web_fixed = fix_file(web_path)
    admin_fixed = fix_file(admin_path)
    
    if web_fixed or admin_fixed:
        print("\nFix applied successfully!")
    else:
        print("\nNo fixes were needed - files might already be correct")
