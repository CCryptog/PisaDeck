"""Build the offline lookup table from HearthstoneJSON zhCN/cards.json."""
import json
import sys
import urllib.request
from pathlib import Path

source = "https://api.hearthstonejson.com/v1/latest/zhCN/cards.json"
with (open(sys.argv[1], "rb") if len(sys.argv) > 1 else urllib.request.urlopen(source, timeout=60)) as f:
    cards = json.load(f)
rows = []
for card in cards:
    if card.get("type") not in {"MINION", "SPELL", "WEAPON", "LOCATION", "HERO", "HERO_POWER"}:
        continue
    if not card.get("collectible") and card.get("set") in {"BATTLEGROUNDS", "LETTUCE"}:
        continue
    name = " ".join(card.get("name", "").split()) or card["id"]
    rows.append(f"{card['dbfId']}\t{card['id']}\t{card.get('cost', '')}\t{name}\n")
if len(rows) < 5000:
    raise ValueError("Incomplete catalog")
target = Path(__file__).resolve().parents[1] / "PisaDeck" / "cards.tsv"
target.write_text("".join(sorted(rows)), encoding="utf-8", newline="\n")
print(len(rows), "cards")
