#!/usr/bin/env python3
"""Builds the data folder the Go server reads at start from the copies this PC still has, for when the original client is gone.

    python tools/make-standin-client.py [output folder]      default: local-runtime/standin-client (not in Git)

Good for running the server and playing. It holds no pictures, so tools/prepare-art-cache.py still needs the original
client. Everything is the original's except two tables, object/itemCFG.py and object/commodityCFG.py, which are put
together again; what they lack is the picture number of most items, the item's own ID stands in for it.
"""
import json
import pathlib
import re
import shutil
import sys

repo = pathlib.Path(__file__).resolve().parent.parent
out = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else repo / "local-runtime/standin-client"
assets = repo / "client/Assets/StreamingAssets"
config = repo / "local-runtime/legacy-client/config"
maps = assets / "LocalMaps"
for needed in (config / "Commodity.ini", maps / "mapDesc.py", maps / "mapElem.py"):
    if not needed.is_file():
        sys.exit(f"cannot build the stand-in data folder: {needed} is missing")

shutil.copytree(config, out / "config", dirs_exist_ok=True)
shutil.copytree(maps, out / "map", dirs_exist_ok=True, ignore=shutil.ignore_patterns("*.meta", "mapElem.py"))
(out / "object/mapElem").mkdir(parents=True, exist_ok=True)
shutil.copy(maps / "mapElem.py", out / "object/mapElem/mapElem.py")

pets = json.loads((repo / "server/data/qqt_pet_catalog.json").read_text(encoding="utf-8"))
links = {link["item_id"]: link for table in ("card_links", "skill_books", "foods") for link in pets[table]}
shop = (config / "Commodity.ini").read_bytes().decode("gbk")
version = re.search(r"version = (\d+)", shop).group(1)
offers = re.findall(r"COMMODITYID = (\d+)\s+COMMODITYNAME = (.*?)[\r\n]+COMMODITYTYPE = (\d+)[\s\S]*?ITEM\.1\.ID = (\d+)", shop)
shop_type = {int(item): int(kind) for _, _, kind, item in offers}
types = dict(platform=0x201, card=0x202, item=0x203, kubi=0x204, forge=0x205, bomb=0x301, huanying=0x302, footprint=0x303,
             bg=0x304, frame=0x304, enter=0x304, namecard=0x305, namecardbound=0x305, thadorn=0x401, cap=0x401, hair=0x401,
             eye=0x402, mouth=0x402, fpack=0x403, npack=0x403, ear=0x404, cladorn=0x404, food=0x501, skill=0x502, petcard=0x503)

items = {}
for item in json.loads((assets / "Catalogs/item-id-catalog.json").read_text(encoding="utf-8")):
    if "object/itemCFG.py" not in item["source_files"]:
        continue
    number, link = item["id"], links.get(item["id"], {})
    category = next((c for c in item["categories"] if types.get(c) == shop_type.get(number, -1)), item["categories"][0])
    items[number] = (category, link.get("resource_id", number), item["name"], link.get("description", item.get("description", "")))
for _, name, kind, item in offers:  # the two cards the local server adds are in no catalog
    items.setdefault(int(item), (next(c for c, t in types.items() if t == int(kind)), int(item), name, ""))


def write_table(name, rows):
    def text(value):
        return value.replace("'", "’").replace("\n", " ")
    lines = [f"version = {version}", f"{name} = {{"]
    lines += [f"{key}:('{category}', {picture}, '{text(title)}', '{text(about)}')," for key, (category, picture, title, about) in rows]
    (out / f"object/{name.replace('List', 'CFG')}.py").write_bytes("\n".join(lines + ["}"]).encode("gbk", "replace"))


write_table("itemList", sorted(items.items()))
write_table("commodityList", [(int(number), (*items[int(item)][:2], name, "")) for number, name, _, item in offers])
print(f"{out}: {len(items)} items, {len(offers)} shop offers")
