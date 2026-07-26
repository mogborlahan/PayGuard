"""Fix the broken C# string escaping in Program.cs.

The parameterized INSERT uses a regular C# string "..." where the column names 
have two double-quotes with backslash escapes like \\"\\"Id\\" which is WRONG.
In a regular C# string, \\ -> \ and \" -> " are the escapes.
So \\" -> produces \" in the string, and " ends the string!

The fix: replace the pattern \\\\"\\"Id\\"\\\\" with \\"Id\\" 
(because in C#: \\ -> \, \" -> " gives the runtime string "Id")
"""

import os

def fix_file(filepath: str) -> bool:
    with open(filepath, 'rb') as f:
        content = f.read()
    
    original_len = len(content)
    
    # The broken pattern in file bytes for \\\\"\\"Id\\"\\\\" is:
    # 5C 5C 22 22 49 64 22 5C 5C 22
    broken_id = bytes([0x5C, 0x5C, 0x22, 0x22, 0x49, 0x64, 0x22, 0x5C, 0x5C, 0x22])
    # The correct pattern: \\"Id\\" is: 5C 22 49 64 5C 22
    fixed_id = bytes([0x5C, 0x22, 0x49, 0x64, 0x5C, 0x22])
    
    # Broken \\"\\"Key\\"\\\\"
    broken_key = bytes([0x5C, 0x5C, 0x22, 0x22, 0x4B, 0x65, 0x79, 0x22, 0x5C, 0x5C, 0x22])
    fixed_key = bytes([0x5C, 0x22, 0x4B, 0x65, 0x79, 0x5C, 0x22])
    
    # Broken \\"\\"Value\\"\\\\"
    broken_value = bytes([0x5C, 0x5C, 0x22, 0x22, 0x56, 0x61, 0x6C, 0x75, 0x65, 0x22, 0x5C, 0x5C, 0x22])
    fixed_value = bytes([0x5C, 0x22, 0x56, 0x61, 0x6C, 0x75, 0x65, 0x5C, 0x22])
    
    # Broken \\"\\"Description\\"\\\\"
    broken_desc_c = bytes([0x5C, 0x5C, 0x22, 0x22, 0x44, 0x65, 0x73, 0x63, 0x72, 0x69, 0x70, 0x74, 0x69, 0x6F, 0x6E, 0x22, 0x5C, 0x5C, 0x22])
    fixed_desc_c = bytes([0x5C, 0x22, 0x44, 0x65, 0x73, 0x63, 0x72, 0x69, 0x70, 0x74, 0x69, 0x6F, 0x6E, 0x5C, 0x22])
    
    # Broken \\"\\"CreatedAt\\"\\\\"
    broken_created = bytes([0x5C, 0x5C, 0x22, 0x22, 0x43, 0x72, 0x65, 0x61, 0x74, 0x65, 0x64, 0x41, 0x74, 0x22, 0x5C, 0x5C, 0x22])
    fixed_created = bytes([0x5C, 0x22, 0x43, 0x72, 0x65, 0x61, 0x74, 0x65, 0x64, 0x41, 0x74, 0x5C, 0x22])
    
    # Broken \\"\\"UpdatedAt\\"\\\\"
    broken_updated = bytes([0x5C, 0x5C, 0x22, 0x22, 0x55, 0x70, 0x64, 0x61, 0x74, 0x65, 0x64, 0x41, 0x74, 0x22, 0x5C, 0x5C, 0x22])
    fixed_updated = bytes([0x5C, 0x22, 0x55, 0x70, 0x64, 0x61, 0x74, 0x65, 0x64, 0x41, 0x74, 0x5C, 0x22])
    
    # Broken ON CONFLICT pattern: (\\"\\"Key\\"\\\\")
    broken_conflict = bytes([0x5C, 0x5C, 0x22, 0x22, 0x4B, 0x65, 0x79, 0x22, 0x5C, 0x5C, 0x22])
    fixed_conflict = bytes([0x5C, 0x22, 0x4B, 0x65, 0x79, 0x5C, 0x22])
    
    replacements = [
        (broken_id, fixed_id),
        (broken_key, fixed_key),
        (broken_value, fixed_value),
        (broken_desc_c, fixed_desc_c),
        (broken_created, fixed_created),
        (broken_updated, fixed_updated),
    ]
    
    changes = 0
    for broken, fixed in replacements:
        count = content.count(broken)
        if count > 0:
            content = content.replace(broken, fixed)
            changes += count
            print(f"  Replaced pattern ({count}x): {broken[:4].hex()}... -> {fixed[:2].hex()}...")
    
    # Also fix the ON CONFLICT clause
    # The conflict clause: \\"\\"Key\\"\\\\"
    # Should be: \\"Key\\"
    count_conflict = content.count(broken_conflict)
    if count_conflict > 0:
        content = content.replace(broken_conflict, fixed_conflict)
        changes += count_conflict
        print(f"  Fixed ON CONFLICT ({count_conflict}x)")
    
    # Also check for the simple double-quote pattern ""Key"" (no backslashes)
    # This would be broken in regular C# strings too
    simple_broken_key = bytes([0x22, 0x22, 0x4B, 0x65, 0x79, 0x22, 0x22])
    simple_broken_conflict = bytes([0x22, 0x22, 0x4B, 0x65, 0x79, 0x22, 0x22])
    # These would be: ""Key"" which breaks a regular C# string
    # Fix to: \\"Key\\" → 5C 22 4B 65 79 5C 22
    fixed_simple_key = bytes([0x5C, 0x22, 0x4B, 0x65, 0x79, 0x5C, 0x22])
    
    count_simple = content.count(simple_broken_key)
    if count_simple > 0:
        content = content.replace(simple_broken_key, fixed_simple_key)
        changes += count_simple
        print(f"  Fixed simple double-quote key pattern ({count_simple}x)")
    
    # Also fix simple ""Id"" pattern
    simple_broken_id = bytes([0x22, 0x22, 0x49, 0x64, 0x22, 0x22])
    fixed_simple_id = bytes([0x5C, 0x22, 0x49, 0x64, 0x5C, 0x22])
    count_simple_id = content.count(simple_broken_id)
    if count_simple_id > 0:
        content = content.replace(simple_broken_id, fixed_simple_id)
        changes += count_simple_id
        print(f"  Fixed simple double-quote Id pattern ({count_simple_id}x)")
    
    # Fix simple ""Value"" pattern
    simple_broken_value = bytes([0x22, 0x22, 0x56, 0x61, 0x6C, 0x75, 0x65, 0x22, 0x22])
    fixed_simple_value = bytes([0x5C, 0x22, 0x56, 0x61, 0x6C, 0x75, 0x65, 0x5C, 0x22])
    count_simple_val = content.count(simple_broken_value)
    if count_simple_val > 0:
        content = content.replace(simple_broken_value, fixed_simple_value)
        changes += count_simple_val
        print(f"  Fixed simple double-quote Value pattern ({count_simple_val}x)")
    
    # Fix simple ""Description"" pattern
    simple_broken_desc = bytes([0x22, 0x22, 0x44, 0x65, 0x73, 0x63, 0x72, 0x69, 0x70, 0x74, 0x69, 0x6F, 0x6E, 0x22, 0x22])
    fixed_simple_desc = bytes([0x5C, 0x22, 0x44, 0x65, 0x73, 0x63, 0x72, 0x69, 0x70, 0x74, 0x69, 0x6F, 0x6E, 0x5C, 0x22])
    count_simple_desc = content.count(simple_broken_desc)
    if count_simple_desc > 0:
        content = content.replace(simple_broken_desc, fixed_simple_desc)
        changes += count_simple_desc
        print(f"  Fixed simple double-quote Description pattern ({count_simple_desc}x)")
    
    # Fix simple ""CreatedAt"" pattern
    simple_broken_created = bytes([0x22, 0x22, 0x43, 0x72, 0x65, 0x61, 0x74, 0x65, 0x64, 0x41, 0x74, 0x22, 0x22])
    fixed_simple_created = bytes([0x5C, 0x22, 0x43, 0x72, 0x65, 0x61, 0x74, 0x65, 0x64, 0x41, 0x74, 0x5C, 0x22])
    count_simple_created = content.count(simple_broken_created)
    if count_simple_created > 0:
        content = content.replace(simple_broken_created, fixed_simple_created)
        changes += count_simple_created
        print(f"  Fixed simple double-quote CreatedAt pattern ({count_simple_created}x)")
    
    # Fix simple ""UpdatedAt"" pattern
    simple_broken_updated = bytes([0x22, 0x22, 0x55, 0x70, 0x64, 0x61, 0x74, 0x65, 0x64, 0x41, 0x74, 0x22, 0x22])
    fixed_simple_updated = bytes([0x5C, 0x22, 0x55, 0x70, 0x64, 0x61, 0x74, 0x65, 0x64, 0x41, 0x74, 0x5C, 0x22])
    count_simple_updated = content.count(simple_broken_updated)
    if count_simple_updated > 0:
        content = content.replace(simple_broken_updated, fixed_simple_updated)
        changes += count_simple_updated
        print(f"  Fixed simple double-quote UpdatedAt pattern ({count_simple_updated}x)")
    
    if changes > 0:
        with open(filepath, 'wb') as f:
            f.write(content)
        print(f"✅ {os.path.basename(filepath)}: {changes} replacements made ({len(content)} bytes, was {original_len})")
        return True
    else:
        print(f"❌ {os.path.basename(filepath)}: No patterns found to fix")
        return False


if __name__ == '__main__':
    base = r'C:\source\repos\PayGuard'
    
    web_path = os.path.join(base, 'src', 'PayGuard.Web', 'Program.cs')
    admin_path = os.path.join(base, 'src', 'PayGuard.AdminApi', 'Program.cs')
    
    print(f"Fixing {web_path}...")
    web_fixed = fix_file(web_path)
    print()
    print(f"Fixing {admin_path}...")
    admin_fixed = fix_file(admin_path)
    print()
    
    if web_fixed or admin_fixed:
        print("✅ Fix applied - try building now")
    else:
        print("❌ No fixes applied")
