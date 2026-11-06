with open("src/PayGuard.Web/wwwroot/app/transactions.js", "r", encoding="utf-8", errors="ignore") as f:
    content = f.read()

# The actual pattern in the file (with & HTML entity - literal &)
old = "verifyDispatchCodeBtn\" onclick=\"verifyAndConfirmDispatch(\\'+id+\\')\"> Verify & Dispatch</button>'+\\n                '<button class=\"btn btn-sm btn-outline\" onclick=\"closeModal()\">Cancel</button>'+\\n            '</div>"
new = "verifyDispatchCodeBtn\" onclick=\"verifyAndConfirmDispatch(\\'+id+\\')\"> Verify code</button>'+\\n                '<button class=\"btn btn-sm btn-outline\" onclick=\"closeModal()\">Cancel</button>'+\\n            '</div>"

if old in content:
    content = content.replace(old, new)
    print("Replaced button text")
else:
    print("Old text not found!")
    idx = content.find("verifyDispatchCodeBtn")
    if idx >= 0:
        print("Found at:", idx)
        print(repr(content[idx:idx+220]))

with open("src/PayGuard.Web/wwwroot/app/transactions.js", "w", encoding="utf-8") as f:
    f.write(content)