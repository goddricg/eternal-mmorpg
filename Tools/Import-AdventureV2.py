"""Verify the complete 008-B2A delivery in memory before copying only approved runtime files."""
import argparse
import hashlib
import io
import json
from pathlib import Path
import zipfile
from PIL import Image

ROOT = Path(__file__).resolve().parents[1] / "Client/Assets/Resources/Adventure_Male_001"
PREFIX = "Characters/Adventure_Male_001_v2/"
HASHES = {
    ".zip": "33F20DAECB65126A3498E4B3B635BBF77E8CE5B7084D42A3F27A25D10945B64A",
    "_MANIFEST_SHA256.json": "8A418802561EA9090ABB83BD5F9664DFC90D0D484713FA3335CF154E9A200B00",
    "_MANIFEST_SHA256.txt": "C4EE527451B72B4EF8B68C74149BA9730B1B1BF81D627AA3830A6330BA0A959D",
}


def check(ok, label):
    if not ok:
        raise ValueError(label)


def sha(data):
    return hashlib.sha256(data).hexdigest().upper()


def verify(pack):
    for suffix, expected in HASHES.items():
        data = pack.with_name(pack.stem + suffix).read_bytes()
        check(sha(data) == expected, suffix)
        if suffix.endswith(".json"):
            manifest = json.loads(data)
    entries = {f["path"]: f for f in manifest["files"]}
    check(len(entries) == len(manifest["files"]) == 464 and pack.stat().st_size == 64473460, "inventory")
    output = {}
    with zipfile.ZipFile(pack) as z:
        check(set(z.namelist()) == entries.keys() and len(z.namelist()) == 464, "archive names")
        for name, item in entries.items():
            data = z.read(name)  # verifies CRC
            check(len(data) == item["bytes"] and sha(data) == item["sha256"], name)
        print("PASS 464/464 CRC, bytes, SHA-256, ZIP and both external manifests")

        def metadata(name):
            path = PREFIX + name
            check(entries[path]["category"] == "runtime_metadata_and_anchors", name)
            return z.read(path)

        for name in ("animation_metadata_v2", "render_and_import_spec_v2"):
            check(json.loads(metadata("Metadata/" + name + ".json"))["diagonal_head_correction_baked"] is True, name)
        spec = "25D_Anchor_And_Socket_Spec_v2.json"
        output[ROOT / spec] = metadata("Rig/" + spec)
        rig = json.loads(output[ROOT / spec])
        for size in (128, 256, 512):
            # Keep existing low-tier paths and Unity GUIDs.
            folder = ROOT if size == 128 else ROOT / str(size)
            output[folder / "Runtime.json"] = metadata(f"Metadata/runtime_index_{size}.json")
            index = json.loads(output[folder / "Runtime.json"])
            check(index["assetVersion"] == "2.0.0" and index["diagonal_head_correction_baked"] is True
                  and index["frameSize"] == size and index["ppu"] * 2 == size
                  and index["pivot"] == [.5, 0] and index["sectorRows"] == [0,1,2,3,4,3,2,1]
                  and index["sectorFlip"] == [False,True,True,True,False,False,False,False], "index")
            sockets = rig["resolutions"][str(size)]["unique_directions"]
            for row, direction in enumerate(index["sourceRows"]):
                for j, key in enumerate(index["socketNames"]):
                    anchor = index["anchors"][6 * row + j]
                    point = sockets[direction][key]
                    x, y = point["pixel_xy"]
                    nx, ny = point["normalized_xy_bottom_left"]
                    check((anchor["x"], anchor["y"]) == (x,y) and
                          abs(nx-x/size)<1e-6 and abs(ny-(1-y/size))<1e-6, key)

            def png(relative, digest, empty=False):
                path = PREFIX + f"Runtime/{size}/" + relative
                check(entries[path]["category"] == "runtime_required" and entries[path]["sha256"] == digest, path)
                data = z.read(path)
                im = Image.open(io.BytesIO(data))
                check(im.mode == "RGBA" and im.size == (size,size), path)
                bounds = im.getchannel("A").getbbox()
                check((bounds is None) == empty, path)
                if "/Unique_5Dir/" in path:
                    check(bounds[3] == size and bounds[1] > 0, path)
                output[folder / Path(path).name] = data

            for clip in index["animations"]:
                name = clip["name"]
                for row, direction in enumerate(index["sourceRows"]):
                    for frame in range(clip["count"]):
                        png(f"{name}/Unique_5Dir/{name}_{direction}_{frame:02}.png",
                            clip["hashes"][row * clip["count"] + frame])
            for i, layer in enumerate(index["layers"]):
                check(layer["empty"] == (i >= 5), layer["name"])
                png("Layers/" + layer["name"] + ".png", layer["sha256"], i >= 5)
            print(f"PASS {size}px clips, layers, empty hands, sockets, baked SW")
    check(len(output) == 175, "expected 171 PNG and 4 JSON")
    return output


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("zip", type=Path)
    parser.add_argument("--install", action="store_true", help="Replace the checked-out v1 runtime only")
    args = parser.parse_args()
    files = verify(args.zip)
    if args.install:
        for path, data in files.items():
            path.parent.mkdir(parents=True, exist_ok=True)
            if not path.exists() or path.read_bytes() != data:
                path.write_bytes(data)
    check({p for p in ROOT.rglob("*") if p.is_file() and p.suffix != ".meta"} == files.keys(), "runtime set")
    for path, data in files.items():
        found = path.read_bytes()
        if path.suffix == ".json":
            data, found = (b.replace(b"\r\n", b"\n") for b in (data, found))
        check(data == found, path.name)
    print("PASS exact runtime subset (171 PNG and 4 JSON)")
