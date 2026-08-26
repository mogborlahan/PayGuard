#!/usr/bin/env python3
"""Capture FULL raw ARI StasisStart/ChannelDestroyed JSON for diagnosis."""
import asyncio
import json
import sys

try:
    import websockets
except ImportError:
    print("NO_WEBSOCKETS")
    sys.exit(2)

URL = "ws://localhost:8088/ari/events?api_key=payguard:payguard_ari_dev&app=payguard&subscribeAll=true"


async def main():
    async with websockets.connect(URL) as ws:
        print("connected", flush=True)
        try:
            while True:
                raw = await asyncio.wait_for(ws.recv(), timeout=40)
                try:
                    evt = json.loads(raw)
                except Exception:
                    continue
                t = evt.get("type", "")
                if t in ("StasisStart", "ChannelDestroyed", "StasisEnd"):
                    print("=== FULL EVENT:", t, flush=True)
                    print(json.dumps(evt, indent=1), flush=True)
        except asyncio.TimeoutError:
            print("timeout", flush=True)


asyncio.run(main())
